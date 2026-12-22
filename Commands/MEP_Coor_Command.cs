using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using MEP_Coor_Element_ver1.UpDownTool;
using System;
using System.Windows.Interop;

namespace MEP_Coor_Element_ver1
{
    [Transaction(TransactionMode.Manual)]
    public sealed class MEP_Coor_Command : IExternalCommand
    {
        private static UpAndDown activeWindow;
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try
            {
                if (commandData.Application.ActiveUIDocument == null) return Result.Cancelled;
                if (activeWindow != null && !activeWindow.IsClosed)
                {
                    activeWindow.Activate();
                    return Result.Succeeded;
                }
                activeWindow = new UpAndDown();
                new WindowInteropHelper(activeWindow).Owner = commandData.Application.MainWindowHandle;
                activeWindow.Show();
                return Result.Succeeded;
            }
            catch (Exception ex) { message = ex.Message; return Result.Failed; }
        }
    }
}
