import { Component, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { Api, errorMessage } from './api';

type Workflow = {
  id: string;
  title: string;
  trigger: string;
  cron: string | null;
  timeZone: string;
  condition: string;
  threshold: number;
  action: string;
  enabled: boolean;
  maxRunsPerDay: number;
};
type Execution = {
  id: string;
  status: string;
  runKey: string;
  attempts: number;
  startedAt: string;
  error: string | null;
};

@Component({
  selector: 'app-workflow-center',
  imports: [FormsModule, MatButtonModule],
  templateUrl: './workflow-center.html',
})
export class WorkflowCenter {
  readonly workflows = signal<Workflow[]>([]);
  readonly executions = signal<Execution[]>([]);
  readonly active = signal<string | null>(null);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly notice = signal('');
  readonly touched = signal<Record<string, boolean>>({});
  submitted = false;
  instruction = '';
  title = '';
  trigger: 'event' | 'schedule' = 'schedule';
  cron = '0 0 9 ? * MON';
  timeZone = 'UTC';
  condition: 'low_stock' | 'overdue_approval' = 'low_stock';
  threshold = 10;
  action: 'prepare_purchase' | 'create_task' | 'notify' = 'prepare_purchase';
  maxRunsPerDay = 5;
  editingId: string | null = null;
  constructor(private readonly api: Api) {
    this.load();
  }
  touch(field: string): void {
    this.touched.update((fields) => ({ ...fields, [field]: true }));
  }
  fieldError(field: string): string {
    if (!this.submitted && !this.touched()[field]) return '';
    if (field === 'title')
      return this.title.trim().length >= 1 && this.title.length <= 160
        ? ''
        : 'Enter a workflow name of at most 160 characters.';
    if (field === 'cron')
      return this.trigger !== 'schedule' || this.cron.trim()
        ? ''
        : 'Enter a Quartz cron expression.';
    if (field === 'timeZone')
      return this.timeZone.trim() && this.timeZone.length <= 100
        ? ''
        : 'Enter a time zone of at most 100 characters.';
    if (field === 'threshold')
      return Number.isInteger(this.threshold) && this.threshold >= 1 && this.threshold <= 10000
        ? ''
        : 'Enter a whole number from 1 to 10,000.';
    if (field === 'maxRunsPerDay')
      return Number.isInteger(this.maxRunsPerDay) &&
        this.maxRunsPerDay >= 1 &&
        this.maxRunsPerDay <= 24
        ? ''
        : 'Enter a whole number from 1 to 24.';
    if (field === 'action')
      return this.action !== 'prepare_purchase' || this.condition === 'low_stock'
        ? ''
        : 'Purchase preparation requires the low stock condition.';
    return '';
  }
  load(): void {
    this.api.get<Workflow[]>('/workflows').subscribe({
      next: (x) => this.workflows.set(x),
      error: (e) => this.error.set(errorMessage(e)),
    });
  }
  generate(): void {
    if (this.busy()) return;
    if (!this.instruction.trim()) {
      this.error.set('Describe the workflow to generate.');
      return;
    }
    this.busy.set(true);
    this.error.set('');
    this.api
      .post<Workflow>('/workflows/generate', { instruction: this.instruction.trim() })
      .subscribe({
        next: () => {
          this.instruction = '';
          this.notice.set(
            'Draft created. Review its trigger, condition, and action before enabling.',
          );
          this.done();
        },
        error: (e) => this.fail(e),
      });
  }
  create(): void {
    if (this.busy()) return;
    this.submitted = true;
    const invalid = ['title', 'cron', 'timeZone', 'threshold', 'maxRunsPerDay', 'action'].find(
      (field) => this.fieldError(field),
    );
    if (invalid) {
      this.error.set('Please correct the highlighted fields.');
      queueMicrotask(() => document.getElementById(`workflow-${invalid}`)?.focus());
      return;
    }
    this.busy.set(true);
    this.error.set('');
    const body = {
      title: this.title,
      trigger: this.trigger,
      cron: this.trigger === 'schedule' ? this.cron : null,
      timeZone: this.timeZone,
      condition: this.condition,
      threshold: this.threshold,
      action: this.action,
      maxRunsPerDay: this.maxRunsPerDay,
    };
    const request = this.editingId
      ? this.api.patch<Workflow>(`/workflows/${this.editingId}`, body)
      : this.api.post<Workflow>('/workflows', body);
    request.subscribe({
      next: () => {
        this.title = '';
        this.submitted = false;
        this.touched.set({});
        this.notice.set(
          this.editingId ? 'Draft updated.' : 'Draft created. Review it before enabling.',
        );
        this.editingId = null;
        this.done();
      },
      error: (e) => this.fail(e),
    });
  }
  edit(item: Workflow): void {
    if (item.enabled) return;
    this.editingId = item.id;
    this.title = item.title;
    this.trigger = item.trigger as 'event' | 'schedule';
    this.cron = item.cron ?? '';
    this.timeZone = item.timeZone;
    this.condition = item.condition as 'low_stock' | 'overdue_approval';
    this.threshold = item.threshold;
    this.action = item.action as 'prepare_purchase' | 'create_task' | 'notify';
    this.maxRunsPerDay = item.maxRunsPerDay;
  }
  toggle(item: Workflow): void {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    this.api
      .post<Workflow>(`/workflows/${item.id}/enabled?enabled=${!item.enabled}`, {})
      .subscribe({ next: () => this.done(), error: (e) => this.fail(e) });
  }
  run(item: Workflow): void {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    this.api.post<Execution>(`/workflows/${item.id}/run`, {}).subscribe({
      next: (x) => {
        this.notice.set(`Run ${x.status}.`);
        this.done();
        this.history(item.id);
      },
      error: (e) => this.fail(e),
    });
  }
  history(id: string): void {
    this.active.set(id);
    this.api.get<Execution[]>(`/workflows/${id}/executions`).subscribe({
      next: (x) => this.executions.set(x),
      error: (e) => this.error.set(errorMessage(e)),
    });
  }
  private done(): void {
    this.busy.set(false);
    this.load();
  }
  private fail(error: unknown): void {
    this.busy.set(false);
    this.error.set(errorMessage(error));
  }
}
