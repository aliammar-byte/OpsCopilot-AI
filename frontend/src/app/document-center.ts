import { Component, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { Api, errorMessage } from './api';

type DocumentItem = { id: string; fileName: string; mediaType: string; createdAt: string };
type Source = {
  number: number;
  id: string;
  documentId: string;
  ordinal: number;
  fileName: string;
  excerpt: string;
};

@Component({
  selector: 'app-document-center',
  imports: [FormsModule, MatButtonModule],
  templateUrl: './document-center.html',
})
export class DocumentCenter {
  readonly documents = signal<DocumentItem[]>([]);
  readonly sources = signal<Source[]>([]);
  readonly answer = signal('');
  readonly busy = signal(false);
  readonly error = signal('');
  readonly notice = signal('');
  readonly questionTouched = signal(false);
  readonly questionSubmitted = signal(false);
  question = '';
  file: File | null = null;
  questionError(): string {
    if (!this.questionTouched() && !this.questionSubmitted()) return '';
    return this.question.trim().length >= 1 && this.question.length <= 2000
      ? ''
      : 'Enter a question of at most 2,000 characters.';
  }
  constructor(private readonly api: Api) {
    this.load();
  }
  load(): void {
    this.api.get<DocumentItem[]>('/documents').subscribe({
      next: (x) => this.documents.set(x),
      error: (e) => this.error.set(errorMessage(e)),
    });
  }
  choose(event: Event): void {
    this.file = (event.target as HTMLInputElement).files?.item(0) ?? null;
    this.error.set('');
    if (!this.file) return;
    if (!/\.(txt|pdf|docx)$/i.test(this.file.name))
      this.error.set('Choose a TXT, PDF, or DOCX document.');
    else if (this.file.size > 2_000_000) this.error.set('The document must be 2 MB or smaller.');
  }
  upload(): void {
    if (this.busy()) return;
    if (!this.file) {
      this.error.set('Choose a document to upload.');
      return;
    }
    if (!/\.(txt|pdf|docx)$/i.test(this.file.name)) {
      this.error.set('Choose a TXT, PDF, or DOCX document.');
      return;
    }
    if (this.file.size > 2_000_000) {
      this.error.set('The document must be 2 MB or smaller.');
      return;
    }
    this.busy.set(true);
    this.error.set('');
    this.api.upload('/documents', this.file).subscribe({
      next: () => {
        this.busy.set(false);
        this.file = null;
        this.notice.set('Document indexed.');
        this.load();
      },
      error: (e) => this.fail(e),
    });
  }
  ask(): void {
    if (this.busy()) return;
    this.questionSubmitted.set(true);
    if (this.questionError()) {
      this.error.set('Please correct the highlighted fields.');
      return;
    }
    this.busy.set(true);
    this.error.set('');
    this.answer.set('');
    this.sources.set([]);
    this.api
      .post<{ answer: string; sources: Source[] }>('/documents/ask', {
        question: this.question.trim(),
      })
      .subscribe({
        next: (x) => {
          this.answer.set(x.answer);
          this.sources.set(x.sources);
          this.busy.set(false);
          this.questionSubmitted.set(false);
        },
        error: (e) => this.fail(e),
      });
  }
  download(item: DocumentItem): void {
    this.api.download(`/documents/${item.id}/download`).subscribe({
      next: (blob) => {
        const url = URL.createObjectURL(blob);
        const link = document.createElement('a');
        link.href = url;
        link.download = item.fileName;
        link.click();
        setTimeout(() => URL.revokeObjectURL(url), 30000);
        this.notice.set('Document downloaded.');
      },
      error: (e) => this.fail(e),
    });
  }
  private fail(error: unknown): void {
    this.busy.set(false);
    this.error.set(errorMessage(error));
  }
}
