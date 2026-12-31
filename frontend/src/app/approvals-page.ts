import { Component, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { Api, errorMessage } from './api';

type Approval = {
  id: string;
  kind: string;
  title: string;
  description: string | null;
  amount: number | null;
  quantity: number | null;
  createdAt: string;
};

@Component({
  selector: 'app-approvals-page',
  imports: [MatButtonModule],
  templateUrl: './approvals-page.html',
})
export class ApprovalsPage {
  readonly items = signal<Approval[]>([]);
  readonly error = signal('');
  readonly busy = signal(false);
  readonly notice = signal('');
  constructor(private readonly api: Api) {
    this.load();
  }
  load(): void {
    this.api
      .get<Approval[]>('/approvals')
      .subscribe({ next: (x) => this.items.set(x), error: (e) => this.error.set(errorMessage(e)) });
  }
  decide(id: string, decision: 'approved' | 'rejected'): void {
    if (this.busy()) return;
    if (
      decision === 'rejected' &&
      !window.confirm('Reject this request? This decision cannot be undone.')
    )
      return;
    this.busy.set(true);
    this.error.set('');
    this.api.post(`/approvals/${id}/${decision}`, {}).subscribe({
      next: () => {
        this.busy.set(false);
        this.notice.set(decision === 'approved' ? 'Request approved.' : 'Request rejected.');
        this.load();
      },
      error: (e) => {
        this.busy.set(false);
        this.error.set(errorMessage(e));
      },
    });
  }
}
