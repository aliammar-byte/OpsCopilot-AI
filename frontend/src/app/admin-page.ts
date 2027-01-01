import { Component, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { Api, errorMessage } from './api';
import { ApiFailure, fieldError, parseApiError } from './api-error';

type Workspace = { id: string; name: string };
type Member = { id: string; name: string; email: string; role: string; isActive: boolean };
type Audit = {
  id: string;
  action: string;
  actorId: string;
  recordId: string | null;
  createdAt: string;
};
type Usage = {
  id: string;
  provider: string;
  model: string;
  inputTokens: number;
  outputTokens: number;
  createdAt: string;
};

@Component({
  selector: 'app-admin-page',
  imports: [FormsModule, MatButtonModule],
  templateUrl: './admin-page.html',
})
export class AdminPage {
  readonly workspace = signal<Workspace | null>(null);
  readonly members = signal<Member[]>([]);
  readonly audits = signal<Audit[]>([]);
  readonly usage = signal<Usage[]>([]);
  readonly error = signal('');
  readonly notice = signal('');
  readonly saving = signal(false);
  readonly resetting = signal(false);
  resetPhrase = '';
  private resetOperationId?: string;
  readonly failure = signal<ApiFailure | null>(null);
  readonly touched = signal<Record<string, boolean>>({});
  readonly workspaceTouched = signal(false);
  readonly errorTarget = signal<'workspace' | 'member'>('member');
  submitted = false;
  workspaceSubmitted = false;
  passwordVisible = false;
  name = '';
  memberName = '';
  memberEmail = '';
  memberPassword = '';
  memberRole = 'member';
  constructor(private readonly api: Api) {
    this.load();
  }
  touch(field: string): void {
    this.touched.update((fields) => ({ ...fields, [field]: true }));
  }
  clear(field: string): void {
    const failure = this.failure();
    if (!failure) return;
    const fields = { ...failure.fields };
    delete fields[field.toLowerCase()];
    this.failure.set({ ...failure, fields });
  }
  memberFieldError(field: string): string {
    const remote = this.errorTarget() === 'member' ? fieldError(this.failure(), field) : '';
    if (remote) return remote;
    if (!this.submitted && !this.touched()[field]) return '';
    if (field === 'name')
      return this.memberName.trim().length >= 2 && this.memberName.trim().length <= 160
        ? ''
        : 'Name must contain 2 to 160 characters.';
    if (field === 'email')
      return /^[^\s@]+@[^\s@]+$/.test(this.memberEmail.trim()) && this.memberEmail.length <= 320
        ? ''
        : 'Enter a valid email address.';
    if (field === 'password')
      return this.memberPassword.length >= 12
        ? ''
        : 'Password must contain at least 12 characters.';
    return '';
  }
  workspaceFieldError(): string {
    const remote = this.errorTarget() === 'workspace' ? fieldError(this.failure(), 'name') : '';
    if (remote) return remote;
    if (!this.workspaceSubmitted && !this.workspaceTouched()) return '';
    return this.name.trim().length >= 2 && this.name.trim().length <= 160
      ? ''
      : 'Workspace name must contain 2 to 160 characters.';
  }
  private fail(error: unknown, target: 'workspace' | 'member' = 'member'): void {
    this.saving.set(false);
    const failure = parseApiError(error);
    this.failure.set(failure);
    this.errorTarget.set(target);
    const field = Object.keys(failure.fields).find((name) =>
      target === 'workspace' ? name === 'name' : !!document.getElementById(`member-${name}`),
    );
    this.error.set(field ? 'Please correct the highlighted fields.' : failure.message);
    if (field)
      queueMicrotask(() =>
        document
          .getElementById(target === 'workspace' ? 'workspace-name' : `member-${field}`)
          ?.focus(),
      );
  }
  load(): void {
    this.api.get<Workspace>('/workspace').subscribe({
      next: (x) => {
        this.workspace.set(x);
        this.name = x.name;
      },
      error: (e) => this.error.set(errorMessage(e)),
    });
    this.api.get<Member[]>('/members').subscribe({
      next: (x) => this.members.set(x),
      error: (e) => this.error.set(errorMessage(e)),
    });
    this.api.get<Audit[]>('/audit').subscribe({
      next: (x) => this.audits.set(x),
      error: (e) => this.error.set(errorMessage(e)),
    });
    this.api
      .get<Usage[]>('/ai/usage')
      .subscribe({ next: (x) => this.usage.set(x), error: (e) => this.error.set(errorMessage(e)) });
  }
  resetWorkspaceData(): void {
    const phrase = 'DELETE WORKSPACE DATA';
    if (this.resetting() || this.resetPhrase !== phrase) return;
    this.resetting.set(true);
    this.error.set('');
    this.resetOperationId ??= crypto.randomUUID();
    this.api
      .post<{ deleted: number; vectorIndexCleared: boolean; warning?: string }>(
        '/workspace/reset-data',
        { phrase, operationId: this.resetOperationId },
      )
      .subscribe({
        next: (result) => {
          this.resetting.set(false);
          this.resetPhrase = '';
          if (!result.warning) this.resetOperationId = undefined;
          this.notice.set(
            result.warning ??
              `${result.deleted} operational records deleted. Workspace, members, audit history, and AI usage limits were retained.`,
          );
          this.load();
        },
        error: (error) => {
          this.resetting.set(false);
          this.error.set(errorMessage(error));
        },
      });
  }
  saveWorkspace(): void {
    if (this.saving()) return;
    this.workspaceSubmitted = true;
    this.failure.set(null);
    if (this.workspaceFieldError()) {
      this.error.set('Please correct the highlighted fields.');
      queueMicrotask(() => document.getElementById('workspace-name')?.focus());
      return;
    }
    this.saving.set(true);
    this.error.set('');
    this.api.patch('/workspace', { name: this.name }).subscribe({
      next: () => {
        this.saving.set(false);
        this.workspaceSubmitted = false;
        this.workspaceTouched.set(false);
        this.notice.set('Workspace updated.');
        this.load();
      },
      error: (e) => this.fail(e, 'workspace'),
    });
  }
  addMember(): void {
    if (this.saving()) return;
    this.submitted = true;
    this.failure.set(null);
    this.errorTarget.set('member');
    const invalid = ['name', 'email', 'password'].find((field) => this.memberFieldError(field));
    if (invalid) {
      this.error.set('Please correct the highlighted fields.');
      queueMicrotask(() => document.getElementById(`member-${invalid}`)?.focus());
      return;
    }
    this.saving.set(true);
    this.error.set('');
    this.api
      .post('/members', {
        name: this.memberName,
        email: this.memberEmail,
        password: this.memberPassword,
        role: this.memberRole,
      })
      .subscribe({
        next: () => {
          this.saving.set(false);
          this.submitted = false;
          this.touched.set({});
          this.memberName = '';
          this.memberEmail = '';
          this.memberPassword = '';
          this.notice.set('Member created. Share the credentials securely.');
          this.load();
        },
        error: (e) => this.fail(e),
      });
  }
  updateMember(member: Member): void {
    if (this.saving()) return;
    if (
      !member.isActive &&
      !window.confirm(`Deactivate ${member.name}? They will no longer be able to sign in.`)
    ) {
      member.isActive = true;
      return;
    }
    this.saving.set(true);
    this.error.set('');
    this.api
      .patch(`/members/${member.id}`, { role: member.role, isActive: member.isActive })
      .subscribe({
        next: () => {
          this.saving.set(false);
          this.notice.set('Member updated.');
          this.load();
        },
        error: (e) => this.fail(e),
      });
  }
}
