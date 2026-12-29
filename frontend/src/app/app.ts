import { Component, signal } from '@angular/core';
import { HttpClient, HttpErrorResponse, HttpHeaders } from '@angular/common/http';
import { Subscription } from 'rxjs';
import { FormsModule } from '@angular/forms';
import { AiStudio } from './ai-studio';
import { DocumentCenter } from './document-center';
import { WorkflowCenter } from './workflow-center';
import { ReportsPage } from './reports-page';
import { NotificationsPage } from './notifications-page';
import { ApprovalsPage } from './approvals-page';
import { AdminPage } from './admin-page';
import { AnalyticsPage } from './analytics-page';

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
  readonly dark = signal(localStorage.getItem('ops-theme') === 'dark');
  readonly demoStarting = signal(false);
  readonly mobileMenu = signal(false);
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

  toggleTheme(): void {
    this.dark.update((value) => !value);
    localStorage.setItem('ops-theme', this.dark() ? 'dark' : 'light');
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
    this.loading.set(false);
    this.error.set(
      error instanceof Error
        ? error.message
        : 'Request failed. Check the API connection and try again.',
    );
  }
  authenticate(): void {
    if (this.loading()) return;
    this.error.set('');
    this.notice.set('');
    this.loading.set(true);
    if (this.mode === 'register') {
      this.http
        .post(`${this.base}/api/auth/register`, {
          workspaceName: this.workspaceName,
          name: this.fullName,
          email: this.email,
          password: this.password,
        })
        .subscribe({
          next: () => {
            this.mode = 'login';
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
        { withCredentials: true },
      )
      .subscribe({
        next: (response) => {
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
          this.error.set(
            e instanceof HttpErrorResponse && e.status === 429
              ? 'The demo start limit has been reached. Please try again later.'
              : 'Unable to start the sample workspace. The hosted service may still be waking up. Please try again.',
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
          `${this.base}/api/records/${kind}?search=${encodeURIComponent(this.search)}&status=${encodeURIComponent(this.statusFilter)}&page=${this.recordPage}`,
          { headers: this.headers() },
        )
        .subscribe({
          next: (data) => {
            this.records.set(data.items);
            this.recordTotal.set(data.total);
            this.loading.set(false);
          },
          error: (e) => this.fail(e),
        }),
    );
  }
  create(): void {
    if (!this.title.trim()) return;
    this.loading.set(true);
    this.error.set('');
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
        this.resetForm();
        this.recordPage = 1;
        this.select(this.selected());
        this.notice.set(wasEditing ? 'Record updated.' : 'Record created.');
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
  }
  cancelEdit(): void {
    this.resetForm();
  }
  private resetForm(): void {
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
