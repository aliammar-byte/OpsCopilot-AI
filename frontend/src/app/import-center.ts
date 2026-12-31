import { Component, OnDestroy, input, output, signal } from '@angular/core';
import { HttpClient, HttpHeaders } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { Api, errorMessage } from './api';

type Row = {
  number: number;
  kind: string;
  externalId: string;
  data: Record<string, unknown>;
  error?: string | null;
};
type Outcome = {
  number: number;
  kind: string;
  externalId: string;
  status: number;
  detail: unknown;
};

@Component({
  selector: 'app-import-center',
  styleUrl: './import-center.css',
  template: `
    <section class="panel import-panel" aria-labelledby="import-title">
      <header class="import-heading">
        <h2 id="import-title">
          {{ kind() === 'workspace' ? 'Import workspace data' : 'Import ' + kind() + ' data' }}
        </h2>
        <p class="muted">
          {{
            kind() === 'workspace'
              ? 'Add records across multiple modules in one file.'
              : 'Add ' + kind() + ' records from a file.'
          }}
        </p>
      </header>
      <div class="import-setup">
        <div class="import-step">
          <h3>Get a template</h3>
          <p class="muted">Use a version 1 template to prepare your records.</p>
          <div class="import-actions">
            <button type="button" class="secondary" (click)="template('csv')">
              Download CSV template
            </button>
            <button type="button" class="secondary" (click)="template('json')">
              Download JSON template
            </button>
          </div>
        </div>
        <div class="import-step">
          <label for="import-file">Choose file</label>
          <p id="import-file-help" class="muted">UTF-8 CSV or JSON. Up to 2 MiB and 1,000 rows.</p>
          <input
            id="import-file"
            type="file"
            accept=".csv,.json"
            aria-describedby="import-file-help"
            [disabled]="busy()"
            (change)="preview($event)"
          />
        </div>
      </div>
      <details class="import-guide">
        <summary>Field definitions and examples</summary>
        <p>
          Imports create records. Keep the same source IDs when retrying so identical rows can be
          skipped. Use the record editor for updates. Requests that require approval remain pending.
        </p>
        <p>
          Required: version (1), kind (module name), externalId (stable source key such as task-001)
          and title (1-200 characters). JSON places version at the envelope level and record fields
          inside data.
        </p>
        <p>
          All modules accept description (up to 4,000 characters) and an optional ownerId UUID
          belonging to this workspace. Members always own their own requests and tasks.
        </p>
        <p>
          Department: code (unique, up to 64 characters), costCenter (64). Employee: contactEmail,
          jobTitle (120), department relationship. Supplier: code, contactEmail, phone (7-32
          telephone characters). Product: code, amount (nonnegative price, two decimals), quantity
          (initial stock), reorderLevel (0-1,000,000), unit (32), supplier relationship.
        </p>
        <p>
          Purchase: amount, quantity, neededOn date, product relationship. Expense: amount,
          occurredOn date, category (80). Leave: startOn and endOn dates supplied together, span at
          most 366 inclusive days, reason (1,000), employee relationship. Task: dueOn date and
          priority (low, normal or high). Policy/document metadata: title and description; upload
          actual files in Knowledge base.
        </p>
        <p>
          Dates use YYYY-MM-DD, for example 2027-01-10. Numbers use a decimal point with no grouping
          or currency symbols. Empty optional CSV cells become null. Codes normalize to uppercase.
          Supply relatedExternalId to reference another imported source key, or relatedRecordId for
          an existing UUID; do not supply both. Import dependencies first when using an external API
          client.
        </p>
        <p>
          CSV supports quoted commas, doubled quote characters and quoted multiline fields. JSON
          uses an object with version: 1 and rows containing kind, externalId, optional
          relatedExternalId and data. Status and approval decisions are controlled by the server.
        </p>
      </details>
      @if (error()) {
        <p role="alert" class="error">{{ error() }}</p>
      }
      @if (busy()) {
        <p role="status">{{ message() }}</p>
        <progress
          [value]="completed()"
          [max]="rows().length || 1"
          aria-label="Import progress"
        ></progress>
      }
      @if (rows().length) {
        <p role="status">
          {{ rows().length }} rows loaded. {{ invalid() }} rows need correction. Preview checks
          fields and permissions; database relationships and duplicate codes are checked during
          execution.
        </p>
        <div class="overflow-x-auto">
          <table>
            <thead>
              <tr>
                <th>Row</th>
                <th>Module</th>
                <th>Source ID</th>
                <th>Title</th>
                <th>Validation</th>
              </tr>
            </thead>
            <tbody>
              @for (row of rows().slice(0, 20); track row.kind + ':' + row.externalId) {
                <tr>
                  <td>{{ row.number }}</td>
                  <td>{{ row.kind }}</td>
                  <td>{{ row.externalId }}</td>
                  <td>{{ row.data['title'] }}</td>
                  <td>{{ row.error || 'Ready for database checks' }}</td>
                </tr>
              }
            </tbody>
          </table>
        </div>
        <p>
          Showing the first 20 rows. Valid rows commit independently. Failed rows do not undo
          successful rows.
        </p>
        <div class="import-actions">
          <button
            type="button"
            class="primary"
            [disabled]="busy() || invalid() === rows().length"
            (click)="execute()"
          >
            Import valid rows
          </button>
          @if (busy()) {
            <button type="button" class="secondary" (click)="stop = true">
              Stop after current batch
            </button>
          }
          @if (outcomes().length) {
            <button type="button" class="secondary" (click)="report()">
              Download results JSON
            </button>
          }
        </div>
      }
      @if (outcomes().length) {
        <p role="status">
          {{ completed() }} rows processed. {{ failed() }} failed. Correct failed rows and upload
          again using the same source IDs.
        </p>
      }
      @if (invalid() || failed()) {
        <button type="button" class="secondary" [disabled]="busy()" (click)="downloadFailed()">
          Download failed rows JSON
        </button>
      }
      @if (failed()) {
        <div class="overflow-x-auto">
          <table>
            <thead>
              <tr>
                <th>Source row</th>
                <th>Module</th>
                <th>Source ID</th>
                <th>How to correct it</th>
              </tr>
            </thead>
            <tbody>
              @for (result of outcomes(); track result.kind + ':' + result.externalId) {
                @if (result.status >= 400) {
                  <tr>
                    <td>{{ result.number }}</td>
                    <td>{{ result.kind }}</td>
                    <td>{{ result.externalId }}</td>
                    <td>{{ resultMessage(result) }}</td>
                  </tr>
                }
              }
            </tbody>
          </table>
        </div>
      }
    </section>
  `,
})
export class ImportCenter implements OnDestroy {
  ngOnDestroy(): void {
    this.stop = true;
  }
  readonly kind = input('workspace');
  readonly finished = output<void>();
  readonly rows = signal<Row[]>([]);
  readonly outcomes = signal<Outcome[]>([]);
  readonly busy = signal(false);
  readonly completed = signal(0);
  readonly error = signal('');
  readonly message = signal('');
  stop = false;
  constructor(
    private readonly api: Api,
    private readonly http: HttpClient,
  ) {}
  order(kind: string): number {
    return ['department', 'supplier'].includes(kind)
      ? 0
      : ['employee', 'product'].includes(kind)
        ? 1
        : 2;
  }
  invalid(): number {
    return this.rows().filter((row) => row.error).length;
  }
  failed(): number {
    return this.outcomes().filter((row) => row.status >= 400).length;
  }
  private save(blob: Blob, name: string): void {
    const url = URL.createObjectURL(blob);
    const link = document.createElement('a');
    link.href = url;
    link.download = name;
    link.click();
    setTimeout(() => URL.revokeObjectURL(url), 1000);
  }
  template(format: string, kind = this.kind()): void {
    this.api.download(`/imports/template/${kind}/${format}`).subscribe({
      next: (blob) => this.save(blob, `opscopilot-${kind}-v1.${format}`),
      error: (error) => this.error.set(errorMessage(error)),
    });
  }
  async preview(event: Event): Promise<void> {
    const file = (event.target as HTMLInputElement).files?.[0];
    if (!file) return;
    this.rows.set([]);
    this.outcomes.set([]);
    this.completed.set(0);
    this.error.set('');
    const format = file.name.split('.').pop()?.toLowerCase();
    if (file.size > 2097152 || !['csv', 'json'].includes(format ?? '')) {
      this.error.set('Choose a CSV or JSON file no larger than 2 MiB.');
      return;
    }
    this.busy.set(true);
    this.message.set('Validating file...');
    try {
      const response = await firstValueFrom(
        this.http.post<{ rows: Row[] }>(
          `/api/imports/preview/${format}?kind=${this.kind()}`,
          file,
          {
            headers: new HttpHeaders({
              Authorization: `Bearer ${sessionStorage.getItem('ops-token') ?? ''}`,
              'Content-Type': 'application/octet-stream',
            }),
          },
        ),
      );
      this.rows.set(response.rows);
    } catch (error) {
      this.error.set(errorMessage(error));
    } finally {
      this.busy.set(false);
    }
  }
  async execute(): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    this.stop = false;
    this.outcomes.set([]);
    this.completed.set(0);
    const rows = this.rows()
      .filter((row) => !row.error)
      .sort((a, b) => this.order(a.kind) - this.order(b.kind));
    try {
      for (let offset = 0; offset < rows.length && !this.stop; offset += 50) {
        this.message.set(
          `Importing rows ${offset + 1} to ${Math.min(offset + 50, rows.length)}...`,
        );
        const response = await firstValueFrom(
          this.api.post<{ results: Outcome[] }>(`/imports/execute?kind=${this.kind()}`, {
            version: 1,
            rows: rows.slice(offset, offset + 50).map(({ error, ...row }) => row),
          }),
        );
        this.outcomes.update((current) => [...current, ...response.results]);
        this.completed.set(this.outcomes().length);
      }
    } catch (error) {
      this.error.set(
        `${errorMessage(error)} Re-upload using the same source IDs to reconcile any completed rows safely.`,
      );
    } finally {
      this.busy.set(false);
      this.finished.emit();
    }
  }
  resultMessage(result: Outcome): string {
    if (typeof result.detail === 'string') return result.detail;
    if (result.detail && typeof result.detail === 'object') {
      const detail = result.detail as Record<string, unknown>;
      if (typeof detail['error'] === 'string') return detail['error'];
      if (detail['errors'] && typeof detail['errors'] === 'object')
        return Object.entries(detail['errors'])
          .map(
            ([field, errors]) =>
              `${field}: ${Array.isArray(errors) ? errors.join(' ') : String(errors)}`,
          )
          .join(' ');
    }
    return `HTTP ${result.status}. Check your permissions and source data.`;
  }
  downloadFailed(): void {
    const failures = new Set(
      this.outcomes()
        .filter((row) => row.status >= 400)
        .map((row) => `${row.kind}:${row.externalId}`),
    );
    const rows = this.rows()
      .filter((row) => row.error || failures.has(`${row.kind}:${row.externalId}`))
      .map(({ error, ...row }) => row);
    this.save(
      new Blob([JSON.stringify({ version: 1, rows }, null, 2)], { type: 'application/json' }),
      'failed-import-rows-v1.json',
    );
  }
  report(): void {
    this.save(
      new Blob([JSON.stringify(this.outcomes(), null, 2)], { type: 'application/json' }),
      'import-results.json',
    );
  }
}
