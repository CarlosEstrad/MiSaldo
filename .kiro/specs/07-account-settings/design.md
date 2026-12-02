# Diseño — Ajustes de cuenta

## Overview

Tres grupos de cambios pequeños sobre lo existente:

- **Zona horaria y formato de fecha.** `UserSettings` gana `TimeZone` (IANA,
  `America/Bogota` por defecto), `TimeZoneMode` y `DateFormat`. La zona se toma
  **del dispositivo con que el usuario entra**: el cliente la envía al
  registrarse y al iniciar sesión, y se guarda mientras el usuario no la fije a
  mano. Un servicio por petición, `UserCalendar`, calcula el "hoy" del usuario y
  reemplaza a los sitios que hoy usan la zona fija de Colombia, salvo la
  validación de edad del registro.
- **Cambio de correo con verificación.** Un caso de uso pide el cambio
  (con la contraseña actual), envía un enlace al correo nuevo y un aviso al
  actual; otro lo confirma con el enlace. El correo nuevo viaja en el propio
  token de un solo uso.
- **Observaciones y tipo de ingreso.** Ingresos y gastos aceptan `notes`
  opcionales; los ingresos ganan `type`.

Todo entra con una sola migración. No cambia ninguna fórmula del motor.

### Estructura de la solución (lo que se agrega o cambia)

```
src/
├── MiSaldo.Domain/
│   ├── Accounts/
│   │   ├── UserSettings.cs              # TimeZone, TimeZoneMode, DateFormat
│   │   ├── TimeZoneMode.cs              # nuevo: Automatic o Manual
│   │   ├── DateFormatPreference.cs      # nuevo
│   │   ├── UserProfile.cs               # ChangeEmail
│   │   └── OneTimeToken.cs              # propósito EmailChange y NewEmail
│   ├── Incomes/IncomeTransaction.cs     # Type, Notes
│   ├── Incomes/IncomeType.cs            # nuevo
│   ├── Common/MovementNotes.cs          # nuevo: recorta, vacío = null, máx. 500
│   └── Expenses/Expense.cs              # Notes
├── MiSaldo.Application/
│   ├── Abstractions/IAccountNotifier.cs # dos correos nuevos
│   ├── Common/UserCalendar.cs           # "hoy" del usuario, por petición
│   ├── Common/TimeZones.cs              # validar y resolver zonas IANA, comprobación al arrancar
│   ├── Common/EmailMask.cs              # a***@dominio para el aviso
│   ├── Accounts/ChangeEmail.cs          # solicitar y confirmar
│   ├── Accounts/Login.cs, RegisterUser.cs   # zona del dispositivo
│   ├── Settings/SettingsUseCases.cs     # zona y formato
│   └── Movements/*                      # notes y type
├── MiSaldo.Infrastructure/
│   ├── Email/Templates/                 # confirm-email-change, email-change-notice (es/en)
│   └── Persistence/Migrations/*_AccountSettingsAndNotes.cs
└── MiSaldo.Api/
    ├── Auth/AuthController.cs           # timeZone en register y login
    └── Auth/EmailChangeController.cs    # nuevo: email-change y email-change/confirm
```

## Architecture

