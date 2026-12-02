# Diseño — Frontend web

## Overview

Una SPA en `web/` con Angular 22 e Ionic 9 que consume la API existente. El
cliente no calcula nada financiero: muestra los montos e indicadores tal como
llegan (cadenas decimales) y solo los formatea.

Piezas principales:

- **Núcleo (`core/`):** cliente HTTP, sesión en memoria con renovación
  silenciosa, traducción de errores por `code`, guardas de ruta, idioma, tema y
  formatos.
- **Pantallas (`features/`):** autenticación, dashboard, periodos, ingresos,
  gastos y pagos, categorías, perfil y configuración.
- **Compartido (`shared/`):** montos, fechas, estados vacíos, textos de ayuda,
  confirmaciones, gráficos SVG con su tabla alternativa.

En el backend solo cambia una cosa: `GET /settings` informa si la moneda está
bloqueada (W9).

### Estructura

```
web/
├── angular.json, package.json, tsconfig*.json, eslint.config.js
├── proxy.conf.json                  # /api -> http://127.0.0.1:5080 (desarrollo)
├── playwright.config.ts
├── e2e/                             # pruebas de extremo a extremo y de accesibilidad
│   ├── support/                     # Mailpit, usuarios de prueba
│   └── *.spec.ts
└── src/
    ├── index.html                   # CSP
    ├── environments/                # apiBaseUrl por entorno
    ├── assets/i18n/es.json, en.json
    └── app/
        ├── app.config.ts, app.routes.ts
        ├── core/
        │   ├── api/                 # ApiClient, ApiError, contratos (DTO) de la API
        │   ├── session/             # SessionStore, interceptor, guardas
        │   ├── i18n/                # idioma, mapa code -> texto
        │   ├── format/              # MoneyFormat, MoneyInput, AppDate, zona del navegador
        │   ├── preferences/         # configuración del usuario y tema
        │   └── errors/              # manejo global, conexión
        ├── shared/                  # componentes reutilizables
        ├── layout/                  # menú lateral y pestañas inferiores
        └── features/
            ├── auth/                # register, login, verify-email, forgot/reset, confirm-email-change, pending-verification
            ├── dashboard/
            ├── periods/
            ├── incomes/
            ├── expenses/
            ├── categories/
            ├── profile/
            └── settings/
```

## Architecture

