using Autodesk.Revit.DB;
using MEP_Coor_Element_ver1.UpDownTool;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.DB.Electrical;
using System;
using System.Collections.Generic;
using System.Linq;

namespace MEP_Coor_Element_ver1.UpDownTool
{
    public static class UpAndDownUtils
    {
        public static bool Matches(Element e, string kind) => kind == "Auto"
            ? (e is Duct || e is Pipe || e is CableTray || e is Conduit) && (e.Location as LocationCurve)?.Curve is Line
            : kind == "Duct" && e is Duct || kind == "Pipe" && e is Pipe
            || kind == "Cable Tray" && e is CableTray || kind == "Conduit" && e is Conduit;

        public static bool MatchesMove(Element e, string kind)
        {
            if (Matches(e, kind)) return true;
            if (kind == "Auto") return Matches(e, "Auto") || new[] { "Duct", "Pipe", "Cable Tray", "Conduit" }.Any(k => e is FamilyInstance && MatchesMove(e, k));
            var category = kind == "Duct" ? BuiltInCategory.OST_DuctFitting : kind == "Pipe" ? BuiltInCategory.OST_PipeFitting
                : kind == "Cable Tray" ? BuiltInCategory.OST_CableTrayFitting : BuiltInCategory.OST_ConduitFitting;
            return e is FamilyInstance && e.Category?.Id == new ElementId(category);
        }

        private static ConnectorManager Manager(Element e) => e is MEPCurve curve ? curve.ConnectorManager
            : (e as FamilyInstance)?.MEPModel?.ConnectorManager;

        public static void Move(Document doc, ICollection<ElementId> ids, XYZ delta)
        {
            var connections = new List<Tuple<ElementId, int, ElementId, int>>();
            foreach (var id in ids)
            {
                Element element = doc.GetElement(id);
                if (element.Pinned || element.GroupId != ElementId.InvalidElementId)
                    throw new InvalidOperationException("Unpin selected elements and remove them from groups before moving.");
                var manager = Manager(element);
                if (manager == null) continue;
                foreach (Connector c in manager.Connectors)
                    if (c.ConnectorType != ConnectorType.Logical)
                        foreach (Connector other in c.AllRefs)
                            if (other.Owner.Id != id && other.ConnectorType != ConnectorType.Logical && c.IsConnectedTo(other))
                                connections.Add(Tuple.Create(id, c.Id, other.Owner.Id, other.Id));
            }
            ElementTransformUtils.MoveElements(doc, ids, delta);
            doc.Regenerate();
            foreach (var pair in connections)
            {
                var a = Manager(doc.GetElement(pair.Item1))?.Lookup(pair.Item2);
                var b = Manager(doc.GetElement(pair.Item3))?.Lookup(pair.Item4);
                if (a == null || b == null || !a.IsConnectedTo(b) || a.Origin.DistanceTo(b.Origin) > 1e-4)
                    throw new InvalidOperationException("Move would disconnect the route. Include connected fittings/elements in the selection, or use Cut to create an offset.");
            }
        }

        public sealed class CutPlan
        {
            public ElementId SourceId { get; set; }
            public XYZ[] Points { get; set; }
        }

        public static double Millimeters(double feet) => UnitUtils.ConvertFromInternalUnits(feet, UnitTypeId.Millimeters);
        private static string Mm(double feet) => Millimeters(feet).ToString("0.#") + " mm";

        public static CutPlan PlanCut(Document doc, ElementId id, XYZ first, XYZ second, double signedOffset, double angleDegrees, double clearance)
        {
            if (double.IsNaN(angleDegrees) || double.IsInfinity(angleDegrees) || angleDegrees <= 0 || angleDegrees > 90)
                throw new InvalidOperationException("Angle must be greater than 0 and up to 90 degrees.");
            var source = doc.GetElement(id) as MEPCurve;
            var axis = (source?.Location as LocationCurve)?.Curve as Line;
            if (axis == null || !Matches(source, "Auto")) throw new InvalidOperationException("Only straight rigid MEP routes are supported.");
            if (source.Pinned || source.GroupId != ElementId.InvalidElementId)
                throw new InvalidOperationException("Element " + id + ": unpin and remove from its group before cutting.");
            var connectors = source.ConnectorManager.Connectors.Cast<Connector>().ToList();
            if (connectors.Count(c => c.ConnectorType == ConnectorType.End) != 2)
                throw new InvalidOperationException("Element " + id + ": exactly two endpoint connectors are required.");
            if (connectors.Any(c => c.ConnectorType != ConnectorType.End && c.ConnectorType != ConnectorType.Logical && PhysicalNeighbors(c).Any()))
                throw new InvalidOperationException("Element " + id + ": branches/taps are not supported for Cut.");
            if (Math.Abs(axis.Direction.Z) > 1e-6) throw new InvalidOperationException("Element " + id + ": Cut requires a horizontal route.");
            XYZ start = axis.GetEndPoint(0), direction = axis.Direction;
            double firstStation = (first - start).DotProduct(direction), secondStation = (second - start).DotProduct(direction);
            double[] stations;
            try { stations = OffsetGeometry.Stations(axis.Length, firstStation, secondStation, signedOffset, angleDegrees, clearance, doc.Application.ShortCurveTolerance * 2); }
            catch (InvalidOperationException ex) { throw new InvalidOperationException("Element " + id + ": " + ex.Message, ex); }
            return new CutPlan { SourceId = id, Points = stations.Select((station,i) => start + direction * station + XYZ.BasisZ * (i == 2 || i == 3 ? signedOffset : 0)).ToArray() };
        }

