import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

export interface DocumentSummary {
  sourceTitle: string;
  chunkCount: number;
  createdAt: string;
}

export interface IngestResult {
  sourceTitle: string;
  chunksSaved: number;
}

export interface SourceCitation {
  sourceTitle: string;
  chunkIndex: number;
  content: string;
  distance: number;
  similarity: number;
}

export interface RagResponse {
  answer: string;
  sources: SourceCitation[];
}

@Injectable({ providedIn: 'root' })
export class DocumentApiService {
  private readonly http = inject(HttpClient);
  private readonly apiUrl = 'http://localhost:5114/api';

  listDocuments(): Observable<DocumentSummary[]> {
    return this.http.get<DocumentSummary[]>(`${this.apiUrl}/documents`);
  }

  addText(title: string, content: string): Observable<IngestResult> {
    return this.http.post<IngestResult>(`${this.apiUrl}/documents`, { title, content });
  }

  uploadFile(file: File): Observable<IngestResult> {
    const formData = new FormData();
    formData.append('file', file, file.name);
    return this.http.post<IngestResult>(`${this.apiUrl}/documents/upload`, formData);
  }

  deleteDocument(sourceTitle: string): Observable<void> {
    return this.http.delete<void>(`${this.apiUrl}/documents/${encodeURIComponent(sourceTitle)}`);
  }

  ask(question: string): Observable<RagResponse> {
    return this.http.post<RagResponse>(`${this.apiUrl}/rag-ask`, { question });
  }
}
