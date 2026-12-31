import { Component, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { Api, errorMessage } from './api';

type Count = { kind: string; status: string; count: number; totalAmount: number };
type Summary = { generatedAt: string; counts: Count[] };

@Component({
  selector: 'app-reports-page',
  imports: [MatButtonModule],
  templateUrl: './reports-page.html',
})
export class ReportsPage {
  readonly summary = signal<Summary | null>(null);
  readonly aiSummary = signal('');
  readonly busy = signal(false);
  readonly error = signal('');
  readonly notice = signal('');
  constructor(private readonly api: Api) {
    this.load();
  }
  load(): void {
    this.api.get<Summary>('/reports/summary').subscribe({
      next: (x) => this.summary.set(x),
      error: (e) => this.error.set(errorMessage(e)),
    });
  }
  maxCount(): number {
    return Math.max(1, ...(this.summary()?.counts.map((x) => x.count) ?? []));
  }
  export(format: 'pdf' | 'xlsx'): void {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    this.api.download(`/reports/export?format=${format}`).subscribe({
      next: (blob) => {
        const url = URL.createObjectURL(blob);
        const link = document.createElement('a');
        link.href = url;
        link.download = `operations.${format}`;
        link.click();
        setTimeout(() => URL.revokeObjectURL(url), 30000);
        this.busy.set(false);
        this.notice.set(`${format.toUpperCase()} report downloaded.`);
      },
      error: (e) => this.fail(e),
    });
  }
  generate(): void {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    this.api.post<{ summary: string }>('/reports/ai-summary', {}).subscribe({
      next: (x) => {
        this.aiSummary.set(x.summary);
        this.busy.set(false);
        this.notice.set('Summary generated.');
      },
      error: (e) => this.fail(e),
    });
  }
  private fail(error: unknown): void {
    this.busy.set(false);
    this.error.set(errorMessage(error));
  }
}