| # | Decisión | Motivo |
|---|---|---|
| W1 | **Versiones:** Angular 22.3 (estable desde junio de 2026), Ionic 9.0 (`@ionic/angular`, soporta Angular 18 a 22), Node 24 LTS (fijado en `web/.nvmrc` y `engines`), TypeScript estricto y `strictTemplates`. Componentes standalone, señales y detección de cambios sin `zone.js` si Ionic 9 funciona así; si no, se agrega `zone.js` y se anota. | R1.1, R1.2. Son las versiones estables vigentes en npm al iniciar la etapa. |
| W2 | **Estado con señales y servicios**, sin NgRx. Cada pantalla pide lo suyo a la API; tras escribir, vuelve a pedir los datos afectados. | La API es la fuente de verdad (R1.3) y el volumen de datos es pequeño. Una tienda global duplicaría el estado del servidor. |
| W3 | **Formularios reactivos tipados.** | Los componentes de Ionic se integran con `ControlValueAccessor`. Signal Forms es nuevo y su integración con Ionic no está probada. |
| W4 | **URL de la API por entorno** (`environment.apiBaseUrl`, por defecto `/api/v1`). En desarrollo, el servidor de Angular reenvía `/api` a `http://127.0.0.1:5080` (`proxy.conf.json`). | R1.5. La cookie de refresh es `SameSite=Strict` y `Path=/api/v1/auth`: con el proxy, el navegador ve un solo sitio (`localhost:4200`) y envía la cookie. Sin proxy, `localhost` y `127.0.0.1` son sitios distintos y la cookie no viaja. En producción la SPA y la API deben compartir sitio (se define al desplegar). |
| W5 | **Sesión en memoria.** `SessionStore` guarda el access token en una señal privada. Nunca usa `localStorage` ni `sessionStorage`. Al cargar la app llama una vez a `/auth/refresh`; si responde 401, el usuario es visitante. | R3.1, R3.2. Recargar la página cuesta una renovación. |
| W6 | **Renovación programada y única.** Se renueva 60 s antes de `accessTokenExpiresAt` (30 min). Un 401 de una ruta protegida dispara una renovación; las peticiones que fallen a la vez esperan la misma promesa y se reintentan una vez. Si la renovación falla, se limpia la sesión y se va a `/login?returnUrl=…`. | R3.2–R3.4. `/auth/*` admite 10 peticiones por minuto por IP: renovar de más agota ese límite. |
| W7 | **Correo sin verificar.** El login devuelve `emailVerified`. Si es `false`, la guarda de las rutas financieras lleva a `/pending-verification`, que permite reenviar el correo. Tras verificar, una renovación trae un token con `email_verified=true`. | R2.6. La API responde 403 sin `code` en ese caso; el cliente decide por `emailVerified` y no muestra el 403. |
| W8 | **Errores por `code`.** `ApiError` lee `status`, `code`, `correlationId` y `errors` del Problem Details. El texto visible sale de `errors.<code>` en el archivo de idioma; un `code` desconocido usa un texto genérico por estado. Nunca se muestra `detail`. Una prueba exige traducción en `es` y `en` para cada `code` de la API. | R9.3, R11.1. El backend no traduce `detail`. |
| W9 | **Moneda bloqueada desde la API.** `SettingsDto` gana `currencyLocked` (verdadero si el usuario tiene ingresos o gastos). El selector de moneda queda deshabilitado con una explicación. | R8.3, R1.3. El cliente no debe deducir el bloqueo contando movimientos, y el 409 llegaría tarde. |
| W10 | **Idiomas en tiempo de ejecución** con `@ngx-translate/core` 18 y archivos JSON `es`/`en`. El idioma inicial es el del navegador (si es `es` o `en`; si no, `es`); al entrar manda el de `/settings`, y cambiarlo no recarga la página. | R9.1. El i18n integrado de Angular compila un sitio por idioma y obliga a recargar al cambiarlo; el idioma es una preferencia del servidor que cambia en caliente. |
| W11 | **Montos como texto.** `MoneyFormat` llama a `Intl.NumberFormat(locale, { style: 'currency', currency })` con la cadena decimal, sin convertirla a `number` (el formato exacto con cadenas está en todos los navegadores actuales). `MoneyInput` acepta lo que escribe el usuario según su idioma (`1.500.000` o `1,500,000.50`) y produce la cadena canónica (`1500000`, `1500000.50`) solo con operaciones de texto; rechaza más decimales que los de la moneda (COP 0, USD 2). | R1.4, R9.2. Los montos pueden superar `Number.MAX_SAFE_INTEGER`; un `number` los redondearía. |
| W12 | **Fechas.** La API usa ISO (`yyyy-MM-dd`). `AppDatePipe` muestra según `dateFormat` (`DayMonthYear` → 31/12/2026, `MonthDayYear` → 12/31/2026, `YearMonthDay` → 2026-12-31), sin pasar por `Date` para no correr el día con la zona. La zona del navegador sale de `Intl.DateTimeFormat().resolvedOptions().timeZone` y viaja en el registro y el login. | R2.5, R9.2. |
| W13 | **Tema.** `Light`, `Dark` o `System` desde `/settings`. `System` sigue `prefers-color-scheme`. Se aplica con la paleta oscura de Ionic (clase en `<html>`). Antes de entrar se usa `System`. | R4.3. |
| W14 | **Diseño.** `ion-split-pane` con menú lateral desde 992 px; por debajo, `ion-tabs` con Dashboard, Movimientos, Periodos y Más. Estilos con propiedades lógicas (`margin-inline-start`, `inset-inline-end`); ESLint de estilos prohíbe `left`/`right` físicos. | R4.1, R4.4. |
| W15 | **Gráficos propios en SVG**: dona por categoría, barras de ingresos contra gastos por mes, barra de progreso del consumo. Cada uno lleva `role="img"`, un `aria-label` con el resumen y una tabla con los mismos datos (visible con un botón). Los porcentajes y alturas salen de `share` y de los montos que da la API; solo se escalan para dibujar. | R5.2, R10.3. Tres gráficos simples no justifican una biblioteca de cientos de KB; el SVG propio es accesible, cabe en la CSP y se ajusta a RTL. |
| W16 | **Pagos idempotentes.** Al abrir el formulario de pago se crea `crypto.randomUUID()`. Esa clave se envía en `Idempotency-Key` en el envío y en sus reintentos; se descarta solo cuando la API confirma (201 o 200 con `Idempotent-Replayed`) o el usuario cierra el formulario. | R7.3, CP-12. |
| W17 | **Periodo vencido.** El layout pide `GET /periods` al entrar y tras cerrar un periodo. Si alguno está `Overdue`, muestra un aviso fijo con "Cerrar periodo". Los 422 `period.overdue_pending` y `period.closed` se explican con su texto y un enlace al periodo. | R6.3, R7.5, CP-21. El estado lo calcula la API. |
| W18 | **Sin periodo para hoy.** `GET /dashboard` con 404 `period.none_for_date` muestra "Crear periodo" con la propuesta de `GET /periods/proposal`. Nada se crea sin confirmar. | R5.8, CP-20. |
| W19 | **Conexión y errores inesperados.** Un error de red o 5xx muestra un aviso con "Reintentar"; el formulario conserva lo escrito porque el estado vive en el componente y no se navega. Un error inesperado muestra el `correlationId` con un botón para copiarlo. El interceptor envía un `X-Correlation-ID` propio para que el id exista aunque la respuesta no llegue. | R11.1, R11.2. |
| W20 | **CSP** en `index.html`: `default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; font-src 'self'; connect-src 'self'; object-src 'none'; base-uri 'self'; form-action 'self'`. `frame-ancestors` y las cabeceras de seguridad se ponen en el servidor al desplegar. | R3.5. Ionic escribe estilos en línea, por eso `style-src` necesita `'unsafe-inline'`; los scripts quedan limitados al propio origen. |
| W21 | **Pruebas unitarias con Vitest**, el ejecutor del CLI de Angular. **E2E con Playwright** (Chromium y Firefox) contra la API real, PostgreSQL y Mailpit; los correos se leen con la API HTTP de Mailpit. **Accesibilidad** con `@axe-core/playwright`, reglas WCAG 2.1 A y AA; una violación seria o crítica hace fallar la prueba. | R12. |
| W22 | **Límite de solicitudes en E2E.** El entorno E2E arranca la API con `RateLimiting__AuthPermitLimit=1000`. Una prueba aparte comprueba que el cliente muestra el 429 con su texto. | Las pruebas hacen muchos logins seguidos desde la misma IP. |
| W23 | **Países.** Lista fija de códigos ISO 3166-1 alfa-2 con el nombre de `Intl.DisplayNames` en el idioma activo. Colombia aparece primero. | R2.1, sin archivo de nombres por idioma. |
| W24 | **Zona manual.** El selector de zona lista `Intl.supportedValuesOf('timeZone')` con búsqueda. | R8.3. |

