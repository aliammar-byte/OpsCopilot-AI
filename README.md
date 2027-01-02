# OpsCopilot AI

OpsCopilot AI is a tenant scoped operations workspace for teams managing requests, inventory, documents, reports, and automation.

## Problem and solution

Operational records and approvals are often scattered across inboxes and spreadsheets. This .NET API and Angular workspace keeps records, decisions, audit history, and analysis together. AI actions require validation and a separate execution step.

## Features

- Workspace registration, member administration, rotating refresh tokens, roles, audit history, and tenant scoped records.
- Module level record write permissions, field validation, creator ownership for member requests, and immutable decided requests.
- Employee to department, product to supplier, and purchase to product links validated within each workspace and backed by a composite SQL foreign key.
- Purchase, leave, and expense approvals; inventory movements, alerts, forecasts, and expense anomalies.
- Conversational Copilot with Cloudflare Workers AI or local Ollama, usage limits, and validated task or purchase proposals.
- PDF, DOCX, and TXT ingestion with local Tika or native PDF/DOCX extraction, embeddings, Qdrant retrieval, and cited document answers.
- Validated workflows with Quartz schedules, event triggers, retries, idempotent runs, execution history, and recovery of runs left active after an interrupted process.
- SignalR notifications, database backed PDF and Excel reports, and responsive Angular pages.
- One hour isolated demo workspaces with fictional records and restricted writes.

## Tech stack

| Technology | Reason |
| --- | --- |
| .NET 10, ASP.NET Core, EF Core 10 | Mainstream typed API, authentication, migrations, and business persistence. |
| SQL Server 2022 | Relational transactions and reporting for operational data. |
| Angular 21, TypeScript, Material, Tailwind | Maintained enterprise UI stack and responsive controls. |
| Semantic Kernel, Cloudflare Workers AI, Ollama | Conversation structure and selectable hosted or local inference. |
| Qdrant, Apache Tika, PdfPig | Vector retrieval, local extraction, and text-based PDF extraction on managed hosting. |
| Redis | Short lived workspace read caching with explicit invalidation. |
| Quartz.NET, SignalR, ML.NET | Scheduling, live notifications, and data based analysis. |
| xUnit, Playwright, GitHub Actions | Repeatable API, browser, and build verification. |
| Cloudflare Pages, Render Free, Azure SQL Database free tier | Managed demonstration hosting with static delivery, container API, and SQL persistence; free allowances limit availability. |

## Architecture

```mermaid
flowchart LR
  Angular --> API[ASP.NET Core API]
  API --> SQL[(SQL Server)]
  API --> AI[Cloudflare or Ollama]
  API --> Tika[Apache Tika]
  API --> Qdrant[(Qdrant)]
  API --> Redis[(Redis cache)]
  API --> Quartz[Quartz scheduler]
  Quartz --> SQL
  API --> SignalR
  SignalR --> Angular
```

The API obtains workspace identity from a validated access token and scopes business queries to it. AI actions are validated, stored as proposals, and executed through allowlisted handlers. A purchase proposal creates a pending request for human approval. Operational modules use concrete EF entity types in the existing `Records` table. Department cost center, employee job title, leave reason, product unit, supplier phone, purchase needed date, expense category, and task priority are stored on their respective entity types, mapped through typed module detail DTOs, and exposed in the record forms. [The migration decision](docs/adr/0001-operational-record-hierarchy.md) explains the compatibility boundary.

## Prerequisites

.NET SDK 10.0.405, Node.js 24, npm 11, PowerShell, and Docker Desktop with its Linux engine. AI requires Cloudflare credentials or a running Ollama server with chat and embedding models.

## Getting started

From the repository root:

```powershell
Copy-Item .env.example .env
```

Set unique strong `MSSQL_SA_PASSWORD`, the matching password in `ConnectionStrings__Database`, and a random `Jwt__SigningKey` of at least 32 bytes. Select and configure an AI provider. Then run:

```powershell
Get-Content .env | Where-Object { $_ -match '^[^#].*=' } | ForEach-Object { $key,$value = $_ -split '=',2; [Environment]::SetEnvironmentVariable($key,$value,'Process') }
docker compose up -d sqlserver qdrant tika redis
dotnet tool install dotnet-ef --tool-path .tools --version 10.0.16
./.tools/dotnet-ef database update --project backend/src/OpsCopilot.Infrastructure --startup-project backend/src/OpsCopilot.Api
dotnet run --project backend/src/OpsCopilot.Api --urls http://localhost:5050
```

