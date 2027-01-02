import { ImportCenter } from './import-center';
import { Component, signal } from '@angular/core';
import { HttpClient, HttpHeaders } from '@angular/common/http';
import { Subscription, firstValueFrom } from 'rxjs';
import { FormsModule } from '@angular/forms';
import { AiStudio } from './ai-studio';
import { DocumentCenter } from './document-center';
import { WorkflowCenter } from './workflow-center';
import { ReportsPage } from './reports-page';
import { NotificationsPage } from './notifications-page';
import { ApprovalsPage } from './approvals-page';
import { AdminPage } from './admin-page';
import { AnalyticsPage } from './analytics-page';
import { ApiFailure, fieldError, parseApiError } from './api-error';

type RecordItem = {
  id: string;
  title: string;
  description: string | null;
  status: string;
  amount: number | null;
  quantity: number | null;
  relatedRecordId: string | null;
  ownerId: string | null;
  code: string | null;
  contactEmail: string | null;
  startOn: string | null;
  endOn: string | null;
  dueOn: string | null;
  occurredOn: string | null;
  reorderLevel: number | null;
  costCenter?: string | null;
  jobTitle?: string | null;
  reason?: string | null;
  unit?: string | null;
  phone?: string | null;
  neededOn?: string | null;
  category?: string | null;
  priority?: string | null;
};
type Page = { items: RecordItem[]; total: number };
type Dashboard = {
  employees: number;
  pendingApprovals: number;
  openTasks: number;
  lowStock: number;
};

@Component({
  selector: 'app-root',
  imports: [
    FormsModule,
    ImportCenter,
    AiStudio,
    DocumentCenter,
    WorkflowCenter,
    ReportsPage,
    NotificationsPage,
    ApprovalsPage,
    AdminPage,
    AnalyticsPage,
  ],
  templateUrl: './app.html',
  styleUrl: './app.css',
})
export class App {
  readonly kinds = [
    'employee',
    'department',
    'leave',
    'product',
    'supplier',
    'purchase',
    'expense',
    'task',
    'policy',
  ];
  readonly pages = [
    { id: 'imports', label: 'Workspace import' },
    { id: 'copilot', label: 'AI Copilot' },
    { id: 'knowledge', label: 'Knowledge base' },
    { id: 'workflows', label: 'Workflows' },
    { id: 'approvals', label: 'Approvals' },
    { id: 'reports', label: 'Reports' },
    { id: 'analytics', label: 'Alerts & predictions' },
    { id: 'notifications', label: 'Notifications' },
    { id: 'admin', label: 'Administration' },
  ];
  readonly token = signal(sessionStorage.getItem('ops-token') ?? '');
  readonly name = signal(sessionStorage.getItem('ops-name') ?? '');
  readonly role = signal(sessionStorage.getItem('ops-role') ?? 'member');
  readonly isDemo = signal(sessionStorage.getItem('ops-role') === 'demo');
  readonly selected = signal('dashboard');
  readonly records = signal<RecordItem[]>([]);
  readonly relatedOptions = signal<RecordItem[]>([]);
  readonly dashboard = signal<Dashboard | null>(null);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly notice = signal('');
  readonly deletingModule = signal(false);
  readonly toast = signal<{ text: string; tone: 'success' | 'error' | 'partial' } | null>(null);
  readonly serviceStatus = signal<'checking' | 'ready' | 'unavailable'>('checking');
  private readinessRequest?: Subscription;
  checkServices(): void {
    if (this.serviceStatus() === 'checking' && this.readinessRequest) return;
    this.readinessRequest?.unsubscribe();
    this.serviceStatus.set('checking');
    this.readinessRequest = this.http.get('/api/readiness', { timeout: 90_000 }).subscribe({
      next: () => {
        this.serviceStatus.set('ready');
        this.readinessRequest = undefined;
      },
      error: () => {
        this.serviceStatus.set('unavailable');
        this.readinessRequest = undefined;
      },
    });
  }
  private toastTimer?: ReturnType<typeof setTimeout>;
  showToast(text: string, tone: 'success' | 'error' | 'partial' = 'success'): void {
    if (this.toastTimer) clearTimeout(this.toastTimer);
    this.toast.set({ text, tone });
    this.toastTimer = setTimeout(() => this.toast.set(null), 4000);
  }
  readonly dark = signal(localStorage.getItem('ops-theme') === 'dark');
  readonly demoStarting = signal(false);
  readonly authSlow = signal(false);
  readonly failure = signal<ApiFailure | null>(null);
  readonly authTouched = signal<Record<string, boolean>>({});
  readonly recordTouched = signal<Record<string, boolean>>({});
  readonly mobileMenu = signal(false);
  authSubmitted = false;
  recordSubmitted = false;
  passwordVisible = false;
  mode: 'login' | 'register' = 'login';
  email = '';
  password = '';
  fullName = '';
  workspaceName = '';
  title = '';
  description = '';
  amount: number | null = null;
  quantity: number | null = null;
  relatedRecordId = '';
  code = '';
  contactEmail = '';
  startOn = '';
  endOn = '';
  dueOn = '';
  occurredOn = '';
  reorderLevel: number | null = null;
  costCenter = '';
  jobTitle = '';
  reason = '';
  unit = '';
  phone = '';
  neededOn = '';
  category = '';
  priority = '';
  search = '';
  statusFilter = '';
  recordPage = 1;
  recordTotal = signal(0);
  editingId: string | null = null;
  editingOwnerId: string | null = null;
  editingStatus = 'open';
  private readonly base = '';
  private navigation = new Subscription();
  private authWaitTimer?: ReturnType<typeof setTimeout>;

