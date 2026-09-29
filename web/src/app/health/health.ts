import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, catchError, map, of, timeout } from 'rxjs';

export type HealthStatus = 'ok' | 'unreachable';

/** A hung API (connection accepted, no answer) counts as unreachable after this long. */
export const HEALTH_TIMEOUT_MS = 5000;

@Injectable({
  providedIn: 'root',
})
export class Health {
  private readonly http = inject(HttpClient);

  /** Asks the API whether it is alive. Never errors: any failure maps to 'unreachable'. */
  check(): Observable<HealthStatus> {
    return this.http.get<{ status?: unknown }>('/health').pipe(
      timeout(HEALTH_TIMEOUT_MS),
      map((body): HealthStatus => (body?.status === 'ok' ? 'ok' : 'unreachable')),
      catchError(() => of<HealthStatus>('unreachable')),
    );
  }
}
