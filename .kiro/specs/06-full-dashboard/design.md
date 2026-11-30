# Diseño — Dashboard completo

## Overview

El dashboard actual calcula los indicadores de **un periodo**. Este spec lo
amplía sin cambiar la fuente de cálculo: todo sigue saliendo de
`FinancialEngine` (RNF-MAN-02, RF-REP-04).

- **Alcances.** Además del periodo actual o uno indicado, el dashboard acepta un
  **mes** o un **año**. Para eso el motor pasa a recibir un **rango de fechas**
  (`DateRange`) en lugar de un periodo; hoy solo usa `period.Contains(fecha)`,
  así que el cambio no altera ningún cálculo.
- **Bloque anual.** Totales del año calendario (ingreso recibido y gasto
  pagado) y la serie de sus 12 meses, calculados con el motor sobre cada mes.
- **Desglose por categoría.** El motor se ejecuta sobre los gastos de cada
  categoría; la suma de las partes es, por construcción, el total.
- **Filtro por categoría.** Limita los indicadores de gasto y omite los que
  mezclan ingresos y gastos.
- **Señales para el cliente:** si hay datos en cada bloque, si el consumo del
  presupuesto tiene datos y si superó el 80 %.
- **Rendimiento:** índices compuestos por usuario y fecha, una sola carga de
  movimientos por petición, y una prueba con 10.000 movimientos.

### Estructura de la solución (lo que se agrega o cambia)

```
src/
├── MiSaldo.Domain/
│   ├── Common/DateRange.cs                    # rango inclusivo de fechas
│   ├── Periods/FinancialPeriod.cs             # expone Range
│   └── Engine/EngineInput.cs                  # Range en lugar de Period
├── MiSaldo.Application/
│   └── Dashboard/
│       ├── DashboardScope.cs                  # resuelve periodo / mes / año / actual
│       ├── DashboardUseCase.cs                # arma el dashboard con el motor
│       └── DashboardDtos.cs                   # contrato de respuesta
├── MiSaldo.Infrastructure/
│   └── Persistence/Migrations/*_DashboardIndexes.cs
└── MiSaldo.Api/
    └── Movements/MovementControllers.cs       # parámetros nuevos de GET /dashboard
tests/
├── MiSaldo.Domain.Tests/Engine/               # motor con DateRange
└── MiSaldo.Api.Tests/
    ├── DashboardEndpointsTests.cs             # alcances, anual, categorías, filtros
    └── DashboardPerformanceTests.cs           # 10.000 movimientos
```

## Architecture

| # | Decisión | Motivo |
|---|---|---|
| G1 | `DateRange(Start, End)` en `Domain.Common`, con `Contains` y validación de fin ≥ inicio. `FinancialPeriod.Range` lo expone. `EngineInput.Period` se reemplaza por `EngineInput.Range`; los 15 sitios que lo construyen pasan `period.Range`. | El motor ya solo necesita el rango. Un mes o un año no son periodos: crear un `FinancialPeriod` ficticio inventaría un tipo de periodo que no existe. |
| G2 | Una sola petición resuelve **un alcance**: el periodo actual (por defecto), `periodId`, `month` (`yyyy-MM`) o `year`. Más de uno a la vez es 400. | R5.1; sin combinaciones ambiguas. |
| G3 | Arrastre por alcance: periodo → su saldo inicial, como hoy. Mes o año → el saldo inicial del **primer periodo que empieza dentro del rango**; cero si ninguno empieza ahí. | R5.2. Si los periodos no coinciden con los meses (inicio el día 5), los movimientos anteriores a ese periodo cuentan sin arrastre; es la lectura más simple de "el primer periodo del rango". |
| G4 | El bloque anual usa el año del alcance: el indicado, el del mes, o el de la **fecha de inicio** del periodo. Sin arrastre (RN-F13 son flujos del año). | R1.1. |
| G5 | Los 12 meses se calculan ejecutando el motor sobre cada mes; los totales anuales, sobre el año completo. | R3.3 (la suma de los meses es el total) se cumple por construcción, y todo sale del motor (R1.2). |
| G6 | Desglose: los gastos del rango se agrupan por `CategoryId` y el motor se ejecuta por grupo; `share` = pagado de la categoría ÷ pagado total, con 4 decimales. Aparece toda categoría con algo pagado o pendiente en el alcance, primero las que más pagaron. Las archivadas aparecen marcadas. `name` es nulo solo si la categoría ya no existiera (el gasto no tiene llave foránea hacia ella). | R2.1–R2.3. La suma de lo pagado por categoría es el pagado total; la suma de `share` puede diferir de 1 por redondeo. |
| G7 | Filtro `categoryId`: el motor recibe solo los gastos de esa categoría. Ingreso recibido y arrastre se entregan igual; caja, dinero libre, su marca de negativo, el consumo del presupuesto y sus dos señales se devuelven `null`. Una categoría que no es del usuario es 404. | R5.3, R5.4. Caja o dinero libre con una sola categoría de gasto serían cifras engañosas. |
| G8 | Una sola carga de movimientos por petición: el rango unión del alcance y su año. El motor filtra por fecha, así que recibir de más no cambia ningún resultado. | R7: dos consultas (ingresos y gastos con sus pagos) en lugar de una por bloque. |
| G9 | Índices compuestos nuevos: `income_transactions (UserId, Date)` y `(UserId, ReceivedDate)`, `expenses (UserId, Date)`, `expense_payments (UserId, Date)`, en la migración `DashboardIndexes`. | R7.2; hoy solo existe el índice por `UserId`. |
| G10 | Las claves de los indicadores son los nombres de propiedad del JSON (`cashOnHand`, `freeMoney`, …). Son parte del contrato: una prueba falla si cambian. | R6.1 sin duplicar nombres en otra lista; los textos de ayuda viven en el cliente. |
| G11 | `budgetConsumption` sigue siendo una razón (0,2500 = 25 %), con `budgetConsumptionHasData` (denominador distinto de cero) y `budgetAlert` (consumo ≥ 0,80). La alerta se evalúa sobre el consumo ya redondeado a 4 decimales, el mismo que ve el cliente. `hasData` es verdadero si hay ingreso recibido, gasto pagado, obligaciones o arrastre. | R4.2, R4.3, D-09. |
| G12 | La respuesta conserva los campos actuales en el mismo lugar y agrega `scope`, `byCategory`, `annual` y las señales; `period` pasa a ser nulo en los alcances de mes y año. | El contrato crece sin romper a quien ya lo lee. |