  toggleTheme(): void {
    this.dark.update((value) => !value);
    localStorage.setItem('ops-theme', this.dark() ? 'dark' : 'light');
  }
  goHome(): void {
    if (this.token()) {
      this.select('dashboard');
      return;
    }
    this.mode = 'login';
    this.authSubmitted = false;
    this.authTouched.set({});
    this.failure.set(null);
    this.error.set('');
    this.notice.set('');
  }
  private beginAuthWait(): void {
    this.endAuthWait();
    this.authWaitTimer = setTimeout(() => this.authSlow.set(true), 3000);
  }
  private endAuthWait(): void {
    if (this.authWaitTimer) clearTimeout(this.authWaitTimer);
    this.authWaitTimer = undefined;
    this.authSlow.set(false);
  }
  pageTitle(): string {
    const selected = this.selected();
    return selected === 'dashboard'
      ? 'Overview'
      : (this.pages.find((page) => page.id === selected)?.label ??
          selected.charAt(0).toUpperCase() + selected.slice(1));
  }

  canCreateKind(): boolean {
    if (this.isDemo()) return this.selected() === 'task';
    if (this.role() === 'admin' || this.role() === 'manager') return true;
    return ['leave', 'purchase', 'expense', 'task'].includes(this.selected());
  }
  canEditRecord(record: RecordItem): boolean {
    if (!this.canCreateKind()) return false;
    if (['leave', 'purchase', 'expense'].includes(this.selected()) && record.status !== 'pending')
      return false;
    return (
      this.role() === 'admin' || this.role() === 'manager' || record.ownerId === this.memberId()
    );
  }
  private memberId(): string | null {
    try {
      const payload = this.token().split('.')[1];
      if (!payload) return null;
      const decoded: unknown = JSON.parse(atob(payload.replace(/-/g, '+').replace(/_/g, '/')));
      return decoded &&
        typeof decoded === 'object' &&
        'sub' in decoded &&
        typeof decoded.sub === 'string'
        ? decoded.sub
        : null;
    } catch {
      return null;
    }
  }
  relatedKind(): string | null {
    const kind = this.selected();
    return kind === 'employee'
      ? 'department'
      : kind === 'product'
        ? 'supplier'
        : kind === 'purchase'
          ? 'product'
          : kind === 'leave'
            ? 'employee'
            : null;
  }
  relatedTitle(id: string | null): string | null {
    return this.relatedOptions().find((record) => record.id === id)?.title ?? null;
  }

