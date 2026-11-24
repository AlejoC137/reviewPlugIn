using System;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitToSupabasePlugin.Services;
using RevitToSupabasePlugin.Views;

namespace RevitToSupabasePlugin
{
    /// <summary>
    /// Comando principal de Smart Selection Filter (equivalente al comando FILTER de AutoCAD).
    /// Abre una ventana WPF no modal conectada a Revit mediante ExternalEvent para permitir
    /// PickObject, evaluación en vivo y actualización instantánea de uidoc.Selection.SetElementIds().
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class CommandSmartSelectionFilter : IExternalCommand
    {
        private static SmartSelectionFilterWindow? _activeWindow;

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try
            {
                UIDocument? uidoc = commandData?.Application?.ActiveUIDocument;
                if (uidoc == null || uidoc.Document == null)
                {
                    Autodesk.Revit.UI.TaskDialog.Show(
                        "ARCA Review — Smart Selection Filter",
                        "Abre un proyecto (.rvt) o familia (.rfa) antes de iniciar el Filtro Inteligente de Selección.");
                    return Result.Cancelled;
                }

                // Si la ventana ya está abierta, traerla al frente
                if (_activeWindow != null && _activeWindow.IsLoaded)
                {
                    _activeWindow.Activate();
                    if (_activeWindow.WindowState == System.Windows.WindowState.Minimized)
                    {
                        _activeWindow.WindowState = System.Windows.WindowState.Normal;
                    }
                    return Result.Succeeded;
                }

                var handler = new SmartFilterExternalEventHandler();
                var extEvent = ExternalEvent.Create(handler);
                handler.SetExternalEvent(extEvent);

                var window = new SmartSelectionFilterWindow(uidoc, handler);
                _activeWindow = window;
                window.Closed += (s, e) => _activeWindow = null;

                // Vincular propietario a la ventana principal de Revit para mantener el Z-order correcto
                try
                {
                    IntPtr revitHandle = System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle;
                    if (revitHandle != IntPtr.Zero)
                    {
                        new System.Windows.Interop.WindowInteropHelper(window).Owner = revitHandle;
                    }
                }
                catch { }

                window.Show();
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                Autodesk.Revit.UI.TaskDialog.Show(
                    "Error — Smart Selection Filter",
                    $"No se pudo abrir el Filtro Inteligente de Selección:\n\n{ex.Message}");
                return Result.Failed;
            }
        }
    }
}
