import { HttpErrorResponse, HttpInterceptorFn, HttpClient } from '@angular/common/http';
import { inject } from '@angular/core';
import { Observable, catchError, finalize, shareReplay, switchMap, tap, throwError } from 'rxjs';

type RefreshedSession = { accessToken: string; name: string; role: string };
let pendingRefresh: Observable<RefreshedSession> | null = null;

export const refreshInterceptor: HttpInterceptorFn = (request, next) => {
  const http = inject(HttpClient);
  return next(request).pipe(
    catchError((error) => {
      if (
        !(error instanceof HttpErrorResponse) ||
        error.status !== 401 ||
        request.url.includes('/api/auth/')
      )
        return throwError(() => error);
      pendingRefresh ??= http
        .post<RefreshedSession>('/api/auth/refresh', {}, { withCredentials: true })
        .pipe(
          tap((response) => {
            sessionStorage.setItem('ops-token', response.accessToken);
            sessionStorage.setItem('ops-name', response.name);
            sessionStorage.setItem('ops-role', response.role);
            window.dispatchEvent(new Event('ops-session-updated'));
          }),
          catchError((refreshError) => {
            sessionStorage.removeItem('ops-token');
            sessionStorage.removeItem('ops-name');
            sessionStorage.removeItem('ops-role');
            window.dispatchEvent(new Event('ops-session-expired'));
            return throwError(() => refreshError);
          }),
          finalize(() => (pendingRefresh = null)),
          shareReplay({ bufferSize: 1, refCount: false }),
        );
      return pendingRefresh.pipe(
        switchMap((response) =>
          next(request.clone({ setHeaders: { Authorization: `Bearer ${response.accessToken}` } })),
        ),
      );
    }),
  );
};