In another terminal:

```powershell
cd frontend
npm ci
npm start
```

Open `http://localhost:4200`. SQL Server must be ready before applying migrations. The demo button creates a private one hour workspace with fictional data.

After migrations, the API can run in its container instead of the `dotnet run` command:

```powershell
docker compose --profile app up -d api
```

The container publishes `http://localhost:5050` and connects to the Compose services. Local Ollama must be reachable at `Ai__Ollama__ContainerBaseUrl` from inside the container.
Compose persists Data Protection keys in the `api_keys` volume across API container recreation. Kestrel serves HTTP inside the container; public HTTPS and HTTP redirects are handled by the Render and Cloudflare edges.

## Configuration

| Variable | Purpose | Required |
| --- | --- | --- |
| `MSSQL_SA_PASSWORD` | Compose SQL Server password | Local Compose |
| `ASPNETCORE_ENVIRONMENT` | API environment; `Testing` raises the demo-start limit only for browser test runs | No; Production default in Compose |
| `MSSQL_PID` | SQL Server edition; `Developer` for local testing, `Express` for an eligible small production database | No; Developer default |
| `ConnectionStrings__Database` | SQL Server connection string | Yes |
| `AZURE_SQL_ADMIN_CONNECTION_STRING` | Ignored local Azure migration secret; never supplied to the API | Azure migrations only |
| `AZURE_SQL_APP_CONNECTION_STRING` | Ignored restricted Azure secret; its value becomes `ConnectionStrings__Database` on Render | Managed API only |
| `Jwt__SigningKey` | Access token signing key | Yes |
| `Web__Origin` | Browser CORS origin | No; localhost:4200 default |
| `Ai__Provider` | `cloudflare` or `ollama` | AI features |
| `Ai__MaxOutputTokens` | Maximum chat response tokens, default 700 | No |
| `Ai__Cloudflare__AccountId` | Cloudflare account | Cloudflare mode |
| `Ai__Cloudflare__ApiToken` | Cloudflare token | Cloudflare mode |
| `CLOUDFLARE_TUNNEL_TOKEN` | Separate managed Tunnel connector token | Public tunnel only |
| `Ai__Ollama__BaseUrl` | Local inference endpoint | Ollama mode |
| `Ai__Ollama__ContainerBaseUrl` | Inference endpoint reachable from the API container | Containerized Ollama mode |
| `Ai__Ollama__Model` | Installed chat model | Ollama mode |
| `Ai__Ollama__EmbeddingModel` | Installed embedding model | Ollama document search |
| `Documents__QdrantUrl` | Qdrant endpoint | Document search |
| `Documents__QdrantApiKey` | Qdrant API key for secured hosted instances | Hosted Qdrant |
| `Documents__TikaUrl` | Tika endpoint | PDF/DOCX ingestion |
| `Cache__Redis` | Redis connection for workspace cache | No; in-memory fallback |
| `DataProtection__KeyPath` | Container key-ring directory; Compose mounts a persistent local volume | No; defaults to the app user's profile |
| `Documents__Extractor` | `tika` locally or `native` for PDF/DOCX extraction without Tika | No; Tika default |
| `Scheduling__Mode` | `local` Quartz timers or `external` authenticated ticks | No; local default |
| `Scheduler__Key` | Secret for external scheduler requests, at least 32 bytes | External mode |
| `Proxy__Key` | Shared secret for trusted visitor IP headers from Pages | Managed Pages proxy |
| `API_ORIGIN` | Render HTTPS origin for Pages Functions and Cron Worker | Managed deployment |
| `API_PROXY_KEY` | Pages secret matching `Proxy__Key` | Managed Pages proxy |
| `SCHEDULER_KEY` | Worker secret matching `Scheduler__Key` | Cron Worker |

