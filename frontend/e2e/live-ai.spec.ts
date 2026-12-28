import { expect, test } from '@playwright/test';

test('local AI action and document retrieval use live services', async ({ page }) => {
  test.skip(
    process.env['OPSCOPILOT_LIVE_AI'] !== '1',
    'Requires local Ollama, SQL Server, Qdrant, and Tika.',
  );
  test.setTimeout(180_000);
  const email = `live-browser-${Date.now()}-${Math.random().toString(36).slice(2)}@example.test`;
  await page.goto('/');
  await page.getByRole('button', { name: 'New here? Create a workspace' }).click();
  await page.getByLabel('Workspace name').fill('Live browser verification');
  await page.getByLabel('Your name').fill('Verification Owner');
  await page.getByLabel('Email address').fill(email);
  await page.getByLabel('Password').fill('BrowserTestPassword123!');
  await page.getByRole('button', { name: 'Create workspace' }).click();
  await expect(page.getByText('Workspace created. Sign in to continue.')).toBeVisible();
  await page.getByLabel('Password').fill('BrowserTestPassword123!');
  await page.getByRole('button', { name: 'Sign in', exact: true }).click();

  await page.getByRole('button', { name: 'AI Copilot' }).click();
  await page
    .getByLabel('Action instruction')
    .fill('Prepare a purchase request for five office chairs at 250 dollars.');
  await page.getByRole('button', { name: 'Generate', exact: true }).click();
  await expect(page.getByRole('button', { name: 'Review and execute' })).toBeVisible({
    timeout: 120_000,
  });
  await page.getByRole('button', { name: 'Review and execute' }).click();
  await expect(page.getByText('purchase created with status pending.')).toBeVisible();
  await page.getByRole('button', { name: 'Approvals' }).click();
  await page.getByRole('button', { name: 'Approve' }).click();
  await expect(page.getByText('No requests await approval.')).toBeVisible();

  await page.getByRole('button', { name: 'Knowledge base' }).click();
  await page.getByLabel('Select a document').setInputFiles({
    name: 'travel-policy.txt',
    mimeType: 'text/plain',
    buffer: Buffer.from('Train tickets are allowed under 500 dollars with manager approval.'),
  });
  await page.getByRole('button', { name: 'Index document' }).click();
  await expect(page.getByText('Document indexed.')).toBeVisible({ timeout: 30_000 });
  await page.getByLabel('Document question').fill('When are train tickets allowed?');
  await page.getByRole('button', { name: 'Ask', exact: true }).click();
  await expect(page.getByRole('heading', { name: 'Sources' })).toBeVisible({ timeout: 120_000 });
  await expect(page.getByText('travel-policy.txt', { exact: false }).first()).toBeVisible();
});
