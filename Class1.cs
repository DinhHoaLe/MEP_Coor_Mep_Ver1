using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using MEP_Coor_Element_ver1.UpDownTool;

namespace MEP_Coor_Element_ver1
{
    [Transaction(TransactionMode.Manual)]
    public class Class1 : IExternalCommand
    {
        private const double Tolerance = 0.1 * RoutePlan.Mm;

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            try
            {
                var ui = data.Application.ActiveUIDocument;
                var doc = ui.Document;
                var source = doc.GetElement(ui.Selection.PickObject(ObjectType.Element, "Chọn Pipe/Duct thẳng cần hạ")) as MEPCurve;
                if (!(source is Pipe || source is Duct) || source.Pinned)
                    throw new InvalidOperationException("Hãy chọn Pipe/Duct thẳng chưa ghim.");
                var line = ((LocationCurve)source.Location).Curve as Line;
                if (line == null) throw new InvalidOperationException("Chưa hỗ trợ tuyến cong.");
                var models = ModelSpace.Load(doc);
                var obstacle = PickObstacle(ui, source, models);
                if (obstacle == null) return Result.Cancelled;

                BuildRoute(doc, source, models, obstacle);
                return Result.Succeeded;
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
            catch (Exception ex) { message = ex.Message; return Result.Failed; }
        }

        internal static void Apply(Document doc, MEPCurve source, List<ModelSpace> models, Obstacle obstacle,
            Autodesk.Revit.DB.FamilySymbol elbow = null)
        {
            BuildRoute(doc, source, models, obstacle, elbow);
        }

        private static void BuildRoute(Document doc, MEPCurve source, List<ModelSpace> models, Obstacle obstacle,
            Autodesk.Revit.DB.FamilySymbol elbow = null)
        {
                var line = ((LocationCurve)source.Location).Curve as Line;
                if (line == null) throw new InvalidOperationException("Chưa hỗ trợ tuyến cong.");
                XYZ origin = line.GetEndPoint(0), axis = line.Direction;
                XYZ normal = axis * axis.Z - XYZ.BasisZ;
                XYZ down = normal.Normalize();
                var original = ClashCheck.Read(source);
                var blocked = obstacle.Read();
                if (!ClashCheck.Intersects(original, blocked))
                    throw new InvalidOperationException("Hai phần tử không giao khối.");
                var points = ClashCheck.Points(blocked);
                Func<XYZ, double> station = p => (p - origin).DotProduct(axis);
                Func<XYZ, double> depth = p => (p - origin).DotProduct(down);
                double radius = ClashCheck.Points(original).Max(p => Math.Abs(depth(p)));
                var plan = new RoutePlan(line.Length, points.Min(station), points.Max(station),
                    points.Max(depth), radius, normal.GetLength());
                var cuts = plan.Cuts.Select(t => origin + axis * t).ToArray();
                XYZ shift = down * plan.Offset;
                var joints = new[] { cuts[0], cuts[1] + shift, cuts[2] + shift, cuts[3] };
                var links = Connections(source).ToList();
                var connectedOwnerIds = new HashSet<ElementId>(links.Select(c => c.Owner));
                // Existing endpoint fittings stay in place after the host curve
                // is split. Record their connected ports before editing so their
                // old geometry is not mistaken for a new-route clash.
                var endpointIds = new HashSet<ElementId>();
                foreach (var port in Ends(source))
                    foreach (Connector other in port.AllRefs)
                        if (other.Owner.Id != source.Id && other.ConnectorType != ConnectorType.Logical)
                            endpointIds.Add(other.Owner.Id);
                foreach (var link in links)
                    if (station(link.Point) >= plan.Cuts[0] - Tolerance && station(link.Point) <= plan.Cuts[3] + Tolerance)
                        throw new InvalidOperationException("Có kết nối nhánh Id " + link.Owner + " trong vùng cần hạ. Giữ nguyên tuyến.");
                var ends = new[] { origin, line.GetEndPoint(1) };
                var type = source.GetTypeId();
                var profile = Size(EndAt(source, origin));
                var parameters = source.Parameters.Cast<Parameter>()
                    .Where(p => p.Id.IntegerValue > 0 && p.HasValue && !p.IsReadOnly)
                    .ToDictionary(p => p.Id, Value);
                var layers = Layers(source);

                using (var tx = new Transaction(doc, "MEP Clash - hạ Pipe/Duct"))
                {
                    tx.Start();
                    var segments = Split(doc, source, cuts, station);
                    for (int i = 1; i <= 3; ++i)
                    {
                        var location = (LocationCurve)segments[i].Location;
                        bool forward = station(location.Curve.GetEndPoint(0)) < station(location.Curve.GetEndPoint(1));
                        location.Curve = forward ? Line.CreateBound(joints[i-1], joints[i]) : Line.CreateBound(joints[i], joints[i-1]);
                    }
                    doc.Regenerate();
                    var route = segments.Cast<Element>().ToList();
                    for (int i = 0; i < joints.Length; ++i)
                    {
                        using (var scope = new ElbowRouting.Scope(doc, segments[i], elbow))
                        {
                            var fitting = doc.Create.NewElbowFitting(EndAt(segments[i], joints[i]), EndAt(segments[i+1], joints[i]));
                            if (fitting == null) throw new InvalidOperationException("Không tạo được co 45°.");
                            route.Add(fitting);
                            doc.Regenerate();
                        }
                    }
                    var ownedIds = new HashSet<ElementId>(route.Select(e => e.Id));
                    // Revit can return copied fitting references through logical
                    // or non-End connectors. Also collect owners from both ends
                    // after splitting so copied Tee/Elbow nodes remain classified
                    // as the original endpoint assembly.
                    foreach (var segment in segments)
                    foreach (var port in segment.ConnectorManager.Connectors.Cast<Connector>())
                    foreach (Connector other in port.AllRefs)
                        if (other.Owner.Id != segment.Id && other.ConnectorType != ConnectorType.Logical &&
                            (port.Origin.DistanceTo(ends[0]) < Tolerance || port.Origin.DistanceTo(ends[1]) < Tolerance))
                            ownedIds.Add(other.Owner.Id);
                    foreach (var routeElement in route)
                    {
                        try
                        {
                            foreach (var id in InsulationLiningBase.GetInsulationIds(doc, routeElement.Id)) ownedIds.Add(id);
                            foreach (var id in InsulationLiningBase.GetLiningIds(doc, routeElement.Id)) ownedIds.Add(id);
                        }
                        catch (Autodesk.Revit.Exceptions.ArgumentException) { }
                    }
                    EndAt(segments[0], ends[0]);
                    EndAt(segments[4], ends[1]);
                    var current = segments.SelectMany(Connections).ToList();
                    foreach (var link in links)
                        if (!current.Any(c => c.Owner == link.Owner && c.Point.DistanceTo(link.Point) < Tolerance))
                            throw new InvalidOperationException("Không giữ được kết nối với Id " + link.Owner);
                    for (int i = 0; i < 4; ++i)
                        if (!Connections(segments[i]).Any(c => c.Owner == route[5+i].Id) ||
                            !Connections(segments[i+1]).Any(c => c.Owner == route[5+i].Id))
                            throw new InvalidOperationException("Co chưa nối kín tại Id " + route[5+i].Id);
                    foreach (var segment in segments)
                    {
                        if (segment.GetTypeId() != type || !profile.Equals(Size(Ends(segment).First())))
                            throw new InvalidOperationException("Loại hoặc kích thước tuyến đã thay đổi.");
                        if (!layers.SequenceEqual(Layers(segment)))
                            throw new InvalidOperationException("Không giữ được lớp cách nhiệt hoặc lớp lót.");
                        var actual = segment.Parameters.Cast<Parameter>().Where(p => p.Id.IntegerValue > 0)
                            .ToDictionary(p => p.Id);
                        foreach (var pair in parameters)
                        {
                            Parameter p;
                            if (!actual.TryGetValue(pair.Key, out p) || !p.HasValue || !Equals(pair.Value, Value(p)))
                                throw new InvalidOperationException("Không giữ được thông số Id " + pair.Key);
                        }
                    }
                    ownedIds.UnionWith(connectedOwnerIds);
                    ownedIds.UnionWith(endpointIds);
                    ClashCheck.Validate(models, route, obstacle, axis, down, ownedIds);
                    if (tx.Commit() != TransactionStatus.Committed)
                        throw new InvalidOperationException("Revit chưa xác nhận thay đổi.");
                }
        }