`.env.example` contains configuration shapes only. `.env` is ignored by Git. Compose binds SQL Server, Redis, Qdrant, and Tika to localhost. The API container permits plain HTTP only for loopback and its internal `qdrant` service; external Qdrant URLs require HTTPS and the service's API key when configured.
`docker-compose.cloudflare.yml` injects the scoped Cloudflare credentials only when selected. `docker-compose.public.yml` selects SQL Server Express and serves the Angular build through Nginx on loopback port 8088; `docker-compose.tunnel.yml` adds an optional managed Cloudflare connector.

## Usage

Registration and record forms show field-specific validation before submission and retain entered values after recoverable API errors. The shared error handler understands ASP.NET problem responses, authorization failures, quotas, network failures and service outages; it hides internal diagnostics and displays a reference ID for unexpected errors when available. Member deactivation and request rejection require confirmation. [Validation coverage](docs/validation-coverage.md) records the tested paths and remaining accessibility limits.

Select the OpsCopilot brand to return to sign-in before authentication or Overview afterward. Required marks stay with their labels across screen sizes. Authentication requests have a three-minute upper bound and show an accessible hosted-service wake-up message after three seconds; failed requests leave the entered values available for a manual retry. Form motion follows the operating system's reduced-motion preference.

Register a workspace, then add or edit records from the sidebar. Members can submit leave, purchase, expense, and task records; managers and admins can manage the other record modules. Employees may be linked to departments, products to suppliers, purchases to products, and leave to employees. Department, supplier, and product codes must be unique per workspace and kind. Leave dates, task due dates, expense dates, contact emails, and product reorder levels are validated. Approval rejects a leave request that overlaps approved leave for the same employee. Task status can be changed in the edit form; product quantity changes after creation use inventory movements. Decide pending purchase, leave, and expense records in Approvals. Copilot chat and document questions require a configured AI provider. Workflows support validated drafts, editing while disabled, scheduling, event triggers, and manual runs. Managers and admins can download PDF or Excel reports from database records.

Key routes: `POST /api/auth/register`, `POST /api/auth/login`, `POST /api/demo/start`, `GET|POST /api/records/{kind}`, `PATCH|DELETE /api/records/{kind}/{id}`, `/api/ai/chat`, `/api/ai/proposals`, `/api/documents`, `/api/workflows`, `/api/reports`, and `/api/analytics`. Authenticated routes use a bearer token. Operational modules use responsive selectable tables with module-specific details, server-side name sorting, search, filters, and pagination. New, View, and Edit open native modal dialogs with keyboard focus handling. Selection can cover the current page or a fetched snapshot of all matching records; changing pages or filters clears it. Selected deletions run through the individual authorized endpoint and retain per-record results. Edit opens the populated dialog; Delete asks for confirmation and refuses linked records, stock history and decided approval requests. Deleted import source IDs remain blocked from replay. Successful loads and operations show four-second notifications; import results remain on the page. The top-right core-service indicator checks `GET /api/readiness` once on page load and on manual retry; ready means the API can reach SQL Server. It does not certify optional AI or vector providers, and it does not send keep-alive traffic.

Administrators can delete all records in a module with `POST /api/records/{kind}/delete-all` and the exact phrase `DELETE {KIND}`. Linked records, decided requests, and products with inventory history follow the same safeguards as individual deletion. `POST /api/workspace/reset-data` with `DELETE WORKSPACE DATA` empties operational data across modules, documents, document search vectors, conversations, workflows, notifications, and pending actions. Both routes require a caller-generated `operationId` GUID for safe retries and keep audit history. Reset preserves the workspace, members, authentication, and AI usage limits. It affects only the authenticated tenant; there is no shared-database wipe endpoint. If vector cleanup fails after SQL commits, the reset returns HTTP 207 and can be retried with the same operation ID. Previous import source IDs may be reused after a full workspace reset; module-level deletion retains source-ID tombstones.

## Testing

```powershell
dotnet build backend/OpsCopilot.slnx --configuration Release --warnaserror
dotnet format whitespace backend/OpsCopilot.slnx --verify-no-changes
dotnet test backend/OpsCopilot.slnx --configuration Release --no-build
cd frontend
npm ci
npm run build
npx prettier --check "src/**/*.{ts,html,css}" "functions/**/*.ts" "e2e/**/*.ts"
```