        private sealed class Connection
        {
            public ElementId Owner;
            public int Connector;
        }
        private static IEnumerable<Connector> PhysicalNeighbors(Connector c) => c.AllRefs.Cast<Connector>().Where(r =>
            r.Owner.Id != c.Owner.Id && r.ConnectorType != ConnectorType.Logical && c.IsConnectedTo(r));
        private static List<Connection> DisconnectEnd(MEPCurve curve, XYZ point)
        {
            var connector = At(curve, point);
            var neighbors = PhysicalNeighbors(connector).ToList();
            var saved = neighbors.Select(n => new Connection { Owner = n.Owner.Id, Connector = n.Id }).ToList();
            foreach (var neighbor in neighbors) connector.DisconnectFrom(neighbor);
            return saved;
        }
        private static void RestoreEnd(Document doc, MEPCurve curve, XYZ point, IEnumerable<Connection> saved)
        {
            foreach (var connection in saved)
            {
                var neighbor = Manager(doc.GetElement(connection.Owner))?.Lookup(connection.Connector);
                var endpoint = At(curve, point);
                if (neighbor == null || neighbor.Origin.DistanceTo(point) > 1e-4)
                    throw new InvalidOperationException("External connection moved unexpectedly at element " + connection.Owner + ".");
                if (!endpoint.IsConnectedTo(neighbor)) endpoint.ConnectTo(neighbor);
            }
        }
        public static void ApplyCut(Document doc, CutPlan plan, FamilySymbol selectedElbow = null)
        {
            var source = (MEPCurve)doc.GetElement(plan.SourceId);
            XYZ[] points = plan.Points;
            // Disconnect BOTH original ends before copying/reorienting. Revit must
            // not propagate intermediate directions into existing connected fittings.
            var startNeighbors = DisconnectEnd(source, points[0]);
            var endNeighbors = DisconnectEnd(source, points[5]);
            doc.Regenerate();
            var segments = new List<MEPCurve> { source };
            for (int i = 1; i < 5; i++)
            {
                var copied = ElementTransformUtils.CopyElement(doc, source.Id, XYZ.Zero);
                var copy = copied.Select(doc.GetElement).OfType<MEPCurve>().Single();
                foreach (Connector connector in copy.ConnectorManager.Connectors)
                    foreach (var other in PhysicalNeighbors(connector).ToList()) connector.DisconnectFrom(other);
                segments.Add(copy);
            }
            for (int i = 0; i < 5; i++)
            {
                // Rotate while disconnected rather than forcing a reversed location
                // curve on connectors whose coordinate systems still face the old way.
                var line = (Line)((LocationCurve)segments[i].Location).Curve;
                XYZ desired = (points[i+1] - points[i]).Normalize();
                XYZ cross = line.Direction.CrossProduct(desired);
                double angle = line.Direction.AngleTo(desired);
                if (angle > 1e-8)
                {
                    if (cross.GetLength() < 1e-8) cross = XYZ.BasisZ;
                    ElementTransformUtils.RotateElement(doc, segments[i].Id, Line.CreateUnbound(line.GetEndPoint(0), cross.Normalize()), angle);
                }
                ((LocationCurve)segments[i].Location).Curve = Line.CreateBound(points[i], points[i+1]);
            }
            doc.Regenerate();
            using (var routing = new ElbowRouting.Scope(doc, source, selectedElbow))
            {
            for (int i = 0; i < 4; i++)
            {
                try
                {
                    var fitting = doc.Create.NewElbowFitting(At(segments[i], points[i+1]), At(segments[i+1], points[i+1]));
                    if (selectedElbow != null && fitting.GetTypeId() != selectedElbow.Id)
                        throw new InvalidOperationException("Revit could not use the explicitly selected elbow " + selectedElbow.FamilyName + " : " + selectedElbow.Name + ". Choose a compatible angle/size or Auto. No fallback was applied.");
                }
                catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ArgumentException || ex is Autodesk.Revit.Exceptions.InvalidOperationException)
                { throw new InvalidOperationException("Element " + plan.SourceId + ", elbow " + (i+1) + ": could not fit elbow. Check angle support, routing preferences and available straight length. " + ex.Message, ex); }
                doc.Regenerate();
            }
            }
            // Reconnect external neighbors only after every internal fitting exists.
            RestoreEnd(doc, segments[0], points[0], startNeighbors);
            RestoreEnd(doc, segments[4], points[5], endNeighbors);
            doc.Regenerate();
            foreach (var item in startNeighbors)
                if (!At(segments[0], points[0]).IsConnectedTo(Manager(doc.GetElement(item.Owner)).Lookup(item.Connector)))
                    throw new InvalidOperationException("Original start connection was lost.");
            foreach (var item in endNeighbors)
                if (!At(segments[4], points[5]).IsConnectedTo(Manager(doc.GetElement(item.Owner)).Lookup(item.Connector)))
                    throw new InvalidOperationException("Original end connection was lost.");
            for (int i = 0; i < segments.Count; i++)
            {
                var actual = ((LocationCurve)segments[i].Location).Curve as Line;
                if (actual == null || actual.Direction.DotProduct((points[i+1]-points[i]).Normalize()) < 0.999)
                    throw new InvalidOperationException("Element " + segments[i].Id + ": fitting placement reversed or deflected the route. Increase available length.");
                foreach (Connector connector in segments[i].ConnectorManager.Connectors)
                    if (connector.ConnectorType == ConnectorType.End && connector.Origin.DistanceTo(points[0]) > 1e-4
                        && connector.Origin.DistanceTo(points[5]) > 1e-4 && !connector.IsConnected)
                        throw new InvalidOperationException("An internal joint is open after fitting placement.");
            }
        }

