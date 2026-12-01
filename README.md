<div align="center">

<img src="https://img.shields.io/badge/Digifact-TaxTech-ffa400?style=for-the-badge&labelColor=191246" alt="Digifact TaxTech" />

# 🔍 RegionalCertMonitor

**Servicio unificado de monitoreo de certificación electrónica para Centroamérica y el Caribe**

[![.NET 9](https://img.shields.io/badge/.NET-9.0-512BD4?style=flat-square&logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![PostgreSQL](https://img.shields.io/badge/PostgreSQL-16-4169E1?style=flat-square&logo=postgresql&logoColor=white)](https://www.postgresql.org/)
[![Docker](https://img.shields.io/badge/Docker-Compose-2496ED?style=flat-square&logo=docker&logoColor=white)](https://docs.docker.com/compose/)
[![Grafana](https://img.shields.io/badge/Grafana-Dashboard-F46800?style=flat-square&logo=grafana&logoColor=white)](https://grafana.com/)
[![License](https://img.shields.io/badge/License-Private-191246?style=flat-square)]()

---

*Monitorea la disponibilidad y tiempos de respuesta de los servicios de facturación electrónica*
*de Digifact en **Guatemala, El Salvador, República Dominicana, Costa Rica y Panamá**.*

</div>

---

## 🎯 ¿Qué es?

RegionalCertMonitor reemplaza **5 servicios de monitoreo independientes** (uno por país) con un único Worker Service en .NET 9. Cada servicio anterior era una copia con código duplicado, credenciales hardcodeadas y sin tests.

Cada 60 segundos ejecuta certificaciones de prueba reales contra los endpoints productivos de cada país y guarda el resultado (OK/FAIL + tiempo de respuesta). Todo corre en un solo `docker compose` (worker + PostgreSQL + Grafana + pgAdmin).

- 📡 Certificaciones de prueba **ASMX** (SOAP), **NUC** (REST) y **API V3** (REST, solo GT)
- 💾 Persistencia de resultados en PostgreSQL con contadores secuenciales atómicos por país/tipo
- 📊 Grafana incluido en el stack, con datasource y dashboards auto-provisionados
- 📧 Alertas por Email (SMTP/Amazon SES) y WhatsApp (Meta Cloud API) cuando hay **fallos**, y alerta aparte de **lentitud** (N tiempos altos en una ventana, configurable)
- 👥 Destinatarios de alertas en base de datos, parametrizables **por país** y por canal, sin redeploy
- 🧪 Disparador manual de alertas de prueba (`INSERT` en `alert_test_queue`)
- 🛡️ Sondas independientes: cada certificación abre su propia conexión, con timeout, sin reintentos ni circuit breaker (un fallo de un país nunca bloquea a otro); cooldown anti-spam configurable
- 📝 Logging estructurado con Serilog (consola; CloudWatch opcional en modo Production)

## 🏗️ Arquitectura

```mermaid
graph TB
    subgraph "Docker Compose (EC2)"
        WS[Worker Service .NET 9]
        PG[(PostgreSQL 16)]
        GF[Grafana :3001]
        PGA[pgAdmin :5050]
    end

    subgraph "Endpoints monitoreados"
        ASMX[ASMX SOAP<br/>GT, SV, CR]
        NUC[NUC REST<br/>GT, SV, CR, DO, PA<br/>+ rutas .pais GT2, SV2, DO2, PA2]
        API[API V3 REST<br/>GT]
    end

    subgraph "Notificaciones"
        SES[Email SMTP / SES]
        WA[WhatsApp Cloud API]
    end

    WS -->|Certifica| ASMX
    WS -->|Certifica| NUC
    WS -->|Certifica| API
    WS -->|Persiste resultados| PG
    WS -->|Alertas de fallo| SES
    WS -->|Alertas de fallo| WA
    WS -->|Lee destinatarios| PG
    GF -->|Queries| PG
    PGA -->|Admin| PG
```

## 🛠️ Tech Stack

| Componente | Tecnología |
|---|---|
| Runtime | .NET 9 Worker Service (Linux containers, Alpine) |
| Base de datos | PostgreSQL 16 (contenedor del mismo compose) |
| Dashboards | Grafana (contenedor del mismo compose, puerto `3001`) |
| Admin local | pgAdmin 4 (puerto `5050`) |
| Resiliencia | Timeout por sonda; Polly (retry + circuit breaker) solo en el envío de WhatsApp |
| Logging | Serilog (consola; sink CloudWatch en Production) |
| Notificaciones | Email vía SMTP (Amazon SES) + WhatsApp Graph API |
| Testing | xUnit + FsCheck (property-based) + Testcontainers |
| Driver DB | Npgsql con connection pooling |

## 🚀 Quick Start

### Prerrequisitos

- [.NET 9 SDK](https://dotnet.microsoft.com/download) (solo para desarrollo/tests)
- [Docker Desktop](https://www.docker.com/products/docker-desktop/)

### Levantar el stack completo

```bash
git clone https://github.com/alehernandezdf/RegionalCertMonitor.git
cd RegionalCertMonitor
docker compose up -d --build
```

Esto levanta:
- **monitoreo-worker** — el Worker Service (monitoreo activo cada 60s)
- **monitoreo-postgres** — PostgreSQL 16 en puerto `5432` (crea tablas con `init.sql` en el primer arranque)
- **monitoreo-grafana** — Grafana en puerto `3001` con datasource y dashboards ya provisionados
- **monitoreo-pgadmin** — pgAdmin en puerto `5050` con la conexión preconfigurada

Las credenciales SMTP y de WhatsApp viven en `src/Monitoreo.Worker/appsettings.Secrets.json` (montado al contenedor; el repo es privado).

> ⚠️ **Cuidado al correr localmente**: el worker apunta a los endpoints productivos y **puede enviar alertas reales al equipo**. Para pruebas locales usa un `docker-compose.override.yml` (no se versiona) que deshabilite países y/o notificaciones, y evita chocar contadores con el servidor.

### Acceder a Grafana

1. Abrir `http://localhost:3001` (en el server: puerto `3001` de la instancia)
2. El dashboard principal carga como home por defecto
3. Dashboards disponibles: **monitoreo** (regional) y **monitoreo-pais** (detalle por país)

### Acceder a pgAdmin

1. Abrir `http://localhost:5050`
2. La conexión a PostgreSQL ya está preconfigurada (`pgadmin-servers.json`)
3. Usar las queries en `src/Monitoreo.Worker/Queries/` para revisar resultados

## 📁 Estructura del Proyecto

```
RegionalCertMonitor/
├── src/
│   └── Monitoreo.Worker/              # Worker Service principal
│       ├── Workers/                   # CountryMonitoringWorker (uno por país) + TestAlertWorker
│       ├── Services/
│       │   ├── Certification/         # ASMX + NUC + API V3, firma PFX, QR, CUFE
│       │   ├── Notification/          # Email + WhatsApp + gate (flags/cooldown) + destinatarios en BD
│       │   ├── Persistence/           # Repositorio PostgreSQL + contadores secuenciales
│       │   ├── Configuration/         # Config por país (appsettings.{PAIS}.json / AWS)
│       │   ├── Observability/         # Métricas (consola / CloudWatch)
│       │   ├── Orchestration/         # Coordinador de ciclos y alertas
│       │   └── Retention/             # Limpieza automática de datos viejos
│       ├── Models/                    # Domain models
│       ├── Database/                  # init.sql (tablas, índices, seeds)
│       ├── Grafana/                   # Dashboard JSON (referencia)
│       ├── Queries/                   # SQL para revisión manual
│       └── appsettings*.json          # Config global + por país + Secrets
├── templates_xml_json/                # ⭐ Templates XML/JSON por país (fuente de verdad)
│   ├── GT/  ├── SV/  ├── CR/  ├── DO/  └── PA/
├── grafana/
│   ├── provisioning/                  # Datasource + carga automática de dashboards
│   ├── dashboards/                    # monitoreo.json + monitoreo-pais.json
│   └── flags/                         # Banderas usadas por los dashboards
├── tests/
│   ├── Monitoreo.Worker.UnitTests/    # xUnit + FsCheck
│   └── Monitoreo.Worker.IntegrationTests/  # Testcontainers
├── infra/Monitoreo.Infrastructure/    # CDK Stack (opcional, no desplegado)
├── docs/                              # requirements.md, design.md, tasks.md
├── .github/workflows/                 # CI
├── docker-compose.yml
├── Dockerfile
├── pgadmin-servers.json
└── ServicioMonitoreo.sln
```

### 📄 Templates (`templates_xml_json/`)

Los templates son la **fuente de verdad** de los datos fijos de cada documento (emisor, sucursal, establecimiento, etc.). El código solo inyecta las partes dinámicas: fecha de emisión, correlativo/secuencial (contador atómico en BD) y GUID donde aplica.

- Se montan al contenedor como `/app/Templates` (docker-compose) y además se hornean en la imagen como respaldo.
- Si un país cambia datos del documento (ej. CR cambió sucursal 000→001), **se edita el template y se recrea el contenedor** — sin tocar código.

## 🌎 Países Soportados

| País | Código | ASMX | NUC | API V3 |
|---|---|---|---|---|
| 🇬🇹 Guatemala | GT | ✅ | ✅ | ✅ |
| 🇸🇻 El Salvador | SV | ✅ | ✅ | — |
| 🇨🇷 Costa Rica | CR | ✅ | ✅ | — |
| 🇩🇴 República Dominicana | DO | — | ✅ | — |
| 🇵🇦 Panamá | PA | — | ✅ | — |

Cada país tiene su propio `appsettings.{PAIS}.json` con endpoints, credenciales de referencia, intervalo, umbral de alerta y flags de notificación.

### 🛰️ Sondas de ruta `.pais` (diagnóstico, sin alertas)

Además de las sondas principales (que van por dominios `.com`, la ruta estable), existen sondas gemelas que vigilan **las rutas por dominio de país** — históricamente inestables (resets de conexión intermitentes, HTTP 520). Sus alertas van identificadas con **"(SONDA .PAIS)"** en el correo y el WhatsApp para distinguirlas del servicio principal; se pueden silenciar por sonda con los flags `NotificationsEmailEnabled`/`NotificationsWhatsAppEnabled` de su appsettings. Se observan en el dashboard **Monitoreo Equipo** y sirven de evidencia para infraestructura. CR no tiene ruta `.pais` (solo existe `.com`).

| Sonda | Ruta vigilada | Tipos | Numeración propia (no colisiona con la sonda `.com`) |
|---|---|---|---|
| GT2 | `felgtaws.digifact.com.gt` | NUC | no aplica (GT no numera) |
| SV2 | `cert.digifact.com.sv/sv.com.apinucv2` | NUC | `NucSecuencialBase: 410000000000` |
| DO2 | `apinuc.digifact.com.do` | NUC | `NucConsecutivoBase: 99000000` |
| PA2 | `apinuc.digifact.com.pa` | NUC | `NucNumeroDFBase: 1150000000`, `NucCodigoSeguridadBase: 900000000` |

Las bases de numeración NUC son parametrizables por sonda en su appsettings (defaults = valores históricos).

## 🔔 Alertas y Notificaciones

Hay dos alertas distintas por sonda (país + ASMX/NUC/API):

| Alerta | Cuándo | Correo | WhatsApp |
|---|---|---|---|
| 🚨 **FALLO** | Cada certificación que falla (error, rechazo o cero por timeout) | Asunto `🚨 ALERTA {PAÍS}: ERROR EN CERTIFICACION {API}`, encabezado rojo, prioridad alta | Estado `FALLO` |
| ⚠️ **LENTITUD** | Cuando una sonda junta `SlowAlertCount` certificaciones **exitosas** con más de `AlertThresholdMs` dentro de `SlowAlertWindowMinutes` | Asunto `⚠️ LENTITUD {PAÍS}: {API} hasta {max} s`, encabezado naranja, prioridad normal, tabla con cada tiempo | Plantilla Meta propia `WhatsApp:SlowTemplateName` (`monitoreo_lentitud_v1`, tono de aviso: encabezado con `PAÍS .COM` o `PAÍS .PAIS`, cuerpo con servicio, tiempo máximo y resumen). Si no está configurada usa la de alerta con estado `LENTO` |

Plantilla `monitoreo_lentitud_v1` registrada en Meta (categoría Utility, idioma `es`): encabezado de texto con 1 variable (`{{1}}` = `GUATEMALA .COM` o `GUATEMALA .PAIS`, sin emoji porque Meta no los admite en variables de encabezado) y cuerpo con 3 variables en este orden: `{{1}}` servicio o API con endpoint, `{{2}}` tiempo más alto, `{{3}}` resumen de la ventana. La de FALLO (`monitoreo_alerta_v2`) sigue con sus 5 variables (país, servicio, estado, tiempo, mensaje).

La regla de lentitud es **regional** y vive en `appsettings.json` (`Monitoring:SlowAlert`); aplica igual a todas las sondas. Un país solo la cambia si pone su propio valor en `appsettings.{PAIS}.json` (`AlertThresholdMs`, `SlowAlertEnabled`, `SlowAlertCount`, `SlowAlertWindowMinutes`); si no lo pone, toma lo regional.

Reglas (regional actual: 3 certificaciones > 5000 ms en 4 min):

- La ventana debe cubrir al menos `SlowAlertCount` ciclos de monitoreo. Todos los países certifican cada 60 s (`MonitoringIntervalSeconds`), así que 4 min da lugar a 3 tiempos altos seguidos (min 1, 2 y 3 → avisa en el 3.º) con un minuto de margen.

- Se avisa **una sola vez** por ráfaga: al enviar, el contador de esa sonda vuelve a cero y hace falta juntar otras `SlowAlertCount` para el siguiente aviso.
- El primer tiempo alto abre la ventana. Si se vence sin completar el conteo, el contador se borra y el siguiente tiempo alto abre una ventana nueva (un pico aislado nunca alerta).
- Los fallos no cuentan para la lentitud: ya tienen su alerta propia.
- `SlowAlertCount: 1` avisa en **cada** tiempo alto, sin acumular (la ventana deja de importar). Se puede configurar distinto por país.
- `SlowAlertEnabled: false` la apaga para esa sonda sin tocar código. El contador vive en memoria: al reiniciar el worker empieza de cero.

```json
// appsettings.json (regional, manda para todos)
"Monitoring": {
  "SlowAlert": { "ThresholdMs": 5000, "Enabled": true, "Count": 3, "WindowMinutes": 4 }
}

// appsettings.CR.json (anulación opcional solo para CR, ej. avisar cada tiempo alto)
"SlowAlertCount": 1
```

### Destinatarios en base de datos (`notification_recipients`)

Se agregan/quitan destinatarios **sin redeploy**, parametrizables por país y canal:

```sql
-- Recibe alertas de TODOS los países:
INSERT INTO notification_recipients (country, channel, destination) VALUES ('*', 'email', 'nuevo@digifact.com');

-- Recibe alertas SOLO de Panamá:
INSERT INTO notification_recipients (country, channel, destination) VALUES ('PA', 'whatsapp', '50761234567');

-- Desactivar sin borrar:
UPDATE notification_recipients SET enabled = false WHERE destination = 'fulano@digifact.com';
```

Si la BD no responde, el worker cae de vuelta a las listas de `appsettings.{PAIS}.json`.

### Prueba manual de alertas (`alert_test_queue`)

```sql
INSERT INTO alert_test_queue (channel) VALUES ('email');  -- 'email' | 'whatsapp' | 'all'
```

El worker la consume en ≤15 segundos y envía una alerta de PRUEBA a los destinatarios globales (`country = '*'`).

### Controles adicionales

- **Flags por país/canal** (`NotificationsEmailEnabled` / `NotificationsWhatsAppEnabled` en appsettings)
- **Cooldown configurable** por país para evitar spam cuando un servicio está intermitente
- El monitoreo y la persistencia **siempre continúan**, independientemente del estado de las notificaciones

## 📊 Dashboards

Grafana se auto-provisiona al levantar el compose (datasource PostgreSQL + dashboards):

- **monitoreo.json** — vista regional (la usa gerencia): disponibilidad por país, tiempos de respuesta, últimos fallos
- **monitoreo-equipo.json** — para el equipo de monitoreo: misma vista regional + panel de rutas `.pais` (GT2/SV2/DO2/PA2) con su tabla de errores
- **monitoreo-pais.json** — panel histórico de GT2 ASMX (sonda apagada desde 2026-09-22: GT2 NUC ya vigila la ruta `.com.gt`); solo muestra datos viejos

## 🧪 Testing

```bash
# Tests unitarios
dotnet test tests/Monitoreo.Worker.UnitTests/

# Tests de integración (requiere Docker)
dotnet test tests/Monitoreo.Worker.IntegrationTests/
```

El proyecto usa **property-based testing** con FsCheck para validar propiedades de correctitud que cubren desde la lógica de certificación hasta el control de notificaciones.

## 📖 Documentación

| Documento | Descripción |
|---|---|
| [Requirements](docs/requirements.md) | Requerimientos funcionales y criterios de aceptación |
| [Design](docs/design.md) | Arquitectura, componentes, modelos de datos y propiedades de correctitud |
| [Tasks](docs/tasks.md) | Plan de implementación con tareas detalladas |

> 🔄 **Mantener actualizado**: si un cambio mueve carpetas, agrega tablas, países o features, este README debe actualizarse en el mismo PR.

## 🏢 Digifact TaxTech

<div align="center">

Desarrollado por el equipo de operaciones de **Digifact** para monitorear
la infraestructura de facturación electrónica en la región.

`Namespace: Digifact.RegionalCertMonitor`

</div>
