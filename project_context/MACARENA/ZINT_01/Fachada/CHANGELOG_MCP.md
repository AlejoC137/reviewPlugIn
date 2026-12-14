# Historial de Cambios MCP (`reviewPlugIn`)

---

## `[2026-12-08]` Nueva Herramienta MCP: `revit_rename_types`

### Motivación
El MCP de `reviewPlugIn` permitía modificar parámetros de instancia (`revit_modify_parameters`) o cambiar ejemplares de un tipo a otro (`revit_delete_or_change_type`), pero no exponía un endpoint para renombrar `ElementType.Name` (`FamilySymbol.Name`) ni `Family.Name`.

### Archivos Modificados
1. **`RevitMcpServer.cs`** (`GetToolsManifest()`, líneas 631–654):
   * Registrado el esquema JSON de `revit_rename_types`.
   * Parámetro requerido: `renames` (arreglo de `{ type_id?: integer, family_id?: integer, new_name: string }`).
2. **`McpExternalEventHandler.cs`** (`ExecuteSingleTool()`, líneas 1219–1361):
   * Implementado `case "revit_rename_types":` con soporte para `ElementType` y `Family`.
   * **Estrategia de doble pase anti-colisión:** si un renombrado colisiona temporalmente con otro nombre dentro del mismo lote (por ejemplo, intercambio `A <-> B`), aplica un sufijo temporal `__TMP_<guid6>` en el pase 1 y asigna el nombre final en el pase 2.
   * Respuesta estructurada con `status`, `renamed_count`, `error_count`, `renamed` y `errors`.

### Despliegue y Validación en Vivo
* Compilado y desplegado en Revit por el usuario.
* Validado en vivo contra `G:\Mi unidad\CAUCE\MAC_ARQ_FHA.rvt` sobre los **16 tipos** de `ARN_MODULO FACHADA` (584 instancias).

### Pendiente Técnico Recomendado
* En `McpExternalEventHandler.cs` (línea 25), `DefaultTimeoutSeconds = 45` resulta corto cuando se renombran tipos de familias con cientos de instancias hospedadas en muros cortina (ej. `ARN_MODULO FACHADA`, ~50s por 1 tipo, >90s por 12 tipos). Se recomienda subir `DefaultTimeoutSeconds` a `180` o `300` en la próxima compilación.