        private static Obstacle PickObstacle(UIDocument ui, MEPCurve source, List<ModelSpace> models)
        {
            bool linked = false;
            if (models.Count > 1)
            {
                using (var dialog = new TaskDialog("MEP Clash"))
                {
                    dialog.MainInstruction = "Vật cản nằm ở đâu?";
                    dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Mô hình hiện tại");
                    dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Revit Link trực tiếp");
                    if (models.Any(m => m.Depth > 1))
                        dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink3, "Nested Link – tìm các phần tử giao với tuyến");
                    dialog.CommonButtons = TaskDialogCommonButtons.Cancel;
                    var result = dialog.Show();
                    if (result == TaskDialogResult.CommandLink3) return PickNested(source, models);
                    if (result == TaskDialogResult.CommandLink2) linked = true;
                    else if (result != TaskDialogResult.CommandLink1) return null;
                }
            }
            var pick = ui.Selection.PickObject(linked ? ObjectType.LinkedElement : ObjectType.Element,
                linked ? "Chọn phần tử làm vật cản trong Revit Link" : "Chọn vật cản trong mô hình hiện tại");
            var model = linked ? models.FirstOrDefault(m => m.Depth == 1 && m.InstanceId == pick.ElementId) : models[0];
            if (model == null) throw new InvalidOperationException("Không đọc được Revit Link đã chọn.");
            var target = model.Document.GetElement(linked ? pick.LinkedElementId : pick.ElementId);
            if (target == null || target is RevitLinkInstance || (!linked && target.Id == source.Id))
                throw new InvalidOperationException("Hãy chọn một vật cản riêng lẻ trong mô hình hiện tại hoặc link đã tải trực tiếp.");
            return new Obstacle(model, target);
        }

