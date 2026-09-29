import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { HEALTH_TIMEOUT_MS, Health, HealthStatus } from './health';

describe('Health', () => {
  let service: Health;
  let httpTesting: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(Health);
    httpTesting = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpTesting.verify();
  });

  function checkAndCapture(): HealthStatus[] {
    const results: HealthStatus[] = [];
    service.check().subscribe((status) => results.push(status));
    return results;
  }

  it('returns ok for 200 with status "ok"', () => {
    const results = checkAndCapture();

    const req = httpTesting.expectOne('/health');
    expect(req.request.method).toBe('GET');
    req.flush({ status: 'ok' });

    expect(results).toEqual(['ok']);
  });

  it('returns unreachable for 200 with another body', () => {
    const results = checkAndCapture();

    httpTesting.expectOne('/health').flush({ status: 'degraded' });

    expect(results).toEqual(['unreachable']);
  });

  it.each([500, 504])('returns unreachable for HTTP %i', (status) => {
    const results = checkAndCapture();

    httpTesting.expectOne('/health').flush('error', { status, statusText: 'Error' });

    expect(results).toEqual(['unreachable']);
  });

  it('returns unreachable for a network error', () => {
    const results = checkAndCapture();

    httpTesting.expectOne('/health').error(new ProgressEvent('error'));

    expect(results).toEqual(['unreachable']);
  });

  it('returns unreachable when the API does not answer in time', () => {
    vi.useFakeTimers();
    try {
      const results = checkAndCapture();
      const req = httpTesting.expectOne('/health');

      vi.advanceTimersByTime(HEALTH_TIMEOUT_MS - 1);
      expect(results).toEqual([]);

      vi.advanceTimersByTime(1);
      expect(results).toEqual(['unreachable']);
      expect(req.cancelled).toBe(true);
    } finally {
      vi.useRealTimers();
    }
  });
});
