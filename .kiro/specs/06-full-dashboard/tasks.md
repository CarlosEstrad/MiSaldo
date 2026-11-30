# Implementation Plan

> Dashboard completo de F1: totales anuales, gastos por categoría y filtros.

## Overview

Se construye de adentro hacia afuera:
1. El motor pasa a trabajar con un rango de fechas (1) y la base gana los
   índices que el volumen necesita (2).
2. El dashboard resuelve alcances y estrena su contrato de respuesta (3).
3. Se suman, uno a uno, el bloque anual (4), el desglose y el filtro por
   categoría (5), y las señales para el cliente (6).
4. La prueba de rendimiento (7) y el cierre (8).

Las tareas 4, 5 y 6 van en orden porque editan el mismo caso de uso y el mismo
contrato. Cada tarea es pequeña y verificable; márcala completa solo cuando
compila y sus pruebas pasan. Las tareas marcadas con 🐳 necesitan **Docker
corriendo** (Testcontainers con PostgreSQL).

## Tasks

- [ ] 1. Rango de fechas en el motor
  - Agregar `DateRange` en `Domain.Common` (`Contains`, `Month`, `Year`, fin ≥
    inicio) y `FinancialPeriod.Range`.
  - Reemplazar `EngineInput.Period` por `EngineInput.Range` y ajustar los sitios
    que lo construyen, en código y pruebas.
  - Pruebas: `DateRange` (meses de 28 a 31 días, febrero bisiesto, rango
    inválido); las pruebas existentes del motor pasan con los mismos valores
    esperados.
  - _Requisitos: R1.2, R5.2, R8.1_

- [ ] 2. Índices por usuario y fecha
  - Índices compuestos en `income_transactions (UserId, Date)` y
    `(UserId, ReceivedDate)`, `expenses (UserId, Date)` y
    `expense_payments (UserId, Date)`, con la migración `DashboardIndexes`.
  - Pruebas 🐳: la migración se aplica sobre una base vacía (las suites
    existentes); el CI no detecta cambios pendientes del modelo.
  - _Requisitos: R7.2_

- [ ] 3. Alcances del dashboard y contrato de respuesta
  - `DashboardQuery` y `DashboardScope`: periodo actual, `periodId`, `month`
    (`yyyy-MM`) o `year`; más de uno es 400; arrastre según G3.
  - Respuesta con `scope` y `period` nulo en los alcances de mes y año, sin
    mover los campos actuales; parámetros nuevos en `GET /dashboard` y OpenAPI.
  - Una sola carga de movimientos por petición (G8).
  - Pruebas 🐳: cada alcance con valores exactos; arrastre del primer periodo del
    rango; alcance ambiguo, mes y año inválidos y periodo de otro usuario;
    las pruebas existentes del dashboard siguen pasando.
  - _Requisitos: R5.1, R5.2, R5.4, R5.5, R8.3_

- [ ] 4. Totales anuales y serie mensual
  - Bloque `annual` con el año del alcance (G4): ingreso recibido y gasto pagado
    del año y de cada uno de sus 12 meses, con el motor (G5).
  - Pruebas 🐳: valores exactos con movimientos en los bordes de mes y de año;
    meses sin movimientos en cero; la suma de los meses es el total anual.
  - _Requisitos: R1.1–R1.3, R3.1–R3.3, R8.1, R8.2_

- [ ] 5. Desglose y filtro por categoría
  - Bloque `byCategory` (G6) con nombre, marca de archivada, pagado, obligación
    y participación.
  - Filtro `categoryId` (G7): indicadores de gasto, desglose y bloque anual
    limitados a la categoría; caja, dinero libre, su marca y el consumo en
    `null`; 404 si la categoría no es del usuario.
  - Pruebas 🐳: la suma por categoría es el pagado total; categoría archivada con
    pagos; el filtro con cada alcance; categoría de otro usuario.
  - _Requisitos: R2.1–R2.4, R5.3, R5.4, R8.2, R8.3_

- [ ] 6. Señales de consumo y de datos
  - `budgetConsumptionHasData`, `budgetAlert` (≥ 0,80) y `hasData` en los
    indicadores, el desglose y el bloque anual.
  - Prueba de contrato con el conjunto de nombres de propiedad (G10).
  - Pruebas 🐳: consumo sin ingresos ni arrastre; consumo de 0,79, 0,80 y más;
    cuenta sin movimientos; dinero libre negativo con su marca.
  - _Requisitos: R4.1–R4.3, R6.1–R6.3_

- [ ] 7. 🐳 Rendimiento con 10.000 movimientos
  - Sembrar un usuario con 10.000 movimientos en dos años (ingresos recibidos,
    gastos y pagos en varias categorías).
  - Medir 30 lecturas tras un calentamiento, para el periodo, un mes y un año;
    el percentil 95 debe ser menor a 2 s. Si no se cumple, revisar las
    consultas antes de cambiar el diseño.
  - _Requisitos: R7.1, R7.3, R8.4_

- [ ] 8. Cierre
  - Verificar la suite completa en verde y el CI sin cambios pendientes del
    modelo.
  - README: el dashboard y sus parámetros.
  - Ajustar `design.md` a lo implementado si algo cambió.
  - _Requisitos: R8.1–R8.4_

## Task Dependency Graph

```json
{
  "waves": [
    { "id": 0, "tasks": ["1", "2"] },
    { "id": 1, "tasks": ["3"] },
    { "id": 2, "tasks": ["4"] },
    { "id": 3, "tasks": ["5"] },
    { "id": 4, "tasks": ["6"] },
    { "id": 5, "tasks": ["7"] },
    { "id": 6, "tasks": ["8"] }
  ]
}
```

```mermaid
graph TD
    T1[1. Rango de fechas en el motor]
    T2[2. Indices por usuario y fecha]
    T3[3. Alcances y contrato]
    T4[4. Totales anuales y serie mensual]
    T5[5. Desglose y filtro por categoria]
    T6[6. Senales de consumo y de datos]
    T7[7. Rendimiento 10.000 movimientos]
    T8[8. Cierre]

    T1 --> T3
    T3 --> T4
    T4 --> T5
    T5 --> T6
    T2 --> T7
    T6 --> T7
    T7 --> T8
```

## Notes

- **Sin cambios en los cálculos:** el motor solo cambia de entrada (rango en
  lugar de periodo); ninguna fórmula se toca.
- **Compatibilidad:** los campos actuales de la respuesta se conservan en el
  mismo lugar; los nuevos se agregan.
- **Docker:** las tareas 🐳 requieren el engine corriendo. La tarea 1 se prueba
  sin Docker.