## Components and Interfaces

### Endpoint

`GET /api/v1/dashboard` (correo verificado, como hoy)

| Parámetro | Valores | Efecto |
|---|---|---|
| *(ninguno)* | — | Periodo que contiene hoy; 404 `period.none_for_date` si no hay (CP-20) |
| `periodId` | GUID | Ese periodo; 404 si no existe o es de otro usuario |
| `month` | `yyyy-MM` | Del día 1 al último día del mes |
| `year` | `yyyy` | Del 1 de enero al 31 de diciembre |
| `categoryId` | GUID | Filtro por categoría, combinable con cualquier alcance |

Errores nuevos: 400 `dashboard.ambiguous_scope` (más de un alcance), 400
`dashboard.invalid_month` / `dashboard.invalid_year`, 404 `category.not_found`.

### Respuesta

```jsonc
{
  "scope": { "kind": "Period", "startDate": "2026-01-01", "endDate": "2026-01-31",
             "periodId": "…", "month": null, "year": null, "categoryId": null },
  "period": { /* PeriodDto, solo en el alcance de periodo */ },
  "currency": "COP",
  "hasData": true,
  "receivedIncome": "2000000",
  "paidExpense": "500000",
  "outstandingObligations": "300000",
  "carryOver": "0",
  "cashOnHand": "1500000",            // null con categoryId
  "reserved": "300000",
  "freeMoney": "1200000",             // null con categoryId
  "freeMoneyIsNegative": false,       // null con categoryId
  "budgetConsumption": 0.25,          // null con categoryId
  "budgetConsumptionHasData": true,   // null con categoryId
  "budgetAlert": false,               // null con categoryId
  "byCategory": {
    "hasData": true,
    "items": [ { "categoryId": "…", "name": "Arriendo/vivienda", "isArchived": false,
                 "paidExpense": "500000", "outstandingObligations": "300000", "share": 1.0 } ]
  },
  "annual": {
    "year": 2026, "hasData": true,
    "receivedIncome": "2000000", "paidExpense": "500000",
    "months": [ { "month": 1, "receivedIncome": "2000000", "paidExpense": "500000" } /* … 12 */ ]
  }
}
```

### Tipos

```csharp
// Domain
public readonly record struct DateRange(DateOnly Start, DateOnly End)
{
    public bool Contains(DateOnly date);
    public static DateRange Month(int year, int month);
    public static DateRange Year(int year);
}

// Application
public enum DashboardScopeKind { Period, Month, Year }
public sealed record DashboardQuery(Guid? PeriodId, string? Month, int? Year, Guid? CategoryId);
```

## Data Models

