# Import format v1

Module pages provide template downloads, file preview, bounded import batches, progress and JSON result downloads. Preview checks syntax, fields and module permissions. Execution additionally checks database references and duplicate codes, applies the normal business rules and commits valid rows independently.

- Download: `GET /api/imports/template/{kind}/{csv|json}`. Use `workspace` for a mixed template restricted to modules the current member can create.
- Preview: `POST /api/imports/preview/{csv|json}` with raw UTF-8 file bytes and the existing bearer authentication.
- Limits: 2 MiB, 1,000 rows, schema version 1.
- CSV requires `version,kind,externalId,title`. Downloaded templates include optional columns. Empty optional CSV cells are treated as null. Quoted commas, escaped quotes and multiline cells are supported.
- JSON uses `{ "version": 1, "rows": [{ "kind": "task", "externalId": "task-001", "data": { "title": "Example task" } }] }`.
- Dates use `YYYY-MM-DD`; GUID fields use UUID strings; numbers use a decimal point without currency symbols or grouping. Priority accepts `low`, `normal`, `high` or an empty value.
- External IDs contain 1-100 ASCII letters, digits, dots, underscores or hyphens and must be unique within each module in a file. Durable replay protection uses the existing record primary key and an atomic payload fingerprint audit.
- Import data uses the existing CreateRecord fields. Status, tenant, record ID and approval decisions cannot be supplied. Actual document binaries belong to the existing document upload pipeline.

## Implemented execution
POST /api/imports/execute accepts a v1 JSON envelope with at most 50 rows. Rows commit independently through the shared normal creation handler. Stable source IDs are scoped to the workspace and module. An identical replay skips creation; different data returns 409. Updates use normal module edit operations. Each import records the ordinary creation audit plus a payload fingerprint atomically. Workflow dispatch occurs after persistence and is replayable using existing workflow run keys. relatedExternalId resolves another imported row in the same workspace; dependencies are executed first. relatedRecordId accepts an existing workspace UUID. Do not specify both. Cancellation stops future batches; retry unchanged IDs to reconcile an interrupted batch. No permanent worker is required, preserving sleeping free hosting.

## Company integrations
The supported integration is the existing authenticated REST API with dedicated workspace members. It reuses password hashing, role authorization, JWT validation, refresh handling and immediate active-membership revocation checks. GET /api/integrations/capabilities describes available modules. Members create personal requests/tasks; trusted manager connections can import master data. Keep connection passwords and refresh tokens in the caller's secret store. Deactivate the member to revoke access. Webhooks add delivery and SSRF obligations; MCP adds OAuth discovery/client authorization obligations and is not implemented. No third-party connector compatibility is claimed. See OWASP REST Security and MCP security guidance for these tradeoffs.

## Field definitions

| Field | Meaning and constraints |
| --- | --- |
| version | Required CSV value 1; JSON envelope version 1 |
| kind | Required: department, employee, leave, product, supplier, purchase, expense, task, policy, document |
| externalId | Required stable source identifier, unique per module in the file; scoped to workspace/module |
| relatedExternalId | Source identifier of a department for employee, supplier for product, product for purchase, or employee for leave |
| title | Required display name, 1-200 characters |
| description | Optional description, at most 4,000 characters |
| amount | Nonnegative decimal for product, purchase or expense; database precision 18,2 |
| quantity | Nonnegative integer for product or purchase; product value is initial stock, subsequent changes use inventory movements |
| ownerId | Optional existing workspace member UUID; member/demo ownership is enforced by the server |
| relatedRecordId | Existing UUID in the related module and current workspace; mutually exclusive with relatedExternalId |
| code | Department, supplier or product code; 1-64 characters; normalized uppercase and unique in its module |
| contactEmail | Employee/supplier email, valid email format, at most 320 characters |
| startOn, endOn | Leave dates; supply both together, end not before start, span at most 366 inclusive days |
| dueOn | Task due date |
| occurredOn | Expense date |
| reorderLevel | Product threshold, integer 0-1,000,000 |
| costCenter | Department cost center, at most 64 characters |
| jobTitle | Employee job title, at most 120 characters |
| reason | Leave reason, at most 1,000 characters |
| unit | Product unit, at most 32 characters |
| phone | Supplier telephone, optional + and 7-32 digits/spaces/parentheses/hyphens |
| neededOn | Purchase needed date |
| category | Expense category, at most 80 characters |
| priority | Task: low, normal, high or blank |

