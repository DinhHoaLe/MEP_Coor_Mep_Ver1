using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using MEP_Coor_Element_ver1;
using MEP_Coor_Element_ver1.UpDownTool;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Interop;

namespace MEP_Coor_Element_ver1.UpDownTool.DuctCutEvent
{
    public sealed class MEPRequest
    {
        public string Option { get; }
        public bool Continuous { get; }
        public bool Preview { get; }
        public Dictionary<string,string> Elbows { get; }
        public MEPRequest(string kind, string option, double angle, double offset,
            bool continuous = false, bool useSelection = false, bool preview = true,
            bool autoFittings = true, bool batchCut = false, bool targetElevation = false,
            double target = 0, double clearance = 25, string[] enabledKinds = null,
            Dictionary<string,string> elbows = null)
        {
            Option = option; Continuous = continuous; Preview = preview;
            Elbows = elbows == null ? new Dictionary<string,string>() : new Dictionary<string,string>(elbows);
        }
    }

    public sealed class MEPDuctCutEvent : IExternalEventHandler
    {
        public UpAndDown window { get; set; }
        public MEPRequest Request { get; set; }
        public bool RefreshCatalog { get; set; }

        public void Execute(UIApplication app)
        {
            if (RefreshCatalog)
            {
                RefreshCatalog = false;
                try
                {
                    var doc = app.ActiveUIDocument?.Document ?? throw new InvalidOperationException("Open a project first.");
                    window.SetElbowChoices(ElbowRouting.Read(doc), doc.Title);
                }
                catch (Exception ex) { window.SetStatus("Could not read elbow types: " + ex.Message, NoticeTone.Warning); }
                finally { window.CompleteRequest(); }
                return;
            }
            var request = Request;
            Request = null;
            if (request == null || window.IsClosed) { window.CompleteRequest(); return; }
            window.Hide();
            int completed = 0;
            try
            {
                var ui = app.ActiveUIDocument ?? throw new InvalidOperationException("Open a project first.");
                while (true)
                {
                    try
                    {
                        var doc = ui.Document;
                        var selected = ui.Selection.PickObject(ObjectType.Element, "Click an unpinned straight Pipe or Duct in the active model.");
                        if (selected.LinkedElementId != ElementId.InvalidElementId) throw new InvalidOperationException("The route must be in the active model.");
                        var source = doc.GetElement(selected) as MEPCurve;
                        if (!(source is Pipe || source is Duct) || source.Pinned || !(((LocationCurve)source.Location).Curve is Line))
                            throw new InvalidOperationException("Click an unpinned straight Pipe or Duct.");

                        var obstacleRef = ui.Selection.PickObject(ObjectType.Element,
                            "Click the clash obstacle in the active model or a Revit Link.");
                        var models = ModelSpace.Load(doc);
                        Obstacle obstacle = null;
                        if (obstacleRef.LinkedElementId == ElementId.InvalidElementId)
                        {
                            var target = doc.GetElement(obstacleRef.ElementId);
                            if (target != null && target.Id != source.Id)
                                obstacle = new Obstacle(models[0], target);
                        }
                        else
                        {
                            var placement = ModelSpace.FindPlacement(models, obstacleRef);
                            if (placement != null)
                            {
                                var target = placement.Document.GetElement(obstacleRef.LinkedElementId);
                                if (target != null) obstacle = new Obstacle(placement, target);
                            }
                        }
                        if (obstacle == null && obstacleRef.LinkedElementId != ElementId.InvalidElementId)
                        {
                            var hits = models.Where(m => m.Depth > 1)
                                .SelectMany(m => ClashCheck.Collisions(new[] { m }, ClashCheck.Read(source))).ToList();
                            obstacle = hits.FirstOrDefault(h => h.Target.Id == obstacleRef.LinkedElementId);
                        }
                        if (obstacle == null) throw new InvalidOperationException("Could not identify that loaded link placement. Click a visible element in a direct or nested link.");

                        bool applied;
                        using (var group = new TransactionGroup(doc, "MEP Clash Avoidance"))
                        {
                            group.Start();
                            try
                            {
                                string key;
                                request.Elbows.TryGetValue(ElbowRouting.Kind(source), out key);
                                Class1.Apply(doc, source, models, obstacle,
                                    ElbowRouting.Resolve(doc, ElbowRouting.Kind(source), key));
                                ui.RefreshActiveView();
                                applied = !request.Preview || ToolDialog.Present(new WindowInteropHelper(window).Owner,
                                    "Review the model preview", "Review the clash avoidance result in the active view.",
                                    NoticeTone.Info, true, "Apply result keeps this operation. Cancel, Esc or × restores the entire preview.");
                                if (applied) group.Assimilate(); else group.RollBack();
                            }
                            catch
                            {
                                if (group.GetStatus() == TransactionStatus.Started) group.RollBack();
                                ui.RefreshActiveView();
                                throw;
                            }
                        }
                        if (!applied) { window.SetStatus("Preview cancelled. The route was restored."); break; }
                        completed++;
                        window.SetStatus("Clash avoidance completed. " + completed + " operation(s) applied.", NoticeTone.Success);
                        if (!request.Continuous) break;
                    }
                    catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                    {
                        window.SetStatus("Selection cancelled. " + completed + " operation(s) applied.");
                        break;
                    }
                    catch (Exception ex)
                    {
                        window.SetStatus("Operation failed. The current operation was rolled back.", NoticeTone.Error);
                        ToolDialog.Present(new WindowInteropHelper(window).Owner, "Clash avoidance failed", ex.Message,
                            NoticeTone.Error, false, "Earlier completed operations remain available to Undo.");
                        break;
                    }
                }
            }
            catch (Exception ex) { window.SetStatus("Could not start clash avoidance: " + ex.Message, NoticeTone.Error); }
            finally
            {
                window.CompleteRequest();
                if (!window.IsClosed) { window.Show(); window.Activate(); }
            }
        }
        public string GetName() => "MEP Clash Avoidance";
    }
}
