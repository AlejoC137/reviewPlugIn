using System;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitToSupabasePlugin.Views;

namespace RevitToSupabasePlugin
{
    [Transaction(TransactionMode.Manual)]
    public class CommandNsr10Audit : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try
            {
                UIApplication uiApp = commandData.Application;
                if (uiApp.ActiveUIDocument == null || uiApp.ActiveUIDocument.Document == null)
                {
                    Autodesk.Revit.UI.TaskDialog.Show("ARCA Review — NSR-10", "Abre un proyecto (.rvt) para iniciar la Auditoría NSR-10 Título K.");
                    return Result.Cancelled;
                }

                var window = new Nsr10AuditWindow(uiApp);
                window.ShowDialog();
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                Autodesk.Revit.UI.TaskDialog.Show("Error — Auditoría NSR-10", $"Ocurrió un error al abrir la Auditoría NSR-10:\n\n{ex.Message}");
                return Result.Failed;
            }
        }
    }
}