        public static List<ElementId> IncludeInternalFittings(Document doc, IEnumerable<ElementId> selected)
        {
            var result = new HashSet<ElementId>(selected);
            var candidates = new HashSet<ElementId>();
            var pending = new Queue<ElementId>(result);
            while (pending.Count > 0)
            {
                var manager = Manager(doc.GetElement(pending.Dequeue()));
                if (manager == null) continue;
                foreach (Connector connector in manager.Connectors)
                {
                    if (connector.ConnectorType == ConnectorType.Logical) continue;
                    foreach (var neighbor in PhysicalNeighbors(connector))
                        if (neighbor.Owner is FamilyInstance && MatchesMove(neighbor.Owner, "Auto") && candidates.Add(neighbor.Owner.Id))
                            pending.Enqueue(neighbor.Owner.Id);
                }
            }
            // Include a connected fitting component only if every external physical
            // attachment is already selected; never expand through an unselected route.
            var unvisited = new HashSet<ElementId>(candidates);
            while (unvisited.Count > 0)
            {
                var component = new HashSet<ElementId>();
                pending.Enqueue(unvisited.First());
                bool enclosed = true;
                while (pending.Count > 0)
                {
                    var id = pending.Dequeue();
                    if (!component.Add(id)) continue;
                    unvisited.Remove(id);
                    var manager = Manager(doc.GetElement(id));
                    if (manager == null) { enclosed = false; continue; }
                    foreach (Connector connector in manager.Connectors)
                    {
                        if (connector.ConnectorType == ConnectorType.Logical) continue;
                        foreach (var neighbor in PhysicalNeighbors(connector))
                            if (candidates.Contains(neighbor.Owner.Id)) pending.Enqueue(neighbor.Owner.Id);
                            else if (!result.Contains(neighbor.Owner.Id)) enclosed = false;
                    }
                }
                if (enclosed) result.UnionWith(component);
            }
            return result.ToList();
        }
        private static Connector At(MEPCurve curve, XYZ point)
        {
            var c = curve.ConnectorManager.Connectors.Cast<Connector>().Where(x => x.ConnectorType == ConnectorType.End)
                .OrderBy(x => x.Origin.DistanceTo(point)).FirstOrDefault();
            if (c == null || c.Origin.DistanceTo(point) > 1e-4) throw new InvalidOperationException("Could not find endpoint connector on " + curve.Id + ". Increase segment length or check fitting dimensions.");
            return c;
        }
    }
}