| # | Decisión | Motivo |
|---|---|---|
| H1 | La zona se guarda como identificador IANA y se resuelve con `TimeZoneInfo.FindSystemTimeZoneById`. `TimeZones.EnsureAvailable()` (llamado en `ServiceRegistration`) comprueba al arrancar que la base de zonas del sistema resuelva `America/Bogota`; si no, la API no arranca. `TimeZones.Resolve` normaliza y valida, y `TimeZones.Find` devuelve la zona o null. | .NET resuelve nombres IANA en Linux con `tzdata` y en Windows con ICU. NodaTime evitaría depender del sistema, pero agrega una biblioteca y cambiaría `IClock`; la comprobación al arrancar convierte la dependencia en un fallo visible al desplegar. |
| H1b | **La zona sigue al dispositivo.** El registro y el login aceptan `timeZone` opcional (la zona IANA del dispositivo). En modo `Automatic` (por defecto) el sistema la guarda; en modo `Manual` la ignora. Una zona inválida o ausente no hace fallar el login: se conserva la que había. Nunca se deduce de la IP. | Decisión del usuario: el "hoy" sigue al lugar desde donde entra. El dispositivo conoce su zona con exactitud; la geolocalización por IP falla con VPN o datos móviles y suma un dato personal (Ley 1581). |
| H1c | La zona es **por usuario**, no por sesión: el último inicio de sesión manda. Dos dispositivos en zonas distintas comparten el "hoy" del último que entró. | Un solo "hoy" a la vez para periodos y reglas de escritura, y la preferencia vive en el servidor (RF-CFG-02). |
| H2 | `UserCalendar` (scoped) carga una vez por petición la zona del usuario y expone `TodayAsync()`; `TodayFor(settings)` sirve cuando la configuración ya está cargada. Lo usan `PeriodHandlers` y `PeriodWriteRules` (y por ellos el dashboard y los movimientos). Sin usuario o sin zona válida, usa la zona por defecto. | R1.3 en un solo lugar; sin consultas repetidas. |
| H3 | La validación de edad del registro sigue con la zona fija de Colombia de `RegistrationOptions`. | R1.4: el visitante aún no tiene configuración. |
| H4 | `DateFormatPreference` es un enum cerrado: `DayMonthYear` (por defecto), `MonthDayYear`, `YearMonthDay`. La API sigue en ISO 8601. | R2: el formato es solo de presentación. |
| H5 | `PUT /settings` acepta `timeZoneMode`, `timeZone` y `dateFormat` **opcionales**: si faltan, se conservan los actuales. `Manual` exige `timeZone`; volver a `Automatic` conserva la zona hasta el siguiente login. | Los clientes actuales no se rompen; RF-CFG-04 permite fijar la zona a mano. |
| H6 | El correo nuevo se guarda en una columna nueva `NewEmail` del token de un solo uso, con el propósito nuevo `EmailChange`. | Es el mismo ciclo de vida (hash, vencimiento, consumo) que la verificación; una tabla aparte duplicaría esa lógica. |
| H7 | Solicitud: `POST /api/v1/auth/email-change` con sesión, cuerpo `{ newEmail, currentPassword }`. Con contraseña incorrecta responde el 401 genérico del login y cuenta el intento (puede bloquear la cuenta). | R3.1, R3.2. Bajo `/auth/*` hereda el límite estricto de solicitudes. Va en un controlador propio, `EmailChangeController`, porque `AuthController` es `[AllowAnonymous]` a nivel de clase. |
| H8 | Con la solicitud válida: se consumen los cambios pendientes anteriores (R3.7), se avisa al correo actual (R3.3), y **solo si el correo nuevo está libre** se crea el token y se envía el enlace. La respuesta es siempre 202. | R3.5: el que pide no sabe si el correo está tomado, y el dueño de ese otro correo no recibe un enlace que no serviría. |
| H9 | Confirmación: `POST /api/v1/auth/email-change/confirm` **anónima**, cuerpo `{ token }`. Cambia el correo del perfil, lo marca verificado y revoca **todas** las sesiones; el usuario vuelve a entrar con el correo nuevo. | El enlace puede abrirse en otro dispositivo; el token prueba que se controla el buzón nuevo. Cerrar todas las sesiones es más simple y más seguro que conservar una. |
| H10 | Si al confirmar el correo ya pertenece a otra cuenta (se registró en el intermedio), el token se consume y la respuesta es el mismo 400 de enlace inválido. | R3.5, sin revelar la otra cuenta. |
| H11 | El aviso al correo actual muestra el correo nuevo enmascarado (`a***@gmail.com`) y recomienda cambiar la contraseña si no fue el usuario. | El dueño reconoce la acción sin que el correo exponga la dirección completa. |
| H12 | El enlace vence en 24 horas, como la verificación (`AuthenticationOptions.EmailChangeTokenLifetime`). | Consistencia; configurable. |
| H13 | `notes` opcional (≤ 500 caracteres) en ingresos y gastos; `type` en ingresos, opcional en la petición con `Other` por defecto. Los ingresos existentes quedan en `Other`. Al editar (`PUT`), un `type` o unas `notes` omitidos conservan su valor, y unas `notes` vacías las borran: la misma regla de `/settings`. | R4, R5.2; los clientes actuales no se rompen. |
| H14 | Los `record` de petición y comando de ingresos y gastos se redactan en `ToString()`. | R4.3: MVC registra los argumentos de las acciones a nivel Trace. |

