using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace MEP_Coor_Element_ver1
{
    [Transaction(TransactionMode.Manual)]
    public class Class1 : IExternalCommand
    {
        private const double Mm = 1.0 / 304.8;
        private const double Clearance = 50 * Mm;
        private const double MaxDrop = 1500 * Mm;
        private const double Step = 100 * Mm;

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            UIDocument ui = data.Application.ActiveUIDocument;
            Document doc = ui.Document;
            try
            {
                Reference firstRef = ui.Selection.PickObject(ObjectType.Element, "Chọn element đầu cần hạ (pipe/duct thẳng)");
                Element first = doc.GetElement(firstRef);
                Reference secondRef = ui.Selection.PickObject(ObjectType.Element, "Chọn element thứ hai làm vật cản");
                Element obstacle = doc.GetElement(secondRef);
                MEPCurve mep = first as MEPCurve;
                LocationCurve loc = first.Location as LocationCurve;
                Line axis = loc == null ? null : loc.Curve as Line;
                if ((!(first is Pipe) && !(first is Duct)) || axis == null)
                    throw new InvalidOperationException("Element đầu phải là Pipe hoặc Duct thẳng.");
                if (Math.Abs(axis.Direction.Z) > 1e-6)
                    throw new InvalidOperationException("V1 hiện chỉ hỗ trợ pipe/duct nằm ngang.");
                BoundingBoxXYZ ob = obstacle.get_BoundingBox(null);
                BoundingBoxXYZ fb = first.get_BoundingBox(null);
                if (ob == null || fb == null) throw new InvalidOperationException("Không đọc được bounding box của element.");
                if (fb.Max.X < ob.Min.X || fb.Min.X > ob.Max.X || fb.Max.Y < ob.Min.Y || fb.Min.Y > ob.Max.Y || fb.Max.Z < ob.Min.Z || fb.Min.Z > ob.Max.Z)
                    throw new InvalidOperationException("Hai element không clash theo bounding box.");
                XYZ p0 = axis.GetEndPoint(0), p1 = axis.GetEndPoint(1), h = axis.Direction;
                double min = double.MaxValue, max = double.MinValue;
                foreach (double x in new[] { ob.Min.X, ob.Max.X }) foreach (double y in new[] { ob.Min.Y, ob.Max.Y })
                {
                    XYZ p = new XYZ(x, y, p0.Z);
                    double t = (p - p0).DotProduct(h);
                    min = Math.Min(min, t); max = Math.Max(max, t);
                }
                double rad = (fb.Max.Z - fb.Min.Z) / 2;
                min -= rad + Clearance; max += rad + Clearance;
                double length = p0.DistanceTo(p1);
                min = Math.Max(0, min); max = Math.Min(length, max);
                if (min >= max || max - min < 2 * Step) throw new InvalidOperationException("Hai element không giao nhau theo vùng bao, hoặc đoạn clash quá ngắn.");

                // Search the smallest downward offset that clears the obstacle, in 100 mm increments.
                double drop = 0;
                for (double d = Step; d <= MaxDrop + 1e-8; d += Step)
                    if (p0.Z - d + rad < ob.Min.Z - Clearance) { drop = d; break; }
                if (drop == 0) throw new InvalidOperationException("Không tìm được cao độ né trong giới hạn 1500 mm.");
                double ramp = drop; // 45 degree transition length
                double a = min - ramp, b = max + ramp;
                if (a < Step || length - b < Step) throw new InvalidOperationException("Không đủ chiều dài ống ở hai phía để tạo đoạn né 45°.");

                using (Transaction tx = new Transaction(doc, "MEP Clash - hạ pipe/duct"))
                {
                    tx.Start();
                    try
                    {
                        // Capture endpoint connections so they can be restored after replacing the curve.
                        var ends = mep.ConnectorManager.Connectors.Cast<Connector>().Where(IsPhysicalEnd).OrderBy(c => c.Origin.DistanceTo(p0)).ToList();
                        var linked = ends.Select(c => { var r = c.AllRefs.Cast<Connector>().FirstOrDefault(x => x.Owner.Id != mep.Id && IsPhysicalEnd(x)); return r == null ? null : new PortRef(r.Owner.Id, r.Origin); }).ToArray();
                        ElementId typeId = mep.GetTypeId();
                        ElementId levelId = mep.ReferenceLevel == null ? ElementId.InvalidElementId : mep.ReferenceLevel.Id;
                        BuiltInParameter sysParam = first is Pipe ? BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM : BuiltInParameter.RBS_DUCT_SYSTEM_TYPE_PARAM;
                        ElementId systemId = first.get_Parameter(sysParam).AsElementId();
                        double size1 = first is Pipe ? first.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM).AsDouble() : first.get_Parameter(BuiltInParameter.RBS_CURVE_WIDTH_PARAM).AsDouble();
                        double size2 = first is Duct ? first.get_Parameter(BuiltInParameter.RBS_CURVE_HEIGHT_PARAM).AsDouble() : size1;
                        XYZ u = h; if (p1.DistanceTo(p0) < 1e-8) throw new InvalidOperationException("Đoạn ống không hợp lệ.");
                        XYZ q0 = p0, q1 = p0 + u * a, q2 = q1 + u * ramp + new XYZ(0,0,-drop), q4 = p0 + u * b, q3 = q4 - u * ramp + new XYZ(0,0,-drop), q5 = p1;
                        // Ensure transition geometry lands on the same lowered centerline.
                        q2 = new XYZ(q2.X, q2.Y, p0.Z-drop); q3 = new XYZ(q3.X, q3.Y, p0.Z-drop);
                        doc.Delete(first.Id); doc.Regenerate();
                        var pts = new[] { q0, q1, q2, q3, q4, q5 };
                        var curves = new List<MEPCurve>();
                        for (int i=0;i<pts.Length-1;i++)
                        {
                            MEPCurve c;
                            if (first is Pipe) c = Pipe.Create(doc, systemId, typeId, levelId, pts[i], pts[i+1]);
                            else c = Duct.Create(doc, systemId, typeId, levelId, pts[i], pts[i+1]);
                            if (first is Pipe) c.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM).Set(size1);
                            else { c.get_Parameter(BuiltInParameter.RBS_CURVE_WIDTH_PARAM).Set(size1); c.get_Parameter(BuiltInParameter.RBS_CURVE_HEIGHT_PARAM).Set(size2); }
                            curves.Add(c);
                        }
                        doc.Regenerate();
                        for (int i=0;i<curves.Count-1;i++) doc.Create.NewElbowFitting(EndAt(curves[i], pts[i+1]), EndAt(curves[i+1], pts[i+1]));
                        for (int i=0;i<2;i++) if (linked[i] != null)
                        {
                            MEPCurve endpointCurve = i == 0 ? curves[0] : curves[curves.Count-1];
                            Connector own = EndAt(endpointCurve, i == 0 ? q0 : q5);
                            Element neighbor = doc.GetElement(linked[i].OwnerId);
                            Connector other = PortAt(neighbor, linked[i].Origin);
                            if (other == null) throw new InvalidOperationException("Không tìm lại được connector ở đầu ống sau khi split.");
                            own.ConnectTo(other);
                        }
                        doc.Regenerate();
                        foreach (MEPCurve c in curves)
                        {
                            BoundingBoxXYZ cb = c.get_BoundingBox(null);
                            if (cb != null && cb.Min.Z < ob.Max.Z + Clearance && cb.Max.Z > ob.Min.Z - Clearance &&
                                cb.Min.X <= ob.Max.X + Clearance && cb.Max.X >= ob.Min.X - Clearance && cb.Min.Y <= ob.Max.Y + Clearance && cb.Max.Y >= ob.Min.Y - Clearance)
                                throw new InvalidOperationException("Sau khi tạo tuyến, bounding box vẫn chạm vùng vật cản.");
                        }
                        tx.Commit();
                    }
                    catch { tx.RollBack(); throw; }
                }
                TaskDialog.Show("MEP Clash", "Đã hạ tuyến và tạo fitting 45°.");
                return Result.Succeeded;
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
            catch (Exception ex) { message = ex.Message; TaskDialog.Show("MEP Clash", ex.Message); return Result.Failed; }
        }

        private static Connector EndAt(MEPCurve curve, XYZ point)
        {
            return curve.ConnectorManager.Connectors.Cast<Connector>().Where(IsPhysicalEnd).OrderBy(c => c.Origin.DistanceTo(point)).First();
        }

        private static bool IsPhysicalEnd(Connector connector)
        {
            return connector != null && connector.ConnectorType == ConnectorType.End && connector.Domain != Domain.DomainElectrical &&
                   (connector.Domain == Domain.DomainPiping || connector.Domain == Domain.DomainHvac) && connector.Shape != ConnectorProfileType.Invalid;
        }

        private static Connector PortAt(Element element, XYZ point)
        {
            ConnectorSet set = null;
            MEPCurve curve = element as MEPCurve;
            if (curve != null) set = curve.ConnectorManager.Connectors;
            FamilyInstance family = element as FamilyInstance;
            if (family != null && family.MEPModel != null) set = family.MEPModel.ConnectorManager.Connectors;
            return set == null ? null : set.Cast<Connector>().Where(IsPhysicalEnd).OrderBy(c => c.Origin.DistanceTo(point)).FirstOrDefault();
        }

        private sealed class PortRef { public ElementId OwnerId; public XYZ Origin; public PortRef(ElementId id, XYZ p) { OwnerId = id; Origin = p; } }
    }
}
