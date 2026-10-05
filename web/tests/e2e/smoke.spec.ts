// Risk #8 (context/foundation/test-plan.md): every layer is green on its own, but the assembled app in a
// real browser — ng serve proxy, authInterceptor, route guards, polling, worker — does not get a new
// user through the minimal flow. Real API and database (Development, `Sample` generator), no HTTP mocks.
//
// Seed (/10x-e2e-setup) extended by /10x-e2e (context/changes/testing-e2e-smoke/plan.md, phase 2) — the
// plan keeps exactly one e2e test. State matrices stay in the contract and component specs (risk #3).
//
// Oracle: only what the UI and the server-scored feedback show — the question count N, the per-question
// Correct/Incorrect. Never the `Sample` generator's fixed set (its size, or the option labelled correct).
//
// Cleanup: none possible — the MVP has no account deletion. Each run registers its own account, and the
// account barrier (FR-003) keeps rows from earlier runs out of everything this test sees.
import { expect, test } from '@playwright/test';

test('new user gets through the minimal flow in the browser (#8)', async ({ page }) => {
  // Above the 30 s wait for Ready, so a stuck generation fails on that assertion, not on the test timeout.
  test.setTimeout(90_000);
  const runId = `${Date.now()}-${Math.random().toString(36).slice(2, 8)}`;
  const email = `e2e-${runId}@example.test`;
  const title = `E2E smoke ${runId}`;
  // At least 500 characters after trimming (Articles:MinContentLength).
  const content = Array.from(
    { length: 6 },
    (_, i) =>
      `Paragraph ${i + 1} of run ${runId}: spaced repetition moves a fact into long-term memory by reviewing it just before it would be forgotten.`,
  ).join('\n\n');
  test.info().annotations.push({ type: 'test-data', description: email });

  const main = page.getByRole('main');

  // 1. Register — logs in and lands in the library.
  await page.goto('/register');
  // reuseExistingServer reuses whatever listens on the port — make another app fail here, not later.
  await expect(
    page.getByRole('link', { name: 'Rewise' }),
    'the app on baseURL is not Rewise',
  ).toBeVisible();
  // /health answered through the ng serve proxy.
  await expect(page.getByRole('status').filter({ hasText: 'API ok' })).toBeVisible();

  await page.getByLabel('Email').fill(email);
  // At least 12 characters (Program.cs, Identity options); not a secret — the account is throwaway.
  await page.getByLabel('Password').fill('e2e-smoke-password');
  await page.getByRole('button', { name: 'Create account' }).click();

  // The token reached /api and the guard let the user in.
  await expect(page).toHaveURL('/');
  await expect(page.getByRole('heading', { name: 'Your library' })).toBeVisible();
  await expect(page.getByText(email)).toBeVisible();
  await expect(page.getByRole('button', { name: 'Log out' })).toBeVisible();

  // 2. Paste an article.
  await main.getByRole('link', { name: 'Add article' }).click();
  await page.getByLabel('Title (optional)').fill(title);
  await page.getByLabel('Article text').fill(content);
  await main.getByRole('button', { name: 'Add article' }).click();
  await expect(page).toHaveURL(/\/articles\/[0-9a-f-]{36}$/);
  await expect(main.getByRole('heading', { name: title })).toBeVisible();

  // 3. Polling ends at Ready (the worker picked the job up). A failed generation ends the test at once
  //    instead of waiting out the timeout.
  const articleStatus = main.getByRole('status');
  await expect(articleStatus).toHaveText(/^\s*(Ready|Generation failed)\s*$/, { timeout: 30_000 });
  await expect(articleStatus, 'generation failed').toHaveText('Ready');
  const countText = await main.getByText(/^\s*\d+ questions?\s*$/).textContent();
  const questionCount = Number(countText?.match(/\d+/)?.[0]);
  expect(questionCount, `question count from "${countText}"`).toBeGreaterThan(0);

  // 4. The post-add test: answer every question; tally the server's verdicts.
  await main.getByRole('button', { name: 'Start test' }).click();
  await expect(page).toHaveURL(/\/tests\/[0-9a-f-]{36}$/);
  let correct = 0;
  let incorrect = 0;
  for (let i = 1; i <= questionCount; i++) {
    // Waiting for the expected index also waits out the render after "Next".
    await expect(main.getByText(/^\s*Question \d+ of \d+\s*$/)).toHaveText(
      `Question ${i} of ${questionCount}`,
    );
    // By position, not by name: the answer must not come from the generator's labels.
    await main.getByRole('listitem').getByRole('button').first().click();
    // During a question the feedback is the only status in main.
    const feedback = main.getByRole('status');
    await expect(feedback).toHaveText(/^\s*(Correct|Incorrect)\s*$/);
    if ((await feedback.textContent())?.trim() === 'Correct') correct++;
    else incorrect++;
    const next = i < questionCount ? 'Next' : 'See result';
    await main.getByRole('button', { name: next, exact: true }).click();
  }

  // 5. The result matches the tally and covers every question, with the post-add note.
  expect(correct + incorrect).toBe(questionCount);
  await expect(main.getByRole('status')).toHaveText(`${correct} correct, ${incorrect} incorrect`);
  await expect(main.getByText(/test right after adding the article/)).toBeVisible();

  // 6. The library row shows the same article, count and post-add result.
  await page.goto('/');
  const row = main
    .getByRole('listitem')
    .filter({ has: page.getByRole('link', { name: title, exact: true }) });
  await expect(row).toHaveCount(1);
  await expect(row.getByText('Ready', { exact: true })).toBeVisible();
  await expect(row.getByText(new RegExp(`^\\s*${questionCount} questions?\\s*$`))).toBeVisible();
  await expect(row.getByText(/^\s*Last test:/)).toHaveText(
    new RegExp(
      `^\\s*Last test: ${correct} correct, ${incorrect} incorrect\\s+·\\s+.+\\s+\\(post-add\\)\\s*$`,
    ),
  );
});