## Components and Interfaces

### Configuración

| Campo de `/settings` | Valores | Por defecto |
|---|---|---|
| `timeZoneMode` | `Automatic` (la del dispositivo al entrar), `Manual` (fijada) | `Automatic` |
| `timeZone` | identificador IANA válido; se puede enviar solo con `Manual` | `America/Bogota` |
| `dateFormat` | `DayMonthYear`, `MonthDayYear`, `YearMonthDay` | `DayMonthYear` |

### Registro e inicio de sesión

`POST /auth/register` y `POST /auth/login` aceptan `timeZone` opcional, la zona
IANA del dispositivo. No cambia ninguna respuesta.

### Endpoints nuevos

| Ruta | Acceso | Respuesta |
|---|---|---|
| `POST /api/v1/auth/email-change` | Sesión | 202; 401 genérico con contraseña incorrecta; 400 si el correo nuevo no es válido o es el mismo |
| `POST /api/v1/auth/email-change/confirm` | Pública | 204; 400 `email_change.invalid_token` si el enlace no sirve |

### Movimientos

- Ingresos: `notes` y `type` (`Salary`, `Fees`, `OwnBusiness`, `Investment`,
  `Gift`, `Other`) en crear, editar y consultar.
- Gastos: `notes` en crear, editar y consultar.

### Tipos

```csharp
// Domain
public enum TimeZoneMode { Automatic, Manual }
public enum DateFormatPreference { DayMonthYear, MonthDayYear, YearMonthDay }
public enum IncomeType { Salary, Fees, OwnBusiness, Investment, Gift, Other }
public enum OneTimeTokenPurpose { EmailVerification, PasswordReset, EmailChange }

// Application
public sealed class UserCalendar { Task<DateOnly> TodayAsync(CancellationToken); DateOnly TodayFor(UserSettings?); }
public static class TimeZones { string? Resolve(string?); TimeZoneInfo? Find(string?); void EnsureAvailable(); }
public static class EmailMask { string Mask(string email); }
public sealed record AccountNoticeMessage(Guid UserId, string Email, string Language, string MaskedNewEmail);

// IAccountNotifier (nuevos)
Task SendEmailChangeConfirmationAsync(AccountTokenMessage message, CancellationToken);
Task SendEmailChangeNoticeAsync(AccountNoticeMessage message, CancellationToken);
```

## Data Models

Migración `AccountSettingsAndNotes`:

| Tabla | Columna | Tipo | Existentes |
|---|---|---|---|
| `user_settings` | `TimeZone` | `varchar(64)` | `America/Bogota` |
| `user_settings` | `TimeZoneMode` | `varchar(16)` | `Automatic` |
| `user_settings` | `DateFormat` | `varchar(16)` | `DayMonthYear` |
| `income_transactions` | `Type` | `varchar(16)` | `Other` |
| `income_transactions` | `Notes` | `varchar(500)`, nulo | nulo |
| `expenses` | `Notes` | `varchar(500)`, nulo | nulo |
| `one_time_tokens` | `NewEmail` | `varchar(320)`, nulo | nulo |

El índice único de correo del perfil (sin distinguir mayúsculas) sigue siendo la
última barrera contra dos cuentas con el mismo correo.

## Error Handling