## Components and Interfaces

### Rutas

| Ruta | Acceso | Pantalla |
|---|---|---|
| `/login`, `/register`, `/forgot-password` | Visitante | Formularios de acceso |
| `/verify-email?token=` | Cualquiera | Consume el token; ofrece reenviar si venció |
| `/reset-password?token=` | Cualquiera | Nueva contraseña |
| `/confirm-email-change?token=` | Cualquiera | Confirma el correo nuevo y pide entrar de nuevo |
| `/pending-verification` | Sesión sin verificar | Explica y reenvía el correo |
| `/dashboard` (inicio) | Verificado | Indicadores, gráficos y filtros |
| `/periods`, `/periods/new`, `/periods/:id` | Verificado | Lista, creación y cierre |
| `/incomes`, `/incomes/new`, `/incomes/:id` | Verificado | Lista por periodo y formulario |
| `/expenses`, `/expenses/new`, `/expenses/:id` | Verificado | Lista, formulario y pagos |
| `/categories` | Verificado | Crear, renombrar, ordenar y archivar |
| `/profile` | Sesión | Datos y cambio de correo |
| `/settings` | Sesión | Preferencias |

Las rutas de correo (`/verify-email`, `/reset-password`, `/confirm-email-change`)
coinciden con los enlaces que arma el backend con `Frontend__BaseUrl`.

### Núcleo