  constructor(private readonly http: HttpClient) {
    this.checkServices();
    window.addEventListener('ops-session-updated', () => {
      this.token.set(sessionStorage.getItem('ops-token') ?? '');
      this.name.set(sessionStorage.getItem('ops-name') ?? '');
      this.role.set(sessionStorage.getItem('ops-role') ?? 'member');
    });
    window.addEventListener('ops-session-expired', () => {
      this.token.set('');
      this.name.set('');
      this.role.set('member');
      this.isDemo.set(false);
      this.navigation.unsubscribe();
      this.loading.set(false);
      this.dashboard.set(null);
      this.records.set([]);
      this.error.set('Your session expired. Sign in again.');
    });
    if (this.token()) this.select('dashboard');
  }
  private headers(): HttpHeaders {
    return new HttpHeaders({ Authorization: `Bearer ${this.token()}` });
  }
  private fail(error: unknown): void {
    this.endAuthWait();
    this.loading.set(false);
    const failure = parseApiError(error);
    this.failure.set(failure);
    const prefix = this.token() ? 'record' : 'auth';
    const first = Object.keys(failure.fields).find((field) =>
      document.getElementById(`${prefix}-${field}`),
    );
    this.error.set(
      first
        ? 'Please correct the highlighted fields.'
        : !this.token() && failure.retryable
          ? `${failure.message} The free hosted service may be waking up. Please try again.`
          : failure.message,
    );
    this.showToast('Operation failed. Review the error on this page.', 'error');
    if (first) queueMicrotask(() => document.getElementById(`${prefix}-${first}`)?.focus());
  }
  touchAuth(field: string): void {
    this.authTouched.update((value) => ({ ...value, [field]: true }));
  }
  clearAuthField(field: string): void {
    const current = this.failure();
    if (!current) return;
    const fields = { ...current.fields };
    delete fields[field.toLowerCase()];
    this.failure.set({ ...current, fields });
  }
  authFieldMessage(field: string): string {
    const remote = fieldError(this.failure(), field);
    if (remote) return remote;
    if (!this.authSubmitted && !this.authTouched()[field]) return '';
    const value =
      field === 'workspaceName'
        ? this.workspaceName
        : field === 'name'
          ? this.fullName
          : field === 'email'
            ? this.email
            : this.password;
    if (field === 'workspaceName' || field === 'name')
      return value.trim().length >= 2 && value.trim().length <= 160
        ? ''
        : `${field === 'name' ? 'Name' : 'Workspace name'} must contain 2 to 160 characters.`;
    if (field === 'email')
      return value.trim().length <= 320 && /^[^\s@]+@[^\s@]+$/.test(value.trim())
        ? ''
        : 'Enter a valid email address of at most 320 characters.';
    if (!value) return 'Password is required.';
    return this.mode === 'register' && value.length < 12
      ? 'Password must contain at least 12 characters.'
      : '';
  }
  switchAuthMode(): void {
    this.mode = this.mode === 'login' ? 'register' : 'login';
    this.authSubmitted = false;
    this.authTouched.set({});
    this.failure.set(null);
    this.error.set('');
    this.notice.set('');
  }
  touchRecord(field: string): void {
    this.recordTouched.update((value) => ({ ...value, [field]: true }));
  }
  clearRecordField(field: string): void {
    this.clearAuthField(field);
  }
  recordFieldMessage(field: string): string {
    const remote = fieldError(this.failure(), field);
    if (remote) return remote;
    if (!this.recordSubmitted && !this.recordTouched()[field]) return '';
    if (field === 'title')
      return this.title.trim() && this.title.length <= 200
        ? ''
        : 'Title is required and must be at most 200 characters.';
    if (field === 'amount')
      return this.amount === null || this.amount >= 0 ? '' : 'Amount cannot be negative.';
    if (field === 'quantity')
      return this.quantity === null || this.quantity >= 0 ? '' : 'Quantity cannot be negative.';
    if (field === 'contactEmail')
      return !this.contactEmail || /^[^\s@]+@[^\s@]+$/.test(this.contactEmail)
        ? ''
        : 'Enter a valid contact email.';
    if (field === 'startOn') return this.startOn ? '' : 'Start date is required.';
    if (field === 'endOn')
      return this.endOn && this.endOn >= this.startOn
        ? ''
        : 'End date must be on or after the start date.';
    if (field === 'reorderLevel')
      return this.reorderLevel === null || this.reorderLevel >= 0
        ? ''
        : 'Reorder level cannot be negative.';
    return '';
  }
  authenticate(): void {
    if (this.loading()) return;
    this.error.set('');
    this.failure.set(null);
    this.notice.set('');
    this.authSubmitted = true;
    const fields =
      this.mode === 'register'
        ? ['workspaceName', 'name', 'email', 'password']
        : ['email', 'password'];
    const invalid = fields.find((field) => this.authFieldMessage(field));
    if (invalid) {
      this.error.set('Please correct the highlighted fields.');
      queueMicrotask(() => document.getElementById(`auth-${invalid}`)?.focus());
      return;
    }
    this.loading.set(true);
    this.beginAuthWait();
    if (this.mode === 'register') {
      this.http
        .post(
          `${this.base}/api/auth/register`,
          {
            workspaceName: this.workspaceName,
            name: this.fullName,
            email: this.email,
            password: this.password,
          },
          { timeout: 180_000 },
        )
        .subscribe({
          next: () => {
            this.endAuthWait();
            this.mode = 'login';
            this.authSubmitted = false;
            this.authTouched.set({});
            this.failure.set(null);
            this.notice.set('Workspace created. Sign in to continue.');
            this.loading.set(false);
          },
          error: (e) => this.fail(e),
        });
      return;
    }
    this.http
      .post<{ accessToken: string; name: string; role: string }>(
        `${this.base}/api/auth/login`,
        {
          email: this.email,
          password: this.password,
        },
        { withCredentials: true, timeout: 180_000 },
      )
      .subscribe({
        next: (response) => {
          this.endAuthWait();
          this.token.set(response.accessToken);
          this.name.set(response.name);
          this.role.set(response.role);
          this.isDemo.set(false);
          sessionStorage.setItem('ops-token', response.accessToken);
          sessionStorage.setItem('ops-name', response.name);
          sessionStorage.setItem('ops-role', response.role);
          this.loading.set(false);
          this.select('dashboard');
        },
        error: (e) => this.fail(e),
      });
  }
  startDemo(): void {
    if (this.loading()) return;
    this.error.set('');
    this.notice.set('');
    this.demoStarting.set(true);
    this.loading.set(true);
    this.http
      .post<{ accessToken: string; name: string; role: string }>(
        '/api/demo/start',
        {},
        { timeout: 180_000 },
      )
      .subscribe({
        next: (response) => {
          this.token.set(response.accessToken);
          this.name.set(response.name);
          this.role.set(response.role);
          this.isDemo.set(true);
          this.demoStarting.set(false);
          sessionStorage.setItem('ops-token', response.accessToken);
          sessionStorage.setItem('ops-name', response.name);
          sessionStorage.setItem('ops-role', response.role);
          this.loading.set(false);
          this.select('dashboard');
        },
        error: (e) => {
          this.demoStarting.set(false);
          this.fail(e);
          const failure = parseApiError(e);
          this.error.set(
            failure.status === 429
              ? 'The demo start limit has been reached. Please try again later.'
              : failure.retryable
                ? 'Unable to start the sample workspace. The hosted service may still be waking up. Please try again.'
                : failure.message,
          );
        },
      });
  }
  logout(): void {
    this.navigation.unsubscribe();
    this.loading.set(false);
    this.relatedOptions.set([]);
    this.http.post('/api/auth/logout', {}, { withCredentials: true }).subscribe();
    sessionStorage.removeItem('ops-token');
    sessionStorage.removeItem('ops-name');
    sessionStorage.removeItem('ops-role');
    this.token.set('');
    this.name.set('');
    this.isDemo.set(false);
    this.records.set([]);
    this.dashboard.set(null);
    this.notice.set('');
    this.error.set('');
  }
  select(kind: string): void {
    this.selectedIds.set(new Set());
    this.navigation.unsubscribe();
    this.navigation = new Subscription();
    if (this.selected() !== kind) {
      this.records.set([]);
      this.recordTotal.set(0);
      this.notice.set('');
      this.recordPage = 1;
      this.search = '';
      this.statusFilter = '';
      this.resetForm();
    }
    this.selected.set(kind);
    this.relatedRecordId = '';
    this.relatedOptions.set([]);
    this.mobileMenu.set(false);
    this.error.set('');
    if (this.pages.some((page) => page.id === kind)) {
      this.loading.set(false);
      return;
    }
    this.loading.set(true);
    if (kind === 'dashboard') {
      this.navigation.add(
        this.http
          .get<Dashboard>(`${this.base}/api/dashboard`, {
            headers: this.headers(),
            timeout: 180_000,
          })
          .subscribe({
            next: (data) => {
              this.dashboard.set(data);
              this.loading.set(false);
              this.showToast('Overview loaded.');
            },
            error: (e) => this.fail(e),
          }),
      );
      return;
    }
    const relatedKind = this.relatedKind();
    if (relatedKind) {
      this.navigation.add(
        this.http
          .get<Page>(`${this.base}/api/records/${relatedKind}?pageSize=100`, {
            headers: this.headers(),
          })
          .subscribe({
            next: (data) => this.relatedOptions.set(data.items),
            error: () => this.error.set(`Unable to load ${relatedKind} choices.`),
          }),
      );
    }
    this.navigation.add(
      this.http
        .get<Page>(
          `${this.base}/api/records/${kind}?search=${encodeURIComponent(this.search)}&status=${encodeURIComponent(this.statusFilter)}&page=${this.recordPage}&sort=${this.sortOrder}`,
          { headers: this.headers() },
        )
        .subscribe({
          next: (data) => {
            this.records.set(data.items);
            this.recordTotal.set(data.total);
            this.loading.set(false);
            this.showToast(`${this.pageTitle()} loaded${data.total ? '.' : ' with no records.'}`);
          },
          error: (e) => this.fail(e),
        }),
    );
  }
  create(): void {
    if (this.loading()) return;
    this.recordSubmitted = true;
    const fields = [
      'title',
      'amount',
      'quantity',
      'contactEmail',
      'reorderLevel',
      ...(this.selected() === 'leave' ? ['startOn', 'endOn'] : []),
    ];
    const invalid = fields.find((field) => this.recordFieldMessage(field));
    if (invalid) {
      this.error.set('Please correct the highlighted fields.');
      queueMicrotask(() => document.getElementById(`record-${invalid}`)?.focus());
      return;
    }
    this.loading.set(true);
    this.error.set('');
    this.failure.set(null);
    const body = {
      title: this.title,
      description: this.description || null,
      amount: this.amount,
      quantity: this.quantity,
      code: this.code || null,
      contactEmail: this.contactEmail || null,
      startOn: this.startOn || null,
      endOn: this.endOn || null,
      dueOn: this.dueOn || null,
      occurredOn: this.occurredOn || null,
      reorderLevel: this.reorderLevel,
      costCenter: this.selected() === 'department' ? this.costCenter : null,
      jobTitle: this.selected() === 'employee' ? this.jobTitle : null,
      reason: this.selected() === 'leave' ? this.reason : null,
      unit: this.selected() === 'product' ? this.unit : null,
      phone: this.selected() === 'supplier' ? this.phone : null,
      neededOn: this.neededOn || null,
      category: this.selected() === 'expense' ? this.category : null,
      priority: this.selected() === 'task' ? this.priority : null,
      ownerId: this.editingId ? this.editingOwnerId : null,
      relatedRecordId: this.relatedRecordId || null,
      ...(this.editingId ? { status: this.editingStatus } : {}),
    };
    const request = this.editingId
      ? this.http.patch(`${this.base}/api/records/${this.selected()}/${this.editingId}`, body, {
          headers: this.headers(),
        })
      : this.http.post(`${this.base}/api/records/${this.selected()}`, body, {
          headers: this.headers(),
        });
    request.subscribe({
      next: () => {
        const wasEditing = this.editingId !== null;
        this.closeDialog('record-editor');
        this.resetForm();
        this.recordPage = 1;
        this.select(this.selected());
        this.notice.set(wasEditing ? 'Record updated.' : 'Record created.');
        this.showToast(this.notice());
      },
      error: (e) => this.fail(e),
    });
  }
  edit(record: RecordItem): void {
    if (!this.canEditRecord(record)) return;
    this.editingId = record.id;
    this.editingOwnerId = record.ownerId;
    this.editingStatus = record.status;
    this.title = record.title;
    this.description = record.description ?? '';
    this.amount = record.amount;
    this.quantity = record.quantity;
    this.relatedRecordId = record.relatedRecordId ?? '';
    this.code = record.code ?? '';
    this.contactEmail = record.contactEmail ?? '';
    this.startOn = record.startOn ?? '';
    this.endOn = record.endOn ?? '';
    this.dueOn = record.dueOn ?? '';
    this.occurredOn = record.occurredOn ?? '';
    this.reorderLevel = record.reorderLevel;
    this.costCenter = record.costCenter ?? '';
    this.jobTitle = record.jobTitle ?? '';
    this.reason = record.reason ?? '';
    this.unit = record.unit ?? '';
    this.phone = record.phone ?? '';
    this.neededOn = record.neededOn ?? '';
    this.category = record.category ?? '';
    this.priority = record.priority ?? '';
    this.error.set('');
    this.openDialog('record-editor');
  }
  deleteRecord(record: RecordItem): void {
    if (!this.canEditRecord(record)) return;
    this.deleteTargets.set([record]);
    this.openDialog('delete-dialog');
  }

