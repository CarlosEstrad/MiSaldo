# Implementation Plan

> Frontend web de MiSaldo con Angular 22 e Ionic 9.

## Overview

Se construye en este orden:

1. El proyecto base (1).
2. El núcleo: sesión y HTTP (2), idiomas, formatos y tema (3), y el único
   cambio del backend (4).
3. El layout y los componentes compartidos (5).
4. Las pantallas: acceso (6), periodos (7), categorías, perfil y configuración
   (8), ingresos, gastos y pagos (9), dashboard (10).
5. Las pruebas de extremo a extremo y de accesibilidad (11), el CI (12) y el
   cierre (13).

Cada tarea es pequeña y verificable; márcala completa solo cuando compila, pasa
el lint y sus pruebas pasan. Las tareas marcadas con 🐳 necesitan **Docker
corriendo**; las marcadas con 🌐 necesitan además la API local en marcha
(PostgreSQL, Mailpit y `dotnet run`).

Comandos dentro de `web/`: `npm ci`, `npm run lint`, `npm test` (Vitest, una
sola pasada), `npm run build`, `npm run e2e`.

## Tasks

- [ ] 1. Proyecto base
  - `web/` con Angular 22.3, Ionic 9 (`@ionic/angular`), standalone, TypeScript
    estricto y `strictTemplates`; `.nvmrc` y `engines` con Node 24.
  - Comprobar si Ionic 9 funciona sin `zone.js`; si no, agregarlo y anotarlo en
    el diseño.
  - ESLint (`angular-eslint`) y Stylelint con la regla de propiedades lógicas.
  - Vitest como ejecutor de pruebas (`npm test` sin modo observador).
  - `environments` con `apiBaseUrl` (`/api/v1`) y `proxy.conf.json` hacia
    `http://127.0.0.1:5080`.
  - CSP en `index.html` (W20).
  - Pantalla de inicio vacía que llama a `GET /health` por el proxy.
  - `.gitignore` para `node_modules`, `dist`, reportes de Playwright.
  - _Requisitos: R1.1, R1.2, R1.5, R3.5, R4.4_

- [ ] 2. Sesión y cliente HTTP
  - Contratos TypeScript de la API (`core/api/contracts.ts`), con montos y
    fechas como `string`.
  - `ApiClient` con `withCredentials` y `X-Correlation-ID`; `ApiError` desde
    Problem Details, errores de red y 429 con `Retry-After`.
  - `SessionStore`: restaurar al arrancar, login con la zona del navegador,
    renovación 60 s antes de vencer, una sola renovación en curso, logout.
  - `authInterceptor` con reintento único tras renovar; `guestGuard`,
    `sessionGuard`, `verifiedGuard` con `returnUrl`.
  - Pruebas unitarias de todo lo anterior, incluida la ausencia de tokens en
    `localStorage` y `sessionStorage`.
  - _Requisitos: R1.3, R1.4, R2.5, R3.1–R3.4, R12.1_

- [ ] 3. Idiomas, formatos y tema
  - `@ngx-translate/core` con `es.json` y `en.json`; idioma del navegador antes
    de entrar y el de `/settings` después, sin recargar.
  - Mapa `code` → texto para todos los códigos de error de la API, con texto
    genérico por estado para los desconocidos.
  - `MoneyFormat` (cadena exacta a `Intl.NumberFormat`), `MoneyInput` (texto a
    cadena canónica, decimales por moneda), `AppDatePipe` (tres formatos).
  - `ThemeService` con `Light`, `Dark` y `System`.
  - Pruebas: separadores por idioma, montos de 16 cifras sin pérdida, fechas sin
    correr el día, cada `code` traducido en ambos idiomas, mismas claves en
    `es` y `en`.
  - _Requisitos: R1.4, R4.3, R9.1–R9.3, R12.1_

