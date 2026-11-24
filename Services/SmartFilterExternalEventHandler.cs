using System;
using System.Collections.Concurrent;
using Autodesk.Revit.UI;

namespace RevitToSupabasePlugin.Services
{
    /// <summary>
    /// Manejador de ExternalEvent con cola FIFO segura para hilos.
    /// Permite ejecutar operaciones de la API de Revit (PickObject, evaluación de filtros,
    /// autocompletado de valores y SetElementIds) desde la ventana WPF no modal sin perder peticiones.
    /// </summary>
    public class SmartFilterExternalEventHandler : IExternalEventHandler
    {
        private readonly ConcurrentQueue<Action<UIApplication>> _queue = new ConcurrentQueue<Action<UIApplication>>();
        private ExternalEvent? _externalEvent;

        public void SetExternalEvent(ExternalEvent externalEvent)
        {
            _externalEvent = externalEvent;
        }

        public void Enqueue(Action<UIApplication> action)
        {
            if (action == null) return;
            _queue.Enqueue(action);
            _externalEvent?.Raise();
        }

        /// <summary>
        /// Encola una acción descartando acciones pendientes anteriores (ideal para evaluaciones en vivo con debounce).
        /// </summary>
        public void EnqueueLatest(Action<UIApplication> action)
        {
            if (action == null) return;
            while (_queue.TryDequeue(out _)) { }
            _queue.Enqueue(action);
            _externalEvent?.Raise();
        }

        public void Execute(UIApplication app)
        {
            while (_queue.TryDequeue(out var action))
            {
                try
                {
                    action(app);
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                    // Cancelación normal por tecla ESC durante PickObject
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[SmartSelectionFilter] Error en ExternalEvent: {ex}");
                }
            }
        }

        public string GetName() => "ARCA_SmartSelectionFilter_ExternalEventHandler";
    }
}
