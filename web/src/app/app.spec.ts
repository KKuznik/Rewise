import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { App } from './app';

describe('App', () => {
  let httpTesting: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [App],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    httpTesting = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpTesting.verify();
  });

  function statusText(element: HTMLElement): string | undefined {
    return element.querySelector('.api-status')?.textContent?.trim();
  }

  it('should create the app', () => {
    const fixture = TestBed.createComponent(App);
    expect(fixture.componentInstance).toBeTruthy();
    fixture.detectChanges();
    httpTesting.expectOne('/health');
  });

  it('shows "Checking API…" while the health request is pending', async () => {
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    httpTesting.expectOne('/health');
    await fixture.whenStable();

    expect(statusText(fixture.nativeElement)).toBe('Checking API…');
  });

  it('shows "API ok" when the API answers ok', async () => {
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    httpTesting.expectOne('/health').flush({ status: 'ok' });
    await fixture.whenStable();

    expect(statusText(fixture.nativeElement)).toBe('API ok');
  });

  it('shows "API unreachable" when the API fails', async () => {
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    httpTesting.expectOne('/health').error(new ProgressEvent('error'));
    await fixture.whenStable();

    expect(statusText(fixture.nativeElement)).toBe('API unreachable');
  });
});
