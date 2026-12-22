using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using System;
using System.Collections.Generic;
using System.Linq;

namespace MEP_Coor_Element_ver1.UpDownTool
{
    public static class ElbowRouting
    {
        public static string Kind(Element element)
        {
            if (element is Pipe || element.Category?.Id == new ElementId(BuiltInCategory.OST_PipeFitting)) return "Pipe";
            if (element is Duct || element.Category?.Id == new ElementId(BuiltInCategory.OST_DuctFitting)) return "Duct";
            if (element is CableTray || element.Category?.Id == new ElementId(BuiltInCategory.OST_CableTrayFitting)) return "Cable Tray";
            if (element is Conduit || element.Category?.Id == new ElementId(BuiltInCategory.OST_ConduitFitting)) return "Conduit";
            return null;
        }
        public static bool IsElbow(FamilySymbol symbol)
        {
            var parameter = symbol.Family.get_Parameter(BuiltInParameter.FAMILY_CONTENT_PART_TYPE)
                ?? symbol.get_Parameter(BuiltInParameter.FAMILY_CONTENT_PART_TYPE);
            if (parameter == null || parameter.StorageType != StorageType.Integer) return false;
            var part = (PartType)parameter.AsInteger();
            return part == PartType.Elbow || part == PartType.LadderCableTrayVerticalElbow || part == PartType.ChannelCableTrayVerticalElbow;
        }
        public static List<ElbowChoice> Read(Document doc)
        {
            return new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>()
                .Where(s => Kind(s) != null && IsElbow(s))
                .Select(s => new ElbowChoice { Kind=Kind(s), Key=s.UniqueId, Label=s.FamilyName + " : " + s.Name })
                .OrderBy(s=>s.Label).ToList();
        }
        public static FamilySymbol Resolve(Document doc, string kind, string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            FamilySymbol symbol;
            try { symbol=doc.GetElement(key) as FamilySymbol; }
            catch (Autodesk.Revit.Exceptions.ArgumentException) { symbol=null; }
            if (symbol == null || Kind(symbol) != kind || !IsElbow(symbol))
                throw new InvalidOperationException(kind + ": selected elbow is missing or is not an appropriate elbow in the active model. Refresh Advanced and select again.");
            return symbol;
        }
        // The chosen rule is inserted only while creating this route's elbows.
        // Existing rules/parameters are restored before the transaction commits.
        public sealed class Scope : IDisposable
        {
            private RoutingPreferenceManager manager;
            private readonly List<Tuple<Parameter,ElementId>> parameters = new List<Tuple<Parameter,ElementId>>();
            private bool ruleAdded;
            public Scope(Document doc, MEPCurve source, FamilySymbol symbol)
            {
                if (symbol == null) return;
                try
                {
                    if (!symbol.IsActive) { symbol.Activate(); doc.Regenerate(); }
                    var type = (MEPCurveType)doc.GetElement(source.GetTypeId());
                    if (source is Pipe || source is Duct)
                    {
                        manager=type.RoutingPreferenceManager;
                        var rule = new RoutingPreferenceRule(symbol.Id,"MEP Clash Avoidance temporary elbow override");
                        rule.AddCriterion(PrimarySizeCriterion.All());
                        manager.AddRule(RoutingPreferenceRuleGroupType.Elbows,rule,0);
                        ruleAdded=true;
                    }
                    else
                    {
                        var keys = source is CableTray
                            ? new[] { BuiltInParameter.RBS_CURVETYPE_DEFAULT_ELBOWUP_PARAM, BuiltInParameter.RBS_CURVETYPE_DEFAULT_ELBOWDOWN_PARAM }
                            : new[] { BuiltInParameter.RBS_CURVETYPE_DEFAULT_BEND_PARAM, BuiltInParameter.RBS_CURVETYPE_DEFAULT_ELBOW_PARAM };
                        foreach (var key in keys)
                        {
                            var parameter=type.get_Parameter(key);
                            if (parameter == null || parameter.IsReadOnly || parameter.StorageType != StorageType.ElementId) continue;
                            parameters.Add(Tuple.Create(parameter,parameter.AsElementId()));
                            if (!parameter.Set(symbol.Id)) throw new InvalidOperationException("Could not set temporary elbow override.");
                        }
                        if (parameters.Count == 0) throw new InvalidOperationException(Kind(source) + ": this route type does not expose editable elbow routing. Choose Auto or a type with fitting support.");
                    }
                    doc.Regenerate();
                }
                catch { Dispose(); throw; }
            }
            public void Dispose()
            {
                if (ruleAdded) { manager.RemoveRule(RoutingPreferenceRuleGroupType.Elbows,0); ruleAdded=false; }
                foreach (var item in parameters) if (!item.Item1.Set(item.Item2)) throw new InvalidOperationException("Could not restore the original elbow routing. The operation will roll back.");
                parameters.Clear();
            }
        }
    }
}