        private static Obstacle PickNested(MEPCurve source, List<ModelSpace> models)
        {
            var hits = ClashCheck.Collisions(models.Where(m => m.Depth > 1), ClashCheck.Read(source)).ToList();
            if (hits.Count == 0)
            {
                TaskDialog.Show("MEP Clash", "Không tìm thấy giao khối với Nested Link đang tải.");
                return null;
            }
            var buttons = new[] { TaskDialogCommandLinkId.CommandLink1, TaskDialogCommandLinkId.CommandLink2,
                TaskDialogCommandLinkId.CommandLink3 };
            var choices = new[] { TaskDialogResult.CommandLink1, TaskDialogResult.CommandLink2, TaskDialogResult.CommandLink3 };
            for (int start = 0; ; start = start + 3 < hits.Count ? start + 3 : 0)
            using (var dialog = new TaskDialog("MEP Clash – Nested Link"))
            {
                dialog.MainInstruction = "Chọn vật cản (" + (start + 1) + "–" + Math.Min(start + 3, hits.Count) +
                    " trong " + hits.Count + " phần tử giao tuyến)";
                dialog.CommonButtons = TaskDialogCommonButtons.Cancel;
                for (int i = 0; i < 3 && start + i < hits.Count; i++)
                {
                    var hit = hits[start + i];
                    dialog.AddCommandLink(buttons[i], hit.Target.Category.Name + " – " + hit.Target.Name +
                        " (Id " + hit.Target.Id + ")", hit.Model.Label);
                }
                if (hits.Count > 3)
                    dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink4, start + 3 < hits.Count ? "Trang tiếp" : "Về trang đầu");
                var result = dialog.Show();
                if (result == TaskDialogResult.CommandLink4) continue;
                int index = Array.IndexOf(choices, result);
                return index < 0 ? null : hits[start + index];
            }
        }

        private static List<MEPCurve> Split(Document doc, MEPCurve source, XYZ[] cuts, Func<XYZ,double> station)
        {
            var result = new List<MEPCurve>();
            var tail = source;
            foreach (var cut in cuts)
            {
                var id = tail is Pipe ? PlumbingUtils.BreakCurve(doc, tail.Id, cut)
                                      : MechanicalUtils.BreakCurve(doc, tail.Id, cut);
                if (id == ElementId.InvalidElementId) throw new InvalidOperationException("Không thể chia tuyến.");
                doc.Regenerate();
                var other = (MEPCurve)doc.GetElement(id);
                // Revit may keep either half under the old element ID.
                if (station(((LocationCurve)tail.Location).Curve.Evaluate(0.5, true)) < station(cut))
                {
                    result.Add(tail);
                    tail = other;
                }
                else result.Add(other);
            }
            result.Add(tail);
            return result;
        }

        private static IEnumerable<Connector> Ends(MEPCurve c)
        {
            return c.ConnectorManager.Connectors.Cast<Connector>().Where(x => x.ConnectorType == ConnectorType.End);
        }

        private static Connector EndAt(MEPCurve c, XYZ point)
        {
            var end = Ends(c).FirstOrDefault(x => x.Origin.DistanceTo(point) < Tolerance);
            if (end == null) throw new InvalidOperationException("Sai vị trí đầu nối Id " + c.Id);
            return end;
        }

        private static object Value(Parameter p)
        {
            switch (p.StorageType)
            {
                case StorageType.Double: return p.AsDouble();
                case StorageType.Integer: return p.AsInteger();
                case StorageType.ElementId: return p.AsElementId();
                default: return p.AsString();
            }
        }

        private static List<Tuple<ElementId,double>> Layers(MEPCurve curve)
        {
            var doc = curve.Document;
            IEnumerable<ElementId> ids = InsulationLiningBase.GetInsulationIds(doc, curve.Id);
            if (curve is Duct) ids = ids.Concat(InsulationLiningBase.GetLiningIds(doc, curve.Id));
            return ids.Select(id => (InsulationLiningBase)doc.GetElement(id))
                .Select(layer => Tuple.Create(layer.GetTypeId(), layer.Thickness))
                .OrderBy(layer => layer.Item1.IntegerValue).ToList();
        }

        private static Tuple<ConnectorProfileType,double,double> Size(Connector port)
        {
            return port.Shape == ConnectorProfileType.Round
                ? Tuple.Create(port.Shape, port.Radius, port.Radius)
                : Tuple.Create(port.Shape, port.Width, port.Height);
        }

        private sealed class Link { internal ElementId Owner; internal XYZ Point; }

        private static IEnumerable<Link> Connections(MEPCurve curve)
        {
            foreach (Connector port in curve.ConnectorManager.Connectors)
            {
                if (port.ConnectorType == ConnectorType.Logical || !port.IsConnected) continue;
                foreach (Connector other in port.AllRefs)
                    if (other.ConnectorType != ConnectorType.Logical && other.Owner.Id != curve.Id &&
                        other.Domain == port.Domain && port.IsConnectedTo(other))
                        yield return new Link { Owner = other.Owner.Id, Point = other.Origin };
            }
        }
    }
}