```ts
// core/api
interface ApiError { status: number; code: string | null; correlationId: string | null;
                     fieldErrors: Record<string, string[]>; network: boolean; retryAfterSeconds: number | null; }
class ApiClient { get<T>(path, params?); post<T>(path, body?, headers?); put<T>; patch<T>; delete<T>; }

// core/session
class SessionStore {
  readonly status: Signal<'unknown' | 'anonymous' | 'unverified' | 'verified'>;
  restore(): Promise<void>;                  // una vez al arrancar
  login(email, password): Promise<void>;     // envía la zona del navegador
  refresh(): Promise<boolean>;               // una sola en curso a la vez
  logout(): Promise<void>;
  accessToken(): string | null;              // solo lo usa el interceptor
}
authInterceptor; guestGuard; sessionGuard; verifiedGuard;

// core/format
class MoneyFormat { format(amount: string, currency: 'COP' | 'USD'): string; }
class MoneyInput  { parse(text: string, currency, locale): { value: string } | { error: string }; }
class AppDatePipe { transform(isoDate: string): string; }   // según dateFormat
function browserTimeZone(): string | null;

// core/preferences
class PreferencesStore { settings: Signal<SettingsDto | null>; load(); save(changes); }
class ThemeService { apply(theme: 'Light' | 'Dark' | 'System'); }
```

Todas las peticiones van con `withCredentials: true` para que la cookie de
refresh viaje a `/auth/*`.

### Compartido

`money-text`, `money-input` (CVA), `empty-state`, `help-tip` (botón con
`aria-describedby`), `confirm-dialog` (resume lo que va a pasar),
`error-banner` (con `correlationId`), `offline-banner`, `donut-chart`,
`bar-chart`, `progress-meter`, `data-table` (alternativa de los gráficos).

### Dashboard

- Filtro de alcance: periodo (selector de periodos), mes, año; y categoría
  aparte. Se envía uno solo de los tres primeros.
- Tarjetas con ingreso recibido, gasto pagado, obligaciones, arrastre, caja,
  reservado y dinero libre. Cada una tiene su `help-tip`; el texto se busca por
  el nombre de la clave de la API (`dashboard.help.freeMoney`).
- Dinero libre negativo: alerta con icono y texto, además del color.
- `budgetAlert`: aviso desde el 80 %, con texto.
- Con `categoryId`, las tarjetas que llegan `null` se ocultan con una nota.
- Bloques sin datos (`hasData = false`): `empty-state` con el siguiente paso.

## Data Models

Los contratos TypeScript reflejan la API (`core/api/contracts.ts`); los montos
son `string` y las fechas `string` ISO. Ejemplo:

```ts
type Money = string;     // "1500000", "12.50"
type IsoDate = string;   // "2026-12-31"

interface SessionResponse { userId: string; accessToken: string; accessTokenExpiresAt: string;
                            sessionExpiresAt: string; emailVerified: boolean; }
interface SettingsDto { primaryCurrency: 'COP' | 'USD'; currencyLocked: boolean; language: 'es' | 'en';
  theme: 'Light' | 'Dark' | 'System'; defaultPeriodType: 'Weekly' | 'Biweekly' | 'Monthly';
  carryOverEnabled: boolean; weekStart: DayOfWeekName; biweeklySecondCycleStartDay: number;
  monthlyStartDay: number; timeZoneMode: 'Automatic' | 'Manual'; timeZone: string;
  dateFormat: 'DayMonthYear' | 'MonthDayYear' | 'YearMonthDay'; }
```

Cambio en el backend: `SettingsDto.currencyLocked` (sin migración; se calcula
con la misma consulta que hoy bloquea el cambio).

Nada se guarda en el navegador salvo lo que el propio navegador guarda (la
cookie `HttpOnly`).

## Error Handling

| Situación | Comportamiento |
|---|---|
| 400 con `errors` (`request.invalid`) | Mensaje junto a cada campo; si el campo no existe en el formulario, mensaje general |
| 400/409/422 con `code` conocido | Texto traducido del `code`, junto al campo o en el formulario |
| 401 en ruta protegida | Una renovación; si falla, al login con `returnUrl` |
| 401 `auth.invalid_credentials` | "Correo o contraseña incorrectos" (no revela si la cuenta existe o está bloqueada) |
| 403 en ruta financiera con sesión sin verificar | A `/pending-verification` (no se muestra el 403) |
| 403 `auth.origin_not_allowed` | Error de configuración: texto genérico con `correlationId` |
| 404 `period.none_for_date` | Ofrecer crear el periodo |
| 409 `registration.unavailable` | Texto neutro que sugiere entrar o recuperar la contraseña |
| 422 `registration.underage` | Explicación de la regla de mayoría de edad |
| 422 `period.overdue_pending` / `period.closed` | Explicación y enlace al periodo |
| 429 `rate_limit.exceeded` | "Demasiados intentos", con los segundos de `Retry-After` |
| Sin conexión o 5xx | Aviso con "Reintentar"; lo escrito se conserva |
| Error inesperado | Mensaje comprensible y `correlationId` copiable |

