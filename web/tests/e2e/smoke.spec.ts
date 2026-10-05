// Risk #8 (context/foundation/test-plan.md): every layer is green on its own, but the assembled app in a
// real browser — ng serve proxy, authInterceptor, route guards, polling, worker — does not get a new
// user through the minimal flow. Real API and database (Development, `Sample` generator), no HTTP mocks.
//
// Seed (/10x-e2e-setup): the first leg, registration → library. /10x-e2e extends this same test to the
// whole flow (context/changes/testing-e2e-smoke/plan.md, phase 2) — the plan keeps exactly one e2e test.
//
// Cleanup: none possible — the MVP has no account deletion. Each run registers its own account, and the
// account barrier (FR-003) keeps rows from earlier runs out of everything this test sees.
import { expect, test } from '@playwright/test';

test('new user gets through the minimal flow in the browser (#8)', async ({ page }) => {
  const email = `e2e-${Date.now()}-${Math.random().toString(36).slice(2, 8)}@example.test`;

  await page.goto('/register');
  // reuseExistingServer reuses whatever listens on the port — make another app fail here, not later.
  await expect(page.getByRole('link', { name: 'Rewise' }), 'the app on baseURL is not Rewise').toBeVisible();
  // /health answered through the ng serve proxy.
  await expect(page.getByRole('status').filter({ hasText: 'API ok' })).toBeVisible();

  await page.getByLabel('Email').fill(email);
  // At least 12 characters (Program.cs, Identity options); not a secret — the account is throwaway.
  await page.getByLabel('Password').fill('e2e-smoke-password');
  await page.getByRole('button', { name: 'Create account' }).click();

  // Registration logs in and lands in the library: the token reached /api and the guard let the user in.
  await expect(page).toHaveURL('/');
  await expect(page.getByRole('heading', { name: 'Your library' })).toBeVisible();
  await expect(page.getByText(email)).toBeVisible();
  await expect(page.getByRole('button', { name: 'Log out' })).toBeVisible();
});