With the API, Angular dev server, and local services running, run `npm run test:e2e` in `frontend`. For repeated local browser runs, set `$env:ASPNETCORE_ENVIRONMENT='Testing'` before `docker compose --profile app up -d --force-recreate api`; the production three-starts-per-hour demo limit remains the default. For all 13 browser journeys with local Ollama, run `$env:OPSCOPILOT_LIVE_AI='1'; npm run test:e2e` in `frontend`. API integration tests use isolated SQLite fixtures. To run real SQL Server migration, transaction retry and persistence tests, set `OPSCOPILOT_TEST_SQL_CONNECTION` to a **local** SQL Server connection string and run `dotnet test backend/tests/OpsCopilot.IntegrationTests/OpsCopilot.IntegrationTests.csproj --configuration Release --filter Category=SqlServer`. These tests create and remove uniquely named scratch databases; they reject non-local SQL hosts. Live Ollama and Cloudflare action, approval and cited RAG paths passed against local SQL Server and Qdrant. See [the dependency audit](docs/dependency-audit.md) for build-tool advisories.

## Deployment

`backend/Dockerfile` builds a nonroot API image and installs the OpenMP library required by ML.NET forecasting on Linux. `docker-compose.yml` retains local SQL Server Developer edition, Qdrant, Tika, Redis, and Quartz. The managed demonstration uses Cloudflare Pages, Render Free, Azure SQL Database free tier, Upstash Free, Qdrant Cloud Free, Workers AI Free, and a daily Cloudflare Cron Worker. Azure SQL Free is now migrated and tested with a restricted contained runtime user; `.env.azure.local` is ignored and stores separate administrator and runtime strings. `render.yaml`, Pages Functions, and the Cron Worker configuration are prepared but not deployed. Native PDF/DOCX extraction replaces Tika only in managed mode. Free tiers introduce cold starts, scheduled-work delays, and possible monthly exhaustion. The previous self-hosted Compose overrides remain available but are not the selected public strategy. CI checks formatting, builds, tests, migrations, browser journeys, and Cloudflare bundles; it does not deploy.

The [managed deployment guide](docs/deployment.md) gives provider setup, credentials, verified limits, and remaining live checks.

## Project structure

```text
backend/src/OpsCopilot.Domain/          Tenant entities
backend/src/OpsCopilot.Application/     Validation and action contracts
backend/src/OpsCopilot.Infrastructure/  EF Core context and migrations
backend/src/OpsCopilot.Api/             HTTP, AI, workflows, notifications
backend/tests/                          Unit and API integration tests
frontend/src/app/                       Angular feature pages
frontend/e2e/                           Playwright journeys
.github/workflows/ci.yml                Build and test workflow
docker-compose.yml                       Local dependencies
docs/deployment.md                       Hosting assessment
PROGRESS.md                              State and blockers
```

## Roadmap and known limitations

- The common TPH schema carries compatibility fields, and create/update requests retain the existing generic wire contract while routing module details through typed DTOs.
- Verify managed-provider connectivity, public cold-start behavior, and database restore after account setup. Daily external scheduling delays workflows and does not guarantee Quartz timing.
- Broaden accessibility validation beyond the current browser baseline.
- Review remaining development dependency advisories and configure secure external Qdrant access for deployment.

## License and author

Copyright 2026 Ali Ammar. No redistribution license has been granted.

### Bulk data import and company REST integration

Operational module pages offer CSV/JSON v1 templates, preview, imports in batches of 50, progress and result downloads. Source IDs provide durable replay protection; updates remain explicit normal edit operations. Mixed files support source-ID relationships. Administration explains dedicated company API connections. See [the format, limits, fields and client example](docs/imports.md).

Imports show created, skipped, failed and unconfirmed row counts. Each batch reuses one SQL connection, including when pooling is disabled. If the 60-second batch deadline interrupts execution, confirmed results remain visible; retry continues unconfirmed rows with the same source IDs. A new upload safely reconciles earlier writes as duplicates. Preview tables scroll within the panel on narrow screens and loading animation respects reduced motion.

Module import panels accept only their respective record types. **Workspace import** is a separate navigation page for mixed files. Large fictional CSV/JSON datasets (1,000 rows per type and 1,000 linked workspace rows) and a ZIP are available in the repository for local testing. See [sample instructions](tools/import-samples/v1/README.md).
