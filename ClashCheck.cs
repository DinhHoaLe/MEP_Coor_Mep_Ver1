using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace MEP_Coor_Element_ver1
{
    // Each placement has its own coordinate system, even for the same RVT file.
    internal sealed class ModelSpace
    {
        internal readonly Document Document;
        internal readonly ElementId InstanceId;
        internal readonly ElementId RootInstanceId;
        internal readonly int Depth;
        internal readonly string Label;
        private readonly Transform toHost;
        private readonly Transform fromHost;

        private ModelSpace(Document document, ModelSpace parent, RevitLinkInstance link)
        {
            Document = document;
            InstanceId = link == null ? ElementId.InvalidElementId : link.Id;
            RootInstanceId = parent == null ? ElementId.InvalidElementId :
                (parent.Depth == 0 ? link.Id : parent.RootInstanceId);
            Depth = parent == null ? 0 : parent.Depth + 1;
            Label = link == null ? "mô hình hiện tại" :
                (Depth > 1 ? parent.Label + " → " : "") + link.Name + " (link Id " + link.Id + ")";
            toHost = link == null ? Transform.Identity : parent.toHost.Multiply(link.GetTotalTransform());
            fromHost = toHost.Inverse;
        }

        internal static List<ModelSpace> Load(Document host)
        {
            var models = new List<ModelSpace>();
            new ModelSpace(host, null, null).Visit(models, new HashSet<Document>());
            return models;
        }

        internal static ModelSpace FindPlacement(List<ModelSpace> models, Reference reference)
        {
            if (reference == null || reference.LinkedElementId == ElementId.InvalidElementId) return models[0];
            // The ElementId can identify an immediate child link in its parent
            // document, or the root placement in the active host document.
            return models.FirstOrDefault(m => m.Depth > 0 &&
                (m.InstanceId == reference.ElementId || m.RootInstanceId == reference.ElementId));
        }

        private void Visit(List<ModelSpace> models, HashSet<Document> ancestors)
        {
            // Only guard the active path. Sibling placements can share the same RVT.
            if (!ancestors.Add(Document)) return;
            models.Add(this);
            using (var links = new FilteredElementCollector(Document).OfClass(typeof(RevitLinkInstance)))
            foreach (RevitLinkInstance link in links)
            {
                var type = Document.GetElement(link.GetTypeId()) as RevitLinkType;
                // Follow immediate children in their owning document, not nested
                // proxies exposed in an ancestor. Overlays stop at their parent.
                if (type == null || type.IsNestedLink ||
                    (Depth > 0 && type.AttachmentType != AttachmentType.Attachment)) continue;
                var document = link.GetLinkDocument();
                if (document != null) new ModelSpace(document, this, link).Visit(models, ancestors);
            }
            ancestors.Remove(Document);
        }

        internal List<Solid> ReadInHost(Element element, bool required)
        {
            var solids = ClashCheck.Read(element, required);
            if (toHost.IsIdentity) return solids;
            return solids.Select(s => SolidUtils.CreateTransformed(s, toHost)).ToList();
        }

        internal Outline Bounds(List<XYZ> hostCorners)
        {
            var first = fromHost.OfPoint(hostCorners[0]);
            var bounds = new Outline(first, first);
            foreach (var point in hostCorners) bounds.AddPoint(fromHost.OfPoint(point));
            return bounds;
        }
    }

    internal sealed class Obstacle
    {
        internal readonly ModelSpace Model;
        internal readonly Element Target;

        internal Obstacle(ModelSpace model, Element target)
        {
            Model = model;
            Target = target;
        }

        internal List<Solid> Read() => Model.ReadInHost(Target, true);
    }

    internal static class ClashCheck
    {
        private static IEnumerable<Solid> Solids(GeometryElement geometry)
        {
            if (geometry == null) yield break;
            foreach (GeometryObject item in geometry)
            {
                var solid = item as Solid;
                if (solid != null && solid.Faces.Size > 0 && Math.Abs(solid.Volume) > 1e-10)
                    yield return solid;
                var instance = item as GeometryInstance;
                if (instance != null)
                    foreach (var part in Solids(instance.GetInstanceGeometry())) yield return part;
            }
        }

        internal static List<Solid> Read(Element element, bool required = true)
        {
            var options = new Options { DetailLevel = ViewDetailLevel.Fine };
            var parts = Solids(element.get_Geometry(options)).ToList();
            if (required && (element is MEPCurve || element is FamilyInstance))
            {
                ICollection<ElementId> insulation = null;
                try { insulation = InsulationLiningBase.GetInsulationIds(element.Document, element.Id); }
                catch (Autodesk.Revit.Exceptions.ArgumentException) { /* Not an insulation host. */ }
                if (insulation != null)
                    foreach (var id in insulation) parts.AddRange(Read(element.Document.GetElement(id)));
            }
            if (required && parts.Count == 0)
                throw new InvalidOperationException("Không đọc được khối hình học của Id " + element.Id);
            return parts;
        }

        internal static List<XYZ> Points(IEnumerable<Solid> parts)
        {
            var points = new List<XYZ>();
            foreach (var part in parts)
                foreach (Face face in part.Faces)
                    points.AddRange(face.Triangulate(1.0).Vertices);
            if (points.Count == 0) throw new InvalidOperationException("Không xác định được biên hình học.");
            return points;
        }

        internal static bool Intersects(List<Solid> a, List<Solid> b)
        {
            foreach (var x in a)
                foreach (var y in b)
                    using (var common = BooleanOperationsUtils.ExecuteBooleanOperation(x, y, BooleanOperationsType.Intersect))
                        if (Math.Abs(common.Volume) > 1e-9) return true;
            return false;
        }

        // A separating plane certifies clearance even at the bends. This is
        // conservative for irregular obstacles. Never accept an uncertain gap.
        private static bool HasGap(List<XYZ> route, List<XYZ> obstacle, XYZ axis, XYZ down)
        {
            foreach (var n in new[] { axis, -axis, down, (down + axis).Normalize(), (down - axis).Normalize() })
                if (route.Min(p => p.DotProduct(n)) - obstacle.Max(p => p.DotProduct(n)) >= RoutePlan.Gap - 1e-9)
                    return true;
            return false;
        }

        internal static IEnumerable<Obstacle> Collisions(IEnumerable<ModelSpace> models, List<Solid> parts,
            HashSet<ElementId> excludedHostIds = null, Obstacle selected = null,
            HashSet<ElementId> ownedByNewRoute = null)
        {
            var corners = new List<XYZ>();
            foreach (var part in parts)
            {
                var box = part.GetBoundingBox();
                foreach (double x in new[] { box.Min.X, box.Max.X })
                foreach (double y in new[] { box.Min.Y, box.Max.Y })
                foreach (double z in new[] { box.Min.Z, box.Max.Z })
                    corners.Add(box.Transform.OfPoint(new XYZ(x, y, z)));
            }
            foreach (var model in models)
            using (var bounds = model.Bounds(corners))
            using (var filter = new BoundingBoxIntersectsFilter(bounds))
            using (var candidates = new FilteredElementCollector(model.Document).WhereElementIsNotElementType().WherePasses(filter))
            foreach (var other in candidates)
            {
                if (other.ViewSpecific || other.Category == null ||
                    other.Category.CategoryType != CategoryType.Model || other is RevitLinkInstance) continue;
                var layer = other as InsulationLiningBase;
                if (model.Depth == 0 && ownedByNewRoute != null && (ownedByNewRoute.Contains(other.Id) ||
                    (layer != null && ownedByNewRoute.Contains(layer.HostElementId)))) continue;
                if (model.Depth == 0 && excludedHostIds != null && (excludedHostIds.Contains(other.Id) ||
                    (layer != null && excludedHostIds.Contains(layer.HostElementId)))) continue;
                if (selected != null && model == selected.Model && other.Id == selected.Target.Id) continue;
                var otherSolids = model.ReadInHost(other, false);
                if (otherSolids.Count == 0) continue;
                if (Intersects(parts, otherSolids)) yield return new Obstacle(model, other);
            }
        }

        internal static void Validate(List<ModelSpace> models, List<Element> route, Obstacle obstacle, XYZ axis, XYZ down,
            HashSet<ElementId> ownedByNewRoute = null)
        {
            var blocked = obstacle.Read();
            var boundary = Points(blocked);
            var ids = new HashSet<ElementId>(route.Select(e => e.Id));
            foreach (var item in route)
            {
                var parts = Read(item);
                if (Intersects(parts, blocked) || !HasGap(Points(parts), boundary, axis, down))
                    throw new InvalidOperationException("Không xác nhận được khoảng hở 50 mm tại Id " + item.Id);
                var hit = Collisions(models, parts, ids, obstacle, ownedByNewRoute).FirstOrDefault();
                if (hit != null)
                {
                    string category = hit.Target.Category?.Name ?? "Unknown category";
                    throw new InvalidOperationException("Tuyến mới Id " + item.Id + " va chạm với Id " +
                        hit.Target.Id + " (" + category + ", " + hit.Target.Name + ") trong " + hit.Model.Label);
                }
            }
        }
    }
}