- [ ] 4. 🐳 Moneda bloqueada en la configuración (backend)
  - `SettingsDto.currencyLocked`: verdadero si el usuario tiene ingresos o
    gastos.
  - Pruebas de API: falso sin movimientos, verdadero con uno; el 409
    `settings.currency_locked` sigue igual.
  - README: el campo nuevo en `/settings`.
  - _Requisitos: R8.3_

- [ ] 5. Layout y componentes compartidos
  - `ion-split-pane` con menú lateral desde 992 px y `ion-tabs` por debajo.
  - Aviso fijo de periodo vencido (W17), `offline-banner` y `error-banner` con
    `correlationId` copiable.
  - `money-text`, `money-input`, `empty-state`, `help-tip`, `confirm-dialog`.
  - `donut-chart`, `bar-chart`, `progress-meter` en SVG con `aria-label` y
    `data-table` alternativa.
  - Pruebas unitarias de los componentes con lógica (escalado de gráficos a
    partir de los valores de la API, `money-input`).
  - _Requisitos: R4.1, R4.2, R4.4, R10.1–R10.3, R11.1, R11.2_

- [ ] 6. 🌐 Registro, verificación y acceso
  - `/register` con país (`Intl.DisplayNames`), idioma, consentimientos con
    enlaces a la política y los términos, y la explicación de menores de 18.
  - `/login`, `/forgot-password`, `/reset-password`, `/verify-email` con
    reenvío, `/pending-verification`, `/confirm-email-change`, cerrar sesión.
  - Textos para `registration.unavailable`, `auth.invalid_credentials` y 429.
  - Prueba manual contra la API local con Mailpit; las automáticas van en la
    tarea 11.
  - _Requisitos: R2.1–R2.6, R3.3_

- [ ] 7. 🌐 Periodos
  - Lista con estado; crear desde `GET /periods/proposal` ajustando tipo y
    fechas; cerrar con confirmación que muestra saldo final y arrastre
    devueltos por la API.
  - Errores `period.overlap`, `period.overdue_pending`, `period.previous_open`,
    `period.not_started`.
  - _Requisitos: R6.1–R6.3_

- [ ] 8. 🌐 Categorías, perfil y configuración
  - Categorías: crear, renombrar, archivar y desarchivar, ordenar con
    `ion-reorder` y con botones subir/bajar para teclado (un `PATCH` por cada
    categoría movida).
  - Perfil: editar nombre, país y género; fecha de nacimiento visible y no
    editable; cambio de correo con contraseña actual.
  - Configuración: idioma, tema, moneda (deshabilitada con `currencyLocked`),
    zona automática o manual (W24), formato de fecha, periodos.
  - _Requisitos: R8.1–R8.3, R4.3, R9.1_

- [ ] 9. 🌐 Ingresos, gastos y pagos
  - Listas por periodo (con selector de periodo).
  - Formularios de ingreso (tipo, notas, recibido) y de gasto (categoría, tipo,
    notas), con validación inmediata.
  - Marcar recibido; registrar pagos con `Idempotency-Key` por intento (W16);
    estado del gasto, total pagado y pendiente tal como llegan.
  - Confirmación al editar y eliminar; explicación de `expense.has_payments`,
    `domain.payment_exceeds_balance` y de los errores de periodo.
  - Pruebas unitarias de la vida de la clave de idempotencia.
  - _Requisitos: R7.1–R7.5, R12.1_

- [ ] 10. 🌐 Dashboard
  - Tarjetas de indicadores con `help-tip`, arrastre, alerta de dinero libre
    negativo y de consumo desde el 80 %.
  - Dona por categoría, barras anuales, progreso del consumo, cada uno con su
    tabla.
  - Filtros de periodo, mes, año y categoría; estados vacíos por bloque;
    "Crear periodo" con 404 `period.none_for_date`.
  - _Requisitos: R5.1–R5.8, R10.2, R10.3_