## Testing Strategy

- **Unitarias (Vitest):**
  - `SessionStore`: restaurar, renovación programada, una sola renovación con
    varios 401 a la vez, salida al login al fallar, nada en `localStorage` ni
    `sessionStorage`.
  - `authInterceptor`: cabecera, `withCredentials`, reintento único.
  - `ApiError`: lectura de Problem Details, de errores de red y de 429.
  - `MoneyInput` y `MoneyFormat`: separadores por idioma, decimales por moneda,
    montos de 16 cifras sin pérdida.
  - `AppDatePipe`: los tres formatos sin correr el día.
  - Traducciones: cada `code` de la API tiene texto en `es` y `en`, y ambos
    archivos tienen las mismas claves.
  - Guardas y `PreferencesStore`.
- **Backend 🐳:** `currencyLocked` es falso sin movimientos y verdadero con uno.
- **E2E (Playwright, Chromium y Firefox):**
  - Registro → correo en Mailpit → verificación → login → crear periodo →
    ingreso recibido → gasto con pago → dashboard con los valores de la API.
  - Recuperación de contraseña y cambio de correo con Mailpit.
  - Correo sin verificar: pantalla de espera y reenvío.
  - Recarga de la página: la sesión sigue sin pedir contraseña.
  - Dos contextos de navegador del mismo usuario ven los mismos datos tras
    escribir en uno (CP-16).
  - Periodo vencido: aviso y cierre.
  - Pago repetido con la misma clave: un solo pago.
  - Idioma y tema: cambiar a inglés y oscuro se refleja sin recargar.
  - Accesibilidad con axe en login, registro, dashboard, listas, formularios y
    configuración; navegación completa con teclado en el flujo principal.
  - Sin violaciones de CSP en la consola.

## Correctness Properties

1. **El cliente no hace cuentas financieras:** cada monto visible es un valor de
   la API formateado; ningún saldo se suma ni se resta en el navegador.
2. **Ningún token en almacenamiento legible:** el access token vive en memoria y
   el refresh solo en la cookie `HttpOnly`.
3. **Una renovación a la vez:** N peticiones con 401 simultáneas producen una
   sola llamada a `/auth/refresh`.
4. **Un intento de pago, un pago:** los reintentos del mismo intento usan la
   misma clave.
5. **Los montos no se redondean:** formatear y leer un monto conserva todas sus
   cifras.
6. **Los errores no muestran texto técnico:** solo textos traducidos por `code`
   y el `correlationId`.
7. **La información no depende del color:** cada estado tiene texto o icono.

## Trazabilidad requisito → componente

| Requisito | Componentes principales |
|---|---|
| R1 Proyecto | `web/`, W1–W4, `environments`, contratos |
| R2 Acceso | `features/auth`, `browserTimeZone`, `verifiedGuard`, `/pending-verification` |
| R3 Sesión | `SessionStore`, `authInterceptor`, CSP (W5, W6, W20) |
| R4 Navegación | `layout/`, `ThemeService`, propiedades lógicas (W13, W14) |
| R5 Dashboard | `features/dashboard`, gráficos SVG, `help-tip`, `empty-state` (W15, W18) |
| R6 Periodos | `features/periods`, aviso de vencido (W17) |
| R7 Movimientos | `features/incomes`, `features/expenses`, `money-input`, pagos idempotentes (W16) |
| R8 Categorías, perfil, configuración | `features/categories`, `profile`, `settings`, `currencyLocked` (W9, W24) |
| R9 Idiomas y formatos | ngx-translate, `MoneyFormat`, `AppDatePipe`, mapa de `code` (W8, W10–W12) |
| R10 Accesibilidad | componentes compartidos, tablas alternativas, axe (W15, W21) |
| R11 Errores | `ApiError`, `error-banner`, `offline-banner` (W19) |
| R12 Pruebas y CI | Vitest, Playwright, axe, trabajos del CI (W21, W22) |