- **Sin tablas ni columnas nuevas.** Los saldos se siguen calculando en cada
  lectura (RNF-DAT-07).
- **Índices nuevos** (migración `DashboardIndexes`, G9).
- **`EngineInput`:** `Range` reemplaza a `Period` (G1). `PeriodIndicators` no
  cambia.

## Error Handling

| Situación | Respuesta |
|---|---|
| Más de un alcance (`periodId`, `month`, `year`) | 400 `dashboard.ambiguous_scope` |
| `month` que no es `yyyy-MM` o mes fuera de 1–12 | 400 `dashboard.invalid_month` |
| `year` numérico fuera de 1–9999 | 400 `dashboard.invalid_year` |
| `year` que no es un número | 400 `request.invalid` (falla al leer el parámetro, antes del caso de uso) |
| `periodId` inexistente o de otro usuario | 404 `period.not_found` |
| Sin periodo para hoy (alcance por defecto) | 404 `period.none_for_date` |
| `categoryId` inexistente o de otro usuario | 404 `category.not_found` |

Ninguna respuesta de error revela si el recurso existe para otro usuario
(RNF-SEG-05).

## Testing Strategy

- **Dominio (sin Docker):** `DateRange` (límites, mes de 28 a 31 días, año
  bisiesto, rango inválido); el motor da los mismos resultados con
  `period.Range` que antes (las pruebas existentes se ajustan sin cambiar
  valores esperados).
- **API 🐳 con valores exactos:**
  - Totales anuales y serie mensual con movimientos el 31 de enero, el 1 de
    febrero, el 31 de diciembre y el 1 de enero del año siguiente.
  - La suma de los 12 meses es igual al total anual; la suma por categoría es
    igual al pagado total.
  - Desglose con una categoría archivada que tiene pagos en el rango.
  - Cada alcance (actual, periodo, mes, año) y el arrastre del primer periodo
    del rango.
  - Filtro por categoría: indicadores de gasto limitados y los mezclados en
    `null`.
  - Consumo sin datos, consumo al 80 % y sobre el 80 %.
  - Señales de datos con una cuenta vacía.
  - Errores: alcance ambiguo, mes y año inválidos, periodo y categoría de otro
    usuario (CP-07).
  - Contrato: el conjunto de nombres de propiedad de la respuesta (G10).
- **Rendimiento 🐳:** un usuario con 10.000 movimientos repartidos en dos años;
  tras un calentamiento, 30 lecturas de cada alcance; el percentil 95 es menor a
  2 s (RNF-REN-01). Corre en el CI como el resto y lleva la categoría
  `Performance` para omitirla en local. Resultado al implementar: entre 104 ms
  (año con filtro por categoría) y 311 ms (periodo actual).

## Correctness Properties

1. **Una sola fuente de cálculo:** todo número del dashboard sale de
   `FinancialEngine`; la API solo agrupa y formatea.
2. **Sin doble conteo:** cada pago o ingreso recibido cuenta en el mes, el año y
   la categoría de su propia fecha, una sola vez (RN-M02, RN-M03).
3. **Las partes suman el todo:** los 12 meses suman los totales anuales y las
   categorías suman el gasto pagado del rango.
4. **El rango no cambia los resultados:** pasar `period.Range` al motor da los
   mismos indicadores que el periodo.
5. **Nada engañoso con filtro:** con `categoryId`, ningún indicador que mezcla
   ingresos y gastos se entrega.
6. **Sin datos ajenos:** un periodo o una categoría de otro usuario es 404, y
   los movimientos de otro usuario nunca entran en el cálculo (CP-07).
7. **Valores reales:** el dinero libre negativo se entrega tal cual (RF-DSH-09).

## Trazabilidad requisito → componente

| Requisito | Componentes principales |
|---|---|
| R1 Totales anuales | `GetDashboardHandler` (bloque anual), `DateRange.Year` |
| R2 Gastos por categoría | `GetDashboardHandler` (desglose), `ICategoryRepository` |
| R3 Ingresos contra gastos | `GetDashboardHandler` (serie mensual), `DateRange.Month` |
| R4 Consumo del presupuesto | `budgetConsumptionHasData`, `budgetAlert` |
| R5 Filtros | `DashboardScope`, `DashboardQuery`, parámetros del endpoint |
| R6 Ayudas y estados vacíos | nombres de propiedad estables, `hasData` por bloque |
| R7 Rendimiento | migración `DashboardIndexes`, carga única (G8), `DashboardPerformanceTests` |
| R8 Pruebas | `DashboardEndpointsTests`, `DashboardPerformanceTests`, pruebas de dominio |
