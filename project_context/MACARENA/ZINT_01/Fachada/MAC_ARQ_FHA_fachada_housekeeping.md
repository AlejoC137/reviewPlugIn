# Auditoría y Housekeeping: `ARN_MODULO FACHADA` (`MAC_ARQ_FHA.rvt`)

**Fecha de ejecución:** `2026-12-08`  
**Familia:** `ARN_MODULO FACHADA` (`Family ID: 10791627`, categoría `Curtain Panels`, **584 instancias**)

---

## 1. Estructura Paramétrica de `ARN_MODULO FACHADA`

* **Parámetros de Tipo (definen la tipología y dimensiones):**
  * Visibilidad de sub-tipología: `Tipo 1`, `Tipo 2`, `Tipo 3`, `Tipo 4`, `Tipo 5`, `Tipo P` (`Integer` Yes/No).
  * Modo: `Ventana` (`Yes` en los 16 tipos actuales) y `Panel` (`No` en los 16 tipos actuales).
  * Medidas (m): `Alto`, `Profundo`, `Ancho`.
  * Materiales: `Mat Frame` (`<By Category>`), `Mat Glass` (`Glass`), `Mat Lamina` (`<By Category>`).
* **Parámetros de Instancia (control por ejemplar):**
  * `Angle`, `Ventana OffSet`, `Ventana Width`, `Ventana Left`, `Ventana Right`.

---

## 2. Tabla Completa de Housekeeping (Antes vs. Después)

Todos los 16 tipos fueron renombrados en vivo en Revit usando `revit_rename_types` y verificados mediante `get_all_used_types_of_families`:

| Type ID | Nombre Anterior | Nombre Final Verificado | Inst. | Visibilidad Real | Medidas (`H × P × A` m) | Hallazgo Detectado |
| :---: | :--- | :--- | :---: | :--- | :---: | :--- |
| `2139979` | `Módulo de fachada tipo 1 - A - 3.20` | `T1_V_H3.20_P0.83_A0.80` | 0 | `Tipo 1` · `Ventana` | `3.20 × 0.83 × 0.80` | Sin uso (0 inst.) |
| `16309628` | `Módulo de fachada tipo 1 - A - 2.45` | `T1_V_H3.45_P0.83_A0.80` | 0 | `Tipo 1` · `Ventana` | `3.45 × 0.83 × 0.80` | Nombre decía `2.45` pero `Alto = 3.45` (0 inst.) |
| `16365216` | `Módulo de fachada tipo 1 - B - 2.45` | `T1_V_H3.45_P0.85_A0.80` | 4 | `Tipo 1` · `Ventana` | `3.45 × 0.85 × 0.80` | Nombre decía `2.45` pero `Alto = 3.45` |
| `15792884` | `Módulo de fachada tipo 1 - B - 3.45` | `T1_V_H3.45_P0.88_A0.88` | 10 | `Tipo 1` · `Ventana` | `3.45 × 0.88 × 0.88` | Estandarizado |
| `6256071` | `Módulo de fachada tipo 2 - CORTO` | `T2_V_H2.68_P0.80_A0.80` | 76 | `Tipo 2` · `Ventana` | `2.68 × 0.80 × 0.80` | "CORTO" = `Profundo 0.80` |
| `2474603` | `Módulo de fachada tipo 2` | `T2_V_H2.68_P1.20_A0.80` | 55 | `Tipo 2` · `Ventana` | `2.68 × 1.20 × 0.80` | Principal Tipo 2 (`P=1.20`) |
| `6766292` | `Módulo de fachada tipo 6` | `T2_V_H2.68_P1.20_A0.80_DUP` | 1 | `Tipo 2` · `Ventana` | `2.68 × 1.20 × 0.80` | **Duplicado exacto** de `2474603` (instancia `6699442`) |
| `15142163` | `Módulo de fachada tipo 2 - CORTO 2 - 3.45` | `T2_V_H3.45_P0.80_A0.80` | 38 | `Tipo 2` · `Ventana` | `3.45 × 0.80 × 0.80` | Estandarizado |
| `14901825` | `Módulo de fachada tipo 3 - 1.95` | `T3_V_H1.95_P1.20_A0.80` | 25 | `Tipo 3` · `Ventana` | `1.95 × 1.20 × 0.80` | Estandarizado |
| `14673029` | `Módulo de fachada tipo 7` | `T3_V_H2.50_P1.20_A0.80` | 2 | `Tipo 3` · `Ventana` | `2.50 × 1.20 × 0.80` | Se llamaba "tipo 7" pero es `Tipo 3` (instancias `233377`, `233379`) |
| `2474605` | `Módulo de fachada tipo 3 - 3.20` | `T3_V_H3.20_P1.20_A0.80` | 157 | `Tipo 3` · `Ventana` | `3.20 × 1.20 × 0.80` | Estandarizado |
| `13949359` | `Módulo de fachada tipo 4` | `T3_V_H3.45_P1.20_A0.80` | 11 | `Tipo 3` · `Ventana` | `3.45 × 1.20 × 0.80` | Se llamaba `tipo 4` pero tenía activo `Tipo 3` |
| `2474607` | `Módulo de fachada tipo 4 - Panel` | `T4_V_H3.20_P1.20_A0.80` | 66 | `Tipo 4` · `Ventana` | `3.20 × 1.20 × 0.80` | Decía `Panel` pero tiene `Panel=No, Ventana=Yes` |
| `7009916` | `Módulo de fachada tipo 4 - Ventana` | `T4_V_H3.20_P1.20_A0.80_DUP` | 1 | `Tipo 4` · `Ventana` | `3.20 × 1.20 × 0.80` | **Duplicado exacto** de `2474607` (instancia `225189`) |
| `4608609` | `Módulo de fachada tipo 5` | `T5_V_H3.20_P1.20_A0.80` | 0 | `Tipo 5` · `Ventana` | `3.20 × 1.20 × 0.80` | Sin uso (0 inst.) |
| `4625079` | `Módulo de fachada tipo P` | `TP_V_H2.68_P1.00_A0.80` | 138 | `Tipo P` · `Ventana` | `2.68 × 1.00 × 0.80` | Estandarizado |

---

## 3. Evolución Histórica Registrada del Modelo

1. **`2026-11-13`:** Inspección inicial de arquitectura de anidamiento de 3 niveles (`PANEL TIPO 1` -> `CUA_FACHADA` + `Family2`).
2. **`2026-11-17`:** Modelo consolidado con `Módulo de fachada` (257 inst.), `Módulo de fachada_` (8 inst.), `Módulo de fachada sencillo` (56), `Módulo de fachada sencillo pequeño` (77) y `Módulo de pantalla` (145) = 543 paneles.
3. **`2026-12-08`:** Migración principal del proyecto hacia **`ARN_MODULO FACHADA`** (584 inst.) y **`Módulo de fachada Inferior`** (160 inst.), con limpieza/housekeeping de los 16 tipos de `ARN_MODULO FACHADA`.

---

## 4. Próximos Pasos Sugeridos

* Unificar las 2 instancias marcadas `_DUP` con `revit_delete_or_change_type` (`action: "change_type"`):
  * `6699442` (`6766292`) -> `2474603` (`T2_V_H2.68_P1.20_A0.80`)
  * `225189` (`7009916`) -> `2474607` (`T4_V_H3.20_P1.20_A0.80`)
* Auditar y aplicar el mismo housekeeping a **`Módulo de fachada Inferior`** (`Family ID: 11983263`, 160 instancias).
* Revisar los 3 tipos con `0` instancias (`2139979`, `16309628`, `4608609`) por si se desean purgar.