  readonly selectedIds = signal<Set<string>>(new Set());
  readonly selectionBusy = signal(false);
  readonly deleteTargets = signal<RecordItem[]>([]);
  readonly viewedRecord = signal<RecordItem | null>(null);
  readonly deletionResults = signal<{ id: string; title: string; message: string }[]>([]);
  private selectionRecords: RecordItem[] = [];
  private dialogInvoker?: HTMLElement;
  sortOrder = 'created';
  emptySelection(): Set<string> {
    return new Set();
  }
  toggleRecord(id: string): void {
    const ids = new Set(this.selectedIds());
    ids.has(id) ? ids.delete(id) : ids.add(id);
    this.selectedIds.set(ids);
  }
  pageSelected(): boolean {
    return this.records().length > 0 && this.records().every((x) => this.selectedIds().has(x.id));
  }
  pagePartSelected(): boolean {
    return !this.pageSelected() && this.records().some((x) => this.selectedIds().has(x.id));
  }
  togglePage(checked: boolean): void {
    this.selectedIds.set(new Set(checked ? this.records().map((x) => x.id) : []));
    this.selectionRecords = this.records();
  }
  async selectAllMatching(): Promise<void> {
    if (this.selectionBusy()) return;
    this.selectionBusy.set(true);
    const kind = this.selected(),
      search = this.search,
      status = this.statusFilter;
    const rows: RecordItem[] = [];
    try {
      for (let page = 1; ; page++) {
        const result = await firstValueFrom(
          this.http.get<Page>(
            `/api/records/${kind}?search=${encodeURIComponent(search)}&status=${encodeURIComponent(status)}&pageSize=100&page=${page}&sort=${this.sortOrder}`,
            { headers: this.headers() },
          ),
        );
        rows.push(...result.items);
        if (rows.length >= result.total || result.items.length === 0) break;
      }
      if (kind === this.selected() && search === this.search && status === this.statusFilter) {
        this.selectionRecords = rows;
        this.selectedIds.set(new Set(rows.map((x) => x.id)));
      }
    } catch (error) {
      this.fail(error);
    } finally {
      this.selectionBusy.set(false);
    }
  }
  confirmSelection(): void {
    const unique = new Map([...this.selectionRecords, ...this.records()].map((x) => [x.id, x]));
    this.deleteTargets.set([...unique.values()].filter((x) => this.selectedIds().has(x.id)));
    this.openDialog('delete-dialog');
  }
  async executeSelectionDelete(): Promise<void> {
    if (this.deletingModule()) return;
    this.deletingModule.set(true);
    const kind = this.selected();
    const results: { id: string; title: string; message: string }[] = [];
    for (const record of this.deleteTargets()) {
      try {
        await firstValueFrom(
          this.http.delete(`/api/records/${kind}/${record.id}`, { headers: this.headers() }),
        );
        results.push({ id: record.id, title: record.title, message: 'Deleted' });
      } catch (error) {
        results.push({ id: record.id, title: record.title, message: parseApiError(error).message });
      }
    }
    this.deletingModule.set(false);
    this.closeDialog('delete-dialog');
    this.deletionResults.set(results);
    this.recordPage = 1;
    this.select(kind);
    const count = results.filter((x) => x.message === 'Deleted').length;
    this.showToast(
      `${count} deleted; ${results.length - count} blocked or failed.`,
      count === results.length ? 'success' : 'partial',
    );
  }
  openDialog(id: string): void {
    this.dialogInvoker = document.activeElement as HTMLElement;
    setTimeout(() => {
      (document.getElementById(id) as HTMLDialogElement)?.showModal();
      if (id === 'record-editor') document.getElementById('record-title')?.focus();
    });
  }
  closeDialog(id: string): void {
    (document.getElementById(id) as HTMLDialogElement)?.close();
    this.dialogInvoker?.focus();
  }
  openCreate(): void {
    this.resetForm();
    this.error.set('');
    this.openDialog('record-editor');
  }
  viewRecord(record: RecordItem): void {
    this.viewedRecord.set(record);
    this.openDialog('view-dialog');
  }
  recordDetails(record: RecordItem): { label: string; value: string }[] {
    return Object.entries(record)
      .filter(([key, value]) => value !== null && value !== '' && !['id', 'ownerId'].includes(key))
      .map(([label, value]) => ({ label: label.replace(/([A-Z])/g, ' $1'), value: String(value) }));
  }
  sortRecords(): void {
    this.sortOrder = this.sortOrder === 'title' ? 'title_desc' : 'title';
    this.recordPage = 1;
    this.select(this.selected());
  }
  detailColumn(): string {
    return (
      (
        {
          employee: 'Job title',
          department: 'Cost center',
          product: 'Stock / unit',
          supplier: 'Contact',
          purchase: 'Amount',
          expense: 'Category / amount',
          leave: 'Dates',
          task: 'Priority / due',
          policy: 'Code',
        } as Record<string, string>
      )[this.selected()] ?? 'Details'
    );
  }
  detailValue(record: RecordItem): string {
    switch (this.selected()) {
      case 'employee':
        return record.jobTitle ?? 'Not set';
      case 'department':
        return record.costCenter ?? 'Not set';
      case 'product':
        return `${record.quantity ?? 0} ${record.unit ?? 'units'}`;
      case 'supplier':
        return record.contactEmail ?? record.phone ?? 'Not set';
      case 'purchase':
        return String(record.amount ?? 'Not set');
      case 'expense':
        return `${record.category ?? 'Not set'} / ${record.amount ?? 'Not set'}`;
      case 'leave':
        return `${record.startOn ?? 'Not set'} to ${record.endOn ?? 'Not set'}`;
      case 'task':
        return `${record.priority ?? 'Normal'} / ${record.dueOn ?? 'No due date'}`;
      default:
        return record.code ?? 'Not set';
    }
  }
  importFinished(status: 'success' | 'partial' | 'error'): void {
    this.select(this.selected());
    this.showToast(
      status === 'success'
        ? 'Import completed. Review the results below.'
        : status === 'partial'
          ? 'Import partially completed. Review and retry the remaining rows below.'
          : 'Import failed. Review the error below.',
      status,
    );
  }
  cancelEdit(): void {
    this.closeDialog('record-editor');
    this.resetForm();
  }
  private resetForm(): void {
    this.recordSubmitted = false;
    this.recordTouched.set({});
    this.failure.set(null);
    this.editingId = null;
    this.editingOwnerId = null;
    this.title = '';
    this.description = '';
    this.amount = null;
    this.quantity = null;
    this.relatedRecordId = '';
    this.code = '';
    this.contactEmail = '';
    this.startOn = '';
    this.endOn = '';
    this.dueOn = '';
    this.occurredOn = '';
    this.reorderLevel = null;
    this.costCenter = '';
    this.jobTitle = '';
    this.reason = '';
    this.unit = '';
    this.phone = '';
    this.neededOn = '';
    this.category = '';
    this.priority = '';
  }
  changeRecordPage(page: number): void {
    if (page < 1 || (page - 1) * 20 >= this.recordTotal()) return;
    this.recordPage = page;
    this.select(this.selected());
  }
  decide(id: string, decision: 'approved' | 'rejected'): void {
    this.loading.set(true);
    this.http
      .post(`${this.base}/api/approvals/${id}/${decision}`, {}, { headers: this.headers() })
      .subscribe({ next: () => this.select(this.selected()), error: (e) => this.fail(e) });
  }
}