| Situación | Respuesta |
|---|---|
| Zona fijada en `/settings` que no es IANA válida, o `Manual` sin zona | 400 `settings.invalid_time_zone` |
| Zona inválida informada en el login o el registro | Se ignora; el login o el registro siguen normalmente |
| Formato de fecha, modo de zona o tipo de ingreso con un nombre desconocido | 400 al leer el JSON |
| Ese mismo campo con un número fuera del enum | 400 `settings.invalid_option` / `income.invalid_type` |
| `notes` con más de 500 caracteres | 400 `income.invalid_notes` / `expense.invalid_notes` |
| Cambio de correo con contraseña incorrecta | 401 `auth.invalid_credentials` y cuenta el intento |
| Correo nuevo mal formado o igual al actual | 400 `email_change.invalid_email` |
| Enlace de cambio usado, vencido, reemplazado o con el correo ya tomado | 400 `email_change.invalid_token` |
| La base de zonas del sistema no resuelve `America/Bogota` | La API no arranca |

## Testing Strategy

- **Dominio:** `UserSettings` con zona y formato; `UserProfile.ChangeEmail`;
  `OneTimeToken` de cambio con correo nuevo; `IncomeTransaction` con tipo y notas.
- **Calendario:** con un reloj fijo a las 04:30 UTC, `America/Bogota` está en el
  día anterior y `Europe/Madrid` en el día siguiente; un periodo que termina ese
  día anterior queda activo para uno y vencido para el otro.
- **API 🐳:**
  - Configuración: zona y formato se guardan; una zona inválida es 400; omitirlos
    conserva los valores; cambiar la zona no mueve fechas de periodos ni
    movimientos.
  - Zona del dispositivo: el login en modo automático la guarda; con la zona
    fijada no la cambia; una zona inválida no impide entrar; el registro guarda
    la zona inicial.
  - Cambio de correo con Mailpit: aviso al correo actual, enlace al nuevo,
    confirmación, login con el correo nuevo y sesiones anteriores revocadas.
  - Sin efecto: sin confirmar, enlace usado o vencido, solicitud reemplazada,
    correo tomado por otra cuenta (y respuesta idéntica a la de un correo libre).
  - Contraseña incorrecta: 401 genérico y bloqueo tras los intentos configurados.
  - Notas y tipo de ingreso en crear, editar y consultar; los ingresos previos
    quedan en `Other`.
  - Logs sin secretos: las notas y el correo nuevo no aparecen en ningún log.

## Correctness Properties

1. **Un solo "hoy" por usuario:** estados de periodo, reglas de escritura y
   fecha por defecto de un ingreso recibido usan la misma fecha, la de su zona.
2. **Cambiar la zona no reescribe la historia:** ninguna fecha guardada cambia.
3. **El correo no cambia sin el buzón nuevo:** solo un enlace vigente enviado al
   correo nuevo lo cambia, una sola vez.
4. **Sin enumeración de cuentas:** pedir un correo libre o uno tomado responde
   igual.
5. **Ningún sitio adivina la contraseña por aquí:** cada contraseña incorrecta
   cuenta como intento fallido.
6. **Las notas no salen del sistema:** se guardan y se devuelven al dueño, pero
   no aparecen en los logs.

## Trazabilidad requisito → componente

| Requisito | Componentes principales |
|---|---|
| R1 Zona horaria | `UserSettings.TimeZone` y `TimeZoneMode`, zona en el registro y el login, `TimeZones`, `UserCalendar`, comprobación al arrancar |
| R2 Formato de fecha | `DateFormatPreference`, `/settings` |
| R3 Cambio de correo | `ChangeEmail.cs`, `OneTimeToken.NewEmail`, plantillas, `EmailMask`, `EmailChangeController` |
| R4 Observaciones | `MovementNotes`, `Notes` en ingresos y gastos, redacción de los `record` |
| R5 Tipo de ingreso | `IncomeType`, migración con `Other` |
| R6 Pruebas | pruebas de dominio, calendario y API con Mailpit |
