import { Component, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { Api, errorMessage } from './api';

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
  name = '';
  memberName = '';
  memberEmail = '';
  memberPassword = '';
  memberRole = 'member';
  constructor(private readonly api: Api) {
    this.load();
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
  saveWorkspace(): void {
    this.api.patch('/workspace', { name: this.name }).subscribe({
      next: () => {
        this.notice.set('Workspace updated.');
        this.load();
      },
      error: (e) => this.error.set(errorMessage(e)),
    });
  }
  addMember(): void {
    this.api
      .post('/members', {
        name: this.memberName,
        email: this.memberEmail,
        password: this.memberPassword,
        role: this.memberRole,
      })
      .subscribe({
        next: () => {
          this.memberName = '';
          this.memberEmail = '';
          this.memberPassword = '';
          this.notice.set('Member created. Share the credentials securely.');
          this.load();
        },
        error: (e) => this.error.set(errorMessage(e)),
      });
  }
  updateMember(member: Member): void {
    this.api
      .patch(`/members/${member.id}`, { role: member.role, isActive: member.isActive })
      .subscribe({
        next: () => {
          this.notice.set('Member updated.');
          this.load();
        },
        error: (e) => this.error.set(errorMessage(e)),
      });
  }
}