- [ ] 11. 🌐 Pruebas de extremo a extremo y accesibilidad
  - Playwright (Chromium y Firefox) con soporte de Mailpit y usuarios de prueba
    únicos por prueba; la API con `RateLimiting__AuthPermitLimit=1000`.
  - Flujos de la estrategia de pruebas: alta completa, recuperación, cambio de
    correo, correo sin verificar, recarga, dos navegadores (CP-16), periodo
    vencido, pago repetido, idioma y tema.
  - `@axe-core/playwright` (WCAG 2.1 A y AA) en las pantallas principales;
    recorrido con teclado; sin violaciones de CSP.
  - Script local que levanta todo y corre las pruebas.
  - _Requisitos: R10.1, R12.2–R12.4_

- [ ] 12. Integración continua del frontend
  - Trabajo `web-build-and-test`: `npm ci`, lint, build y Vitest.
  - Trabajo `web-dependencies`: `npm audit --audit-level=high`.
  - Trabajo `e2e`: PostgreSQL y Mailpit, migraciones, API en segundo plano,
    Playwright; sube el reporte como artefacto.
  - Acciones fijadas por SHA, permisos de solo lectura, como el CI actual.
  - Dependabot para `npm` en `/web` con el mismo horario y rama.
  - README: los trabajos nuevos y cómo agregarlos al ruleset de `main`.
  - _Requisitos: R12.5_

- [ ] 13. Cierre
  - Lint, build, pruebas unitarias, E2E y suite del backend en verde.
  - README: cómo levantar el frontend, el proxy, las pruebas y la hoja de ruta.
  - Ajustar `design.md` a lo implementado.
  - _Requisitos: R1–R12_

## Task Dependency Graph

```json
{
  "waves": [
    { "id": 0, "tasks": ["1"] },
    { "id": 1, "tasks": ["2", "3", "4"] },
    { "id": 2, "tasks": ["5"] },
    { "id": 3, "tasks": ["6"] },
    { "id": 4, "tasks": ["7", "8"] },
    { "id": 5, "tasks": ["9"] },
    { "id": 6, "tasks": ["10"] },
    { "id": 7, "tasks": ["11"] },
    { "id": 8, "tasks": ["12"] },
    { "id": 9, "tasks": ["13"] }
  ]
}
```

```mermaid
graph TD
    T1[1. Proyecto base]
    T2[2. Sesion y cliente HTTP]
    T3[3. Idiomas, formatos y tema]
    T4[4. Moneda bloqueada backend]
    T5[5. Layout y compartidos]
    T6[6. Acceso]
    T7[7. Periodos]
    T8[8. Categorias, perfil y configuracion]
    T9[9. Ingresos, gastos y pagos]
    T10[10. Dashboard]
    T11[11. E2E y accesibilidad]
    T12[12. CI del frontend]
    T13[13. Cierre]
    T1 --> T2
    T1 --> T3
    T1 --> T4
    T2 --> T5
    T3 --> T5
    T5 --> T6
    T6 --> T7
    T6 --> T8
    T4 --> T8
    T7 --> T9
    T8 --> T9
    T9 --> T10
    T10 --> T11
    T11 --> T12
    T12 --> T13
```

## Notes

- **Proxy en desarrollo:** sin `proxy.conf.json` la cookie de refresh no viaja
  entre `localhost:4200` y `127.0.0.1:5080` (W4). Al desplegar, la SPA y la API
  deben compartir sitio.
- **Correos en desarrollo:** el `.env` debe tener `Smtp__Host=127.0.0.1`,
  `Smtp__Port=1025` y `Frontend__BaseUrl=http://localhost:4200`, como
  `.env.example`; sin SMTP no llegan los enlaces.
- **Ruleset de `main`:** los trabajos nuevos del CI no son obligatorios hasta
  agregarlos al ruleset en GitHub; lo hace el usuario.
- **Fuera de alcance:** historial, ajustes y privacidad (specs 09 y 10), app
  móvil, despliegue.