CSV blank optional values become null; JSON optional values can be absent or null. Text is stored as text and rendered with Angular escaping. Reports use JSON rather than executable spreadsheet cells, so formula-like text is not evaluated. Document rows create metadata only; upload actual files through Knowledge base for extraction and retrieval. Workspace imports cover operational records, not accounts, credentials, binary documents or workflow definitions.

## Integration choice and security

REST suits deterministic system-to-system data synchronization and reuses the existing tenant and role checks without a paid broker. Inbound callbacks and outbound webhooks are not needed for this first integration; omitting arbitrary outbound URLs avoids an SSRF surface. MCP is suited to interactive tools and would require a separate OAuth authorization design. No MCP or third-party connector is advertised.

Primary references: [OWASP REST security](https://cheatsheetseries.owasp.org/cheatsheets/REST_Security_Cheat_Sheet.html), [file upload security](https://cheatsheetseries.owasp.org/cheatsheets/File_Upload_Cheat_Sheet.html), [MCP security](https://modelcontextprotocol.io/docs/2026-07-28/tutorials/security/security_best_practices).

### Company client example

Use a dedicated member created in Administration. Store its credentials in your company's secret manager, then load them into the caller's environment. This example does not print tokens:

```powershell
$login = Invoke-RestMethod "$env:OPSCOPILOT_API/api/auth/login" -Method Post -ContentType 'application/json' -Body (@{ email = $env:OPSCOPILOT_EMAIL; password = $env:OPSCOPILOT_PASSWORD } | ConvertTo-Json)
$headers = @{ Authorization = "Bearer $($login.accessToken)" }
Invoke-RestMethod "$env:OPSCOPILOT_API/api/integrations/capabilities" -Headers $headers
Invoke-RestMethod "$env:OPSCOPILOT_API/api/imports/execute" -Method Post -Headers $headers -ContentType 'application/json' -InFile '.\batch-v1.json'
```

Split files into batches of at most 50 rows, order dependencies first, and keep IDs unchanged on retry. The browser does this automatically. Rate limit: 30 execution requests/minute per client IP; honor HTTP 429. Authentication retains existing limits. Access is verified against active membership on every request. Use HTTPS in managed deployments; never send credentials in URLs.

No schema migration, paid broker, always-on worker or external connector subscription is required. Existing Docker and managed deployment settings continue to apply.

## Local performance measurement

On 2026-12-31, `node tools/import-benchmark.mjs` sent 200 synthetic tasks to the local Docker API backed by SQL Server, in four sequential requests of 50 rows. The final run took 1,480 ms for creation and 378 ms for identical replay (an earlier run measured 1,920/435 ms), and the database still contained exactly 200 tasks. The API was warm and workflow lookup remained enabled. Docker reported 143.3 MiB API memory after the run. These results do not measure Azure SQL, Render cold starts or Internet latency. Each row uses its own atomic save to preserve partial-failure semantics; batching bounds HTTP overhead and execution duration without a permanently running worker. Execution requests have a 60-second cancellation bound. The benchmark leaves its isolated synthetic workspace for inspection.

## Verification

The final local Release run passed 48 unit and 63 integration tests with no skips, including 12 real local SQL Server cases. Import coverage includes all ten record kinds, CSV/JSON templates and preview, invalid rows, mixed dependencies, duplicate-safe replay, changed-payload conflicts, foreign-tenant reference rejection, restricted-member ownership, revocation, file and batch limits, and once-only workflow notifications. The SQL import case injects a lost commit acknowledgement and exercises both concurrent replay and concurrent first creation. The standard browser run passed 20 tests, including desktop/mobile template download, CSV import, duplicate replay, failed-row download and corrected JSON reimport; the opt-in unrelated live model journey was skipped. Production build: 406.02 kB initial; TypeScript, Prettier, .NET whitespace verification and warning-as-error build passed. The local API container rebuilt and health returned 200; fresh logs showed no unresolved application exceptions. Public deployment and third-party integration clients were not exercised.

## Module and workspace import pages

Each operational module accepts only its own record type. Its preview and execution requests include `?kind={module}` and reject other kinds before writing any rows. The dedicated **Workspace import** page accepts mixed operational records and dependency references. Existing REST clients without a kind parameter retain workspace import compatibility.

Large CSV and JSON samples are available in the repository for local testing. All 22 files and an explanatory README are bundled in `tools/import-samples/v1/all-samples.zip`. Module samples contain 1,000 independent rows each. The separate workspace sample contains 1,000 linked rows spanning ten record kinds. Both formats share identical data, and identifiers, titles, codes and emails are unique across the eleven datasets. Generated examples are fictional; they contain no company credentials or production records.

The full linked workspace sample was imported against the local Docker API/SQL Server in 8,511 ms. Every row succeeded; replaying the first 50 rows left exactly 1,000 records. Purchase, expense and leave states remained pending. Tests parse and validate all 22 sample files, compare CSV/JSON contents, check identifier uniqueness and resolve every workspace relationship. Regenerate a new namespace with `python tools/generate-import-samples.py`; verify the full local import with `node tools/verify-workspace-sample.mjs`.

File validation shows a loading indicator. During import, the progress bar counts completed rows out of eligible rows and advances after each batch returns. Stop after current batch lets the active batch finish before stopping.

Each import batch reuses one database connection. If the server deadline expires, the response includes confirmed results and sets `interrupted` to true. Retry the same rows with unchanged source IDs to reconcile any unconfirmed writes safely.

The results summary separates created (201), skipped duplicates (200), failed (4xx), and rows awaiting confirmation. An unconfirmed row may already be committed if its acknowledgement was interrupted. Retrying in the same page session avoids resending confirmed successful rows. Re-uploading the original file reconciles all rows through the same workspace/module/source-ID keys; changed data under an existing key remains a conflict. Download results before leaving the page. Correct validation failures using the failed-row download, keeping source IDs unchanged. Preview checks fields and permissions, not database relationships or uniqueness.

The hosted failure on 2026-12-31 cancelled SQL connection opening during a save near the 60-second batch deadline. The deployed Azure connection disables pooling and allows a 120-second connection timeout; the shorter import deadline still applies. Per-row contexts previously repeatedly opened physical connections. The fix holds one connection for the batch, releases it afterward, and preserves independent row transactions and normal approvals. Unexpected batch failures now log the response trace ID and confirmed-row count. Existing 2-MiB, 1,000-file-row, 50-batch-row and 30-request/minute limits remain unchanged; free-tier cold starts and exhausted database capacity can still require a later retry.

A read-only Azure query found 41 records from the failed sample namespace (20 departments and 21 suppliers), created between 13:09:16 and 13:10:14 UTC. The exception was logged at 13:10:15 UTC. Historical middleware logs did not include the screenshot's reference ID, so this correlation uses timestamps and persisted sample records. No production import retry or other production write was performed during diagnosis.

Reproduce the representative benchmark with `node tools/import-benchmark.mjs` against the local API on port 5050. On 2027-01-01, the warm Docker API/local SQL Server with pooling disabled imported the linked 1,000-row workspace in **8,410 ms** and replayed all rows in **2,077 ms** (20 sequential requests per pass). Exactly 1,000 records remained and approval-required records remained pending. This is a local measurement, not a hosted latency guarantee.
