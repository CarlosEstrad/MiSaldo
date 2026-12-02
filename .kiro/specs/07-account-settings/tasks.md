# Implementation Plan

> Ajustes de cuenta: zona horaria, formato de fecha, cambio de correo, y
> observaciones y tipo en los movimientos.

## Overview

Se construye en este orden:
1. El modelo y su migración (1).
2. La zona horaria y el formato en la configuración (2), y el "hoy" del usuario
   en los periodos y movimientos (3).
3. El cambio de correo: plantillas y notificador (4), solicitud y confirmación
   (5).
4. Observaciones y tipo de ingreso en la API (6).
5. El cierre (7).

Cada tarea es pequeña y verificable; márcala completa solo cuando compila y sus
pruebas pasan. Las tareas marcadas con 🐳 necesitan **Docker corriendo**
(Testcontainers con PostgreSQL y Mailpit).

## Tasks

- [x] 1. Modelo y migración
  - `TimeZoneMode`, `DateFormatPreference`, `IncomeType` y el propósito
    `EmailChange`.
  - `UserSettings.TimeZone`, `TimeZoneMode` y `DateFormat`; `UserProfile.ChangeEmail`;
    `OneTimeToken.NewEmail`; `IncomeTransaction.Type` y `Notes`;
    `Expense.Notes`.
  - Migración `AccountSettingsAndNotes` con los valores para las filas
    existentes.
  - Pruebas: reglas de dominio de cada cambio; 🐳 la migración deja los ingresos
    existentes en `Other` y la configuración en `America/Bogota`.
  - _Requisitos: R1.1, R1.4, R2.1, R3.4, R4.1, R5.1, R5.2_

- [x] 2. 🐳 Zona horaria del dispositivo y formato en la configuración
  - `timeZone` opcional en el registro y el login: en modo `Automatic` se
    guarda; en `Manual` se ignora; una zona inválida no hace fallar la petición.
  - `timeZoneMode`, `timeZone` y `dateFormat` en `GET` y `PUT /settings`,
    opcionales en el `PUT`; 400 `settings.invalid_time_zone` con una zona
    inválida o `Manual` sin zona.
  - Comprobación al arrancar de que `America/Bogota` se resuelve.
  - Pruebas: el login guarda la zona en modo automático y no la toca con la
    zona fijada; una zona inválida no impide entrar; el registro guarda la zona
    inicial; los valores de `/settings` se guardan y omitirlos los conserva;
    cambiar la zona no mueve fechas.
  - _Requisitos: R1.1–R1.5, R1.8, R2.1, R2.2, R6.2_

- [x] 3. "Hoy" del usuario
  - `UserCalendar` por petición; usarlo en `PeriodHandlers` y
    `PeriodWriteRules`. El registro conserva la zona por defecto.
  - Pruebas: reloj fijo con dos zonas a ambos lados de la medianoche (periodo
    activo para una, vencido para la otra); 🐳 la fecha por defecto de un
    ingreso recibido y las reglas de escritura siguen la zona del usuario.
  - _Requisitos: R1.6, R1.7, R6.1_

- [x] 4. Correos del cambio de correo
  - Plantillas `confirm-email-change` y `email-change-notice` en español e
    inglés, texto y HTML; dos métodos nuevos en `IAccountNotifier` y sus
    implementaciones (SMTP, en memoria y la de pruebas).
  - Pruebas: armado de cada correo (idioma, enlace, correo enmascarado);
    🐳 llegan a Mailpit.
  - _Requisitos: R3.3_

- [ ] 5. 🐳 Solicitar y confirmar el cambio de correo
  - `POST /auth/email-change` (sesión, contraseña actual) y
    `POST /auth/email-change/confirm` (pública), según H7 a H12.
  - Pruebas con Mailpit: flujo completo con aviso, confirmación, login con el
    correo nuevo y sesiones revocadas; sin efecto sin confirmar, con enlace
    usado, vencido o reemplazado, y con correo tomado (misma respuesta que uno
    libre); contraseña incorrecta cuenta el intento y bloquea.
  - _Requisitos: R3.1–R3.7, R6.3, R6.4_

- [ ] 6. 🐳 Observaciones y tipo de ingreso en la API
  - `notes` en ingresos y gastos, `type` en ingresos, en crear, editar y
    consultar; redacción de los `record` de petición y comando (H14).
  - Pruebas: crear, editar y consultar; notas de más de 500 caracteres y tipo
    desconocido dan 400; las notas no aparecen en los logs.
  - _Requisitos: R4.1–R4.3, R5.1, R5.3, R6.5_

- [ ] 7. Cierre
  - Suite completa en verde, sin cambios pendientes del modelo y con la
    cobertura mínima.
  - README: zona horaria, formato de fecha, cambio de correo y los campos
    nuevos de los movimientos.
  - Ajustar `design.md` a lo implementado.
  - _Requisitos: R6.1–R6.5_

## Task Dependency Graph

```json
{
  "waves": [
    { "id": 0, "tasks": ["1"] },
    { "id": 1, "tasks": ["2", "4", "6"] },
    { "id": 2, "tasks": ["3", "5"] },
    { "id": 3, "tasks": ["7"] }
  ]
}
```

```mermaid
graph TD
    T1[1. Modelo y migracion]
    T2[2. Zona del dispositivo y formato]
    T3[3. Hoy del usuario]
    T4[4. Correos del cambio de correo]
    T5[5. Solicitar y confirmar el cambio]
    T6[6. Notas y tipo de ingreso]
    T7[7. Cierre]

    T1 --> T2
    T1 --> T4
    T1 --> T6
    T2 --> T3
    T4 --> T5
    T3 --> T7
    T5 --> T7
    T6 --> T7
```

## Notes

- **Compatibilidad:** los campos nuevos de `/settings`, `timeZone` en el registro
  y el login, `notes` y `type` son opcionales en las peticiones; los clientes
  actuales siguen funcionando.
- **El frontend envía la zona:** el spec 08 (R2.5) toma la zona del navegador y
  la envía al registrarse y al iniciar sesión.
- **Zona horaria en el despliegue:** la imagen de producción debe incluir la
  base de zonas (`tzdata`); la API no arranca sin ella (H1).
- **Docker:** las tareas 🐳 requieren el engine corriendo.
