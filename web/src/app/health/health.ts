import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, catchError, map, of } from 'rxjs';

export type HealthStatus = 'ok' | 'unreachable';

@Injectable({
  providedIn: 'root',
})
export class Health {
  private readonly http = inject(HttpClient);

  /** Asks the API whether it is alive. Never errors: any failure maps to 'unreachable'. */
  check(): Observable<HealthStatus> {
    return this.http.get<{ status?: unknown }>('/health').pipe(
      map((body): HealthStatus => (body?.status === 'ok' ? 'ok' : 'unreachable')),
      catchError(() => of<HealthStatus>('unreachable')),
    );
  }
}
