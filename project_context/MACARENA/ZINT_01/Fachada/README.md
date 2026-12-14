# Pre-Contexto del Proyecto BIM & Plugin (`MAC_ARQ_FHA.rvt` + `reviewPlugIn`)

> **Propósito:** Este directorio (`project_context/`) contiene el contexto vivo, historial de cambios y resultados de auditoría del proyecto Revit **`MAC_ARQ_FHA.rvt`** trabajado con IA mediante el MCP de **`reviewPlugIn`**, para que futuras conversaciones tengan contexto inmediato sin repetir análisis.

---

## 1. Datos de Sesión y Modelo Activo

* **Archivo Revit:** `G:\Mi unidad\CAUCE\MAC_ARQ_FHA.rvt`
* **Proyecto Supabase activo:** `macarena` (`diegoa.patinoa@gmail.com`)
* **Workshared:** `false`
* **Vista 3D principal observada:** `{3D}` (`ID: 15396255`, 220 elementos visibles en el estado actual)
* **Niveles del proyecto:**
  * `Nivel 1` (`ID: 933`) — `0.00 m`
  * `Nivel 2` (`ID: 1679`) — `+14.32 m`
  * `Nivel 3` (`ID: 171820`) — `+21.22 m`
  * `Nivel 4` (`ID: 171886`) — `+24.966 m`
  * `Nivel 5` (`ID: 171959`) — `+29.40 m`

---

## 2. Inventario Actual de Familias en Uso (`MAC_ARQ_FHA.rvt`)

Estado verificado al cierre de la sesión (`2026-12-08`):

| Categoría | Familia | Family ID | Instancias | Notas |
| :--- | :--- | :---: | :---: | :--- |
| `Curtain Panels` | **`ARN_MODULO FACHADA`** | `10791627` | **584** | 16 tipos — **Housekeeping de nombres completado** |
| `Curtain Panels` | **`Módulo de fachada Inferior`** | `11983263` | **160** | Pendiente de análisis/housekeeping si se requiere |
| `Curtain Panels` | `Módulo de fachada` | `1070802` | **7** | Familia previa remanente |
| `Curtain Panels` | `Módulo de fachada sencillo pequeño` | `807665` | **1** | Familia previa remanente |
| `Curtain Panels` | `System Panel` | `6936721` | **1** | Panel de sistema |
| `Walls` | `Muros 1` | `751648` | **1** | Muro atípico |
| `Walls` | `Panel atípico de muro cortina fachada 1` | `234617` | **1** | Panel atípico |
| `Walls` | `Panel atípico de muro cortina fachada 2` | `235221` | **1** | Panel atípico |
| `Railings` | `Barandillas 1`, `Barandillas fachada 1..4` | varios | **5** | 1 instancia c/u |
| `Title Blocks` | `CAUCE_rotulo_horizontal_Carta` | `1091525` | **2** | Rótulos |
| `Generic Annotations` | `Norte_anotativo` | `564766` | **1** | Símbolo norte |

---

## 3. Convención de Nomenclatura Adoptada (Fachada)

Para los tipos de **`ARN_MODULO FACHADA`**, se estandarizó la convención basada en **visibilidad de tipología + medidas (en metros)**:

```text
T{1..5|P}_{V|P}_H{Alto}_P{Profundo}_A{Ancho}[_DUP]
```

* **`T1..T5` / `TP`:** Parámetro booleano de visibilidad activo (`Tipo 1`..`Tipo 5` o `Tipo P`).
* **`V` / `P`:** `V` si `Ventana = Yes`, `P` si `Panel = Yes`.
* **`H` / `P` / `A`:** `Alto`, `Profundo` y `Ancho` en metros (2 decimales).
* **`_DUP`:** Marca temporal para tipos duplicados idénticos en parámetros de tipo pendientes de unificación.

---

## 4. Notas Operativas Críticas para Futuras Sesiones de IA

> [!WARNING]
> **Timeout de 45s en `McpExternalEventHandler` al editar `ARN_MODULO FACHADA`:**
> Renombrar tipos de `ARN_MODULO FACHADA` (584 instancias en muros cortina) dispara una regeneración interna de Revit que tarda **~50 segundos** para 1 tipo y **>90 segundos** para un lote de 12 tipos.
> * `McpExternalEventHandler.cs` tiene `DefaultTimeoutSeconds = 45`.
> * Aunque la herramienta MCP devuelva `Timeout (45s)`, **Revit continúa ejecutando la transacción hasta completarla** (no reenviar la misma petición ni saturar la cola; verificar primero con `get_all_used_types_of_families`).
> * Para operaciones sobre familias pesadas, ejecutar **uno por uno** si el usuario lo solicita o aumentar `DefaultTimeoutSeconds` en `McpExternalEventHandler.cs`.

---

## 5. Índice de Documentos en esta Carpeta

* [MAC_ARQ_FHA_fachada_housekeeping.md](./MAC_ARQ_FHA_fachada_housekeeping.md) — Auditoría completa de los 16 tipos de `ARN_MODULO FACHADA`, evolución histórica del modelo y tabla final verificada.
* [CHANGELOG_MCP.md](./CHANGELOG_MCP.md) — Registro de herramientas agregadas al plugin (`revit_rename_types`) y pendientes técnicos.
