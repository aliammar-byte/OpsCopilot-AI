import { afterRenderEffect, Component, ElementRef, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { Api, errorMessage } from './api';

type Conversation = { id: string; title: string };
type Message = { id: string; role: string; content: string };
type Proposal = {
  id: string;
  action: string;
  title: string;
  description: string | null;
  amount: number | null;
  quantity: number | null;
  status: string;
  createdRecordId: string | null;
};

@Component({
  selector: 'app-ai-studio',
  imports: [FormsModule, MatButtonModule],
  templateUrl: './ai-studio.html',
})
export class AiStudio {
  readonly conversations = signal<Conversation[]>([]);
  readonly messages = signal<Message[]>([]);
  readonly proposals = signal<Proposal[]>([]);
  readonly current = signal<string | null>(null);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly notice = signal('');
  private readonly messageLog = viewChild<ElementRef<HTMLElement>>('messageLog');
  prompt = '';
  actionInstruction = '';
  constructor(private readonly api: Api) {
    this.refresh();
    afterRenderEffect(() => {
      this.messages();
      this.busy();
      const log = this.messageLog()?.nativeElement;
      if (log) log.scrollTop = log.scrollHeight;
    });
  }
  refresh(): void {
    this.api.get<Conversation[]>('/ai/conversations').subscribe({
      next: (x) => this.conversations.set(x),
      error: (e) => this.error.set(errorMessage(e)),
    });
    this.api.get<Proposal[]>('/ai/proposals').subscribe({
      next: (x) => this.proposals.set(x),
      error: (e) => this.error.set(errorMessage(e)),
    });
  }
  open(id: string): void {
    this.current.set(id);
    this.busy.set(true);
    this.api.get<Message[]>(`/ai/conversations/${id}`).subscribe({
      next: (x) => {
        this.messages.set(x);
        this.busy.set(false);
      },
      error: (e) => this.fail(e),
    });
  }
  newConversation(): void {
    this.current.set(null);
    this.messages.set([]);
  }
  ask(): void {
    if (!this.prompt.trim()) return;
    const message = this.prompt.trim();
    this.busy.set(true);
    this.error.set('');
    this.prompt = '';
    this.messages.update((x) => [
      ...x,
      { id: crypto.randomUUID(), role: 'user', content: message },
    ]);
    this.api
      .post<{ conversationId: string; answer: string }>('/ai/ask', {
        conversationId: this.current(),
        message,
      })
      .subscribe({
        next: (x) => {
          this.current.set(x.conversationId);
          this.messages.update((items) => [
            ...items,
            { id: crypto.randomUUID(), role: 'assistant', content: x.answer },
          ]);
          this.busy.set(false);
          this.refresh();
        },
        error: (e) => this.fail(e),
      });
  }
  plan(): void {
    if (!this.actionInstruction.trim()) return;
    this.busy.set(true);
    this.error.set('');
    this.api
      .post<Proposal>('/ai/proposals', {
        conversationId: null,
        message: this.actionInstruction.trim(),
      })
      .subscribe({
        next: () => {
          this.actionInstruction = '';
          this.busy.set(false);
          this.notice.set('Proposal prepared. Review it before execution.');
          this.refresh();
        },
        error: (e) => this.fail(e),
      });
  }
  execute(id: string): void {
    this.busy.set(true);
    this.error.set('');
    this.api.post<{ kind: string; status: string }>(`/ai/proposals/${id}/execute`, {}).subscribe({
      next: (x) => {
        this.busy.set(false);
        this.notice.set(`${x.kind} created with status ${x.status}.`);
        this.refresh();
      },
      error: (e) => this.fail(e),
    });
  }
  private fail(error: unknown): void {
    this.busy.set(false);
    this.error.set(errorMessage(error));
  }
}
