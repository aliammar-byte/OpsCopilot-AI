import { HttpClient, HttpHeaders } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { parseApiError } from './api-error';

@Injectable({ providedIn: 'root' })
export class Api {
  constructor(private readonly http: HttpClient) {}

  private options() {
    return {
      headers: new HttpHeaders({
        Authorization: `Bearer ${sessionStorage.getItem('ops-token') ?? ''}`,
      }),
      withCredentials: true,
    };
  }
  get<T>(path: string): Observable<T> {
    return this.http.get<T>(`/api${path}`, this.options());
  }
  post<T>(path: string, body: unknown): Observable<T> {
    return this.http.post<T>(`/api${path}`, body, this.options());
  }
  patch<T>(path: string, body: unknown): Observable<T> {
    return this.http.patch<T>(`/api${path}`, body, this.options());
  }
  upload<T>(path: string, file: File): Observable<T> {
    const form = new FormData();
    form.append('file', file);
    return this.http.post<T>(`/api${path}`, form, this.options());
  }
  download(path: string): Observable<Blob> {
    return this.http.get(`/api${path}`, { ...this.options(), responseType: 'blob' });
  }
}

export function errorMessage(error: unknown): string {
  return parseApiError(error).message;
}
