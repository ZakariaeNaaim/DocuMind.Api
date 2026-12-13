import { HttpErrorResponse } from '@angular/common/http';
import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { DocumentApiService, DocumentSummary, SourceCitation } from './document-api.service';

interface Notice {
  kind: 'success' | 'error';
  message: string;
}

interface ChatMessage {
  role: 'user' | 'assistant';
  text: string;
  sources?: SourceCitation[];
  failed?: boolean;
}

@Component({
  selector: 'dm-root',
  standalone: true,
  imports: [ReactiveFormsModule, DatePipe, DecimalPipe],
  templateUrl: './app.component.html',
})
export class AppComponent implements OnInit {
  private readonly formBuilder = inject(FormBuilder);
  private readonly api = inject(DocumentApiService);

  readonly documents = signal<DocumentSummary[]>([]);
  readonly isLoadingDocuments = signal(false);
  readonly isIngestingText = signal(false);
  readonly isUploadingFile = signal(false);
  readonly isAsking = signal(false);
  readonly isDragging = signal(false);
  readonly selectedFile = signal<File | null>(null);
  readonly deletingSource = signal<string | null>(null);
  readonly notice = signal<Notice | null>(null);
  readonly messages = signal<ChatMessage[]>([]);

  readonly documentForm = this.formBuilder.nonNullable.group({
    title: ['', [Validators.required, Validators.maxLength(300)]],
    content: ['', [Validators.required, Validators.maxLength(1_000_000)]],
  });
  readonly questionForm = this.formBuilder.nonNullable.group({
    question: ['', [Validators.required, Validators.maxLength(2_000)]],
  });

  ngOnInit(): void {
    void this.refreshDocuments();
  }

  async refreshDocuments(): Promise<void> {
    this.isLoadingDocuments.set(true);
    try {
      this.documents.set(await firstValueFrom(this.api.listDocuments()));
    } catch (error: unknown) {
      this.showNotice('error', this.getErrorMessage(error));
    } finally {
      this.isLoadingDocuments.set(false);
    }
  }

  async addPastedText(): Promise<void> {
    this.documentForm.markAllAsTouched();
    if (this.documentForm.invalid || this.isIngestingText()) {
      return;
    }

    this.isIngestingText.set(true);
    this.notice.set(null);
    const { title, content } = this.documentForm.getRawValue();
    try {
      const result = await firstValueFrom(this.api.addText(title.trim(), content));
      this.documentForm.reset();
      this.showNotice('success', `Added ${result.sourceTitle} as ${result.chunksSaved} searchable chunks.`);
      await this.refreshDocuments();
    } catch (error: unknown) {
      this.showNotice('error', this.getErrorMessage(error));
    } finally {
      this.isIngestingText.set(false);
    }
  }

  onFileSelected(event: Event): void {
    const input = event.currentTarget as HTMLInputElement;
    this.setSelectedFile(input.files?.[0] ?? null);
    input.value = '';
  }

  onDragOver(event: DragEvent): void {
    event.preventDefault();
    this.isDragging.set(true);
  }

  onDragLeave(event: DragEvent): void {
    event.preventDefault();
    this.isDragging.set(false);
  }

  onDrop(event: DragEvent): void {
    event.preventDefault();
    this.isDragging.set(false);
    this.setSelectedFile(event.dataTransfer?.files[0] ?? null);
  }

  async uploadSelectedFile(): Promise<void> {
    const file = this.selectedFile();
    if (!file || this.isUploadingFile()) {
      return;
    }

    this.isUploadingFile.set(true);
    this.notice.set(null);
    try {
      const result = await firstValueFrom(this.api.uploadFile(file));
      this.selectedFile.set(null);
      this.showNotice('success', `Added ${result.sourceTitle} as ${result.chunksSaved} searchable chunks.`);
      await this.refreshDocuments();
    } catch (error: unknown) {
      this.showNotice('error', this.getErrorMessage(error));
    } finally {
      this.isUploadingFile.set(false);
    }
  }

  async removeDocument(document: DocumentSummary): Promise<void> {
    if (this.deletingSource() || !window.confirm(`Remove "${document.sourceTitle}" and all of its chunks?`)) {
      return;
    }

    this.deletingSource.set(document.sourceTitle);
    this.notice.set(null);
    try {
      await firstValueFrom(this.api.deleteDocument(document.sourceTitle));
      this.showNotice('success', `Removed ${document.sourceTitle}.`);
      await this.refreshDocuments();
    } catch (error: unknown) {
      this.showNotice('error', this.getErrorMessage(error));
    } finally {
      this.deletingSource.set(null);
    }
  }

  async askQuestion(): Promise<void> {
    this.questionForm.markAllAsTouched();
    const question = this.questionForm.controls.question.value.trim();
    if (this.questionForm.invalid || !question || this.isAsking()) {
      return;
    }

    this.messages.update(messages => [...messages, { role: 'user', text: question }]);
    this.questionForm.reset();
    this.isAsking.set(true);
    try {
      const response = await firstValueFrom(this.api.ask(question));
      this.messages.update(messages => [...messages, {
        role: 'assistant',
        text: response.answer,
        sources: response.sources,
      }]);
    } catch (error: unknown) {
      this.messages.update(messages => [...messages, {
        role: 'assistant',
        text: this.getErrorMessage(error),
        failed: true,
      }]);
    } finally {
      this.isAsking.set(false);
    }
  }

  private setSelectedFile(file: File | null): void {
    if (!file) {
      return;
    }

    const extension = file.name.split('.').pop()?.toLowerCase();
    if (!extension || !['pdf', 'txt', 'md'].includes(extension)) {
      this.selectedFile.set(null);
      this.showNotice('error', 'Choose a PDF, TXT, or MD file.');
      return;
    }

    if (file.size > 10 * 1024 * 1024) {
      this.selectedFile.set(null);
      this.showNotice('error', 'Files must be 10 MB or smaller.');
      return;
    }

    this.notice.set(null);
    this.selectedFile.set(file);
  }

  private showNotice(kind: Notice['kind'], message: string): void {
    this.notice.set({ kind, message });
  }

  private getErrorMessage(error: unknown): string {
    if (error instanceof HttpErrorResponse) {
      if (typeof error.error === 'object' && error.error !== null) {
        const problem = error.error as Record<string, unknown>;
        if (typeof problem['detail'] === 'string') {
          return problem['detail'];
        }
        if (typeof problem['title'] === 'string') {
          return problem['title'];
        }
      }

      return error.status === 0
        ? 'Could not reach the API. Make sure DocuMind.Api is running on port 5114.'
        : `The request failed (${error.status}).`;
    }

    return 'Something went wrong. Please try again.';
  }
}
