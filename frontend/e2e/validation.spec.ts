import { expect, test } from '@playwright/test';
import { fieldError, parseApiError } from '../src/app/api-error';

test('service indicator reports wake-up, failure and manual recovery without polling', async ({
  page,
}) => {
  let probes = 0;
  const release = Promise.withResolvers<void>();
  await page.route('**/api/readiness', async (route) => {
    probes++;
    if (probes === 1) await release.promise;
    await route.fulfill({ status: probes === 1 ? 503 : 200, json: { status: 'ready' } });
  });
  await page.goto('/');
  const status = page.getByRole('button', { name: /Core services:/ });
  await expect(status).toContainText('Waking services');
  release.resolve();
  await expect(status).toContainText('Services unavailable');
  await status.click();
  await expect(status).toContainText('Core services ready');
  expect(probes).toBe(2);
  await page.setViewportSize({ width: 390, height: 844 });
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true);
});

test('API errors retain safe field details and hide server diagnostics', () => {
  const validation = parseApiError({
    status: 400,
    error: {
      errors: { email: ['Enter a valid email address.'], password: ['Password is required.'] },
    },
  });
  expect(fieldError(validation, 'email')).toBe('Enter a valid email address.');
  expect(fieldError(validation, 'password')).toBe('Password is required.');
  expect(parseApiError({ status: 429, error: {} }).message).toContain('request limit');
  for (const status of [401, 403, 404, 409, 413, 415, 422, 429, 500, 502, 503, 504]) {
    expect(parseApiError({ status, error: {} }).message, `HTTP ${status}`).not.toContain(
      'Request failed',
    );
  }
  expect(
    parseApiError({ status: 400, error: { errors: { input: 'Correct the request.' } } }).fields[
      'input'
    ],
  ).toBe('Correct the request.');
  expect(parseApiError({ status: 0 }).retryable).toBe(true);
  expect(
    parseApiError({ status: 503, error: { detail: 'SQL Server password=secret' } }).message,
  ).not.toContain('secret');
  expect(
    parseApiError({
      status: 409,
      error: { detail: 'System.InvalidOperationException at C:\\src\\Program.cs' },
    }).message,
  ).not.toContain('Program.cs');
  expect(
    parseApiError({
      status: 500,
      error: { traceId: 'test-trace-123', detail: 'private stack trace' },
    }).message,
  ).toContain('test-trace-123');
});

test('registration shows inline validation and keeps entered values after API rejection', async ({
  page,
}) => {
  await page.goto('/');
  await page.getByRole('button', { name: 'New here? Create a workspace' }).click();
  await page.getByRole('button', { name: 'Create workspace' }).click();
  await expect(page.getByText('Please correct the highlighted fields.')).toBeVisible();
  await expect(page.getByText('Workspace name must contain 2 to 160 characters.')).toBeVisible();
  await page.getByLabel('Workspace name').fill('Validation workspace');
  await page.getByLabel('Your name').fill('Avery Morgan');
  await page.getByLabel('Email address').fill('avery@example.test');
  await page.getByLabel('Password').fill('too-short');
  await page.getByRole('button', { name: 'Create workspace' }).click();
  await expect(page.getByText('Password must contain at least 12 characters.')).toBeVisible();
  await expect(page.locator('#auth-password')).toHaveAttribute('aria-invalid', 'true');
  await page.getByLabel('Password').fill('BrowserTestPassword123!');
  await page.route('**/api/auth/register', async (route) => {
    await route.fulfill({
      status: 400,
      contentType: 'application/problem+json',
      body: JSON.stringify({ errors: { email: ['This address needs correction.'] } }),
    });
  });
  await page.getByRole('button', { name: 'Create workspace' }).click();
  await expect(page.getByText('This address needs correction.')).toBeVisible();
  await expect(page.getByLabel('Workspace name')).toHaveValue('Validation workspace');
  await expect(page.getByLabel('Your name')).toHaveValue('Avery Morgan');
  await page.getByLabel('Email address').fill('corrected@example.test');
  await expect(page.getByText('This address needs correction.')).toHaveCount(0);
  await page.unroute('**/api/auth/register');
  await page.route('**/api/auth/register', async (route) => {
    await route.fulfill({
      status: 400,
      contentType: 'application/problem+json',
      body: JSON.stringify({ errors: { input: ['Provide a valid workspace and password.'] } }),
    });
  });
  await page.getByRole('button', { name: 'Create workspace' }).click();
  await expect(page.getByText('Provide a valid workspace and password.')).toBeVisible();
});

test('registration prevents duplicate submissions and exposes validation on mobile', async ({
  page,
}) => {
  await page.setViewportSize({ width: 390, height: 844 });
  let requests = 0;
  await page.route('**/api/auth/register', async (route) => {
    requests += 1;
    await new Promise((resolve) => setTimeout(resolve, 400));
    await route.fulfill({ status: 201, contentType: 'application/json', body: '{}' });
  });
  await page.goto('/');
  await page.getByRole('button', { name: 'New here? Create a workspace' }).click();
  await page.getByLabel('Workspace name').fill('Mobile workspace');
  await page.getByLabel('Your name').fill('Avery Morgan');
  await page.getByLabel('Email address').fill('mobile@example.test');
  await page.getByLabel('Password').fill('BrowserTestPassword123!');
  await page.getByRole('button', { name: 'Create workspace' }).click();
  await expect(page.getByRole('button', { name: 'Please wait…' })).toBeDisabled();
  await expect(page.getByText('Workspace created. Sign in to continue.')).toBeVisible();
  expect(requests).toBe(1);
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(
    true,
  );
});

test('record field errors remain accessible in the dark theme on mobile', async ({ page }) => {
  const email = `dark-validation-${Date.now()}@example.test`;
  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto('/');
  await page.getByRole('button', { name: 'New here? Create a workspace' }).click();
  await page.getByLabel('Workspace name').fill('Dark validation workspace');
  await page.getByLabel('Your name').fill('Avery Morgan');
  await page.getByLabel('Email address').fill(email);
  await page.getByLabel('Password').fill('BrowserTestPassword123!');
  await page.getByRole('button', { name: 'Create workspace' }).click();
  await expect(page.getByText('Workspace created. Sign in to continue.')).toBeVisible();
  await page.getByLabel('Password').fill('BrowserTestPassword123!');
  await page.getByRole('button', { name: 'Sign in', exact: true }).click();
  await page.getByRole('button', { name: 'Use dark theme' }).click();
  await page.getByRole('button', { name: 'Toggle navigation' }).click();
  await page.getByRole('button', { name: 'Task', exact: true }).click();
  await page.getByRole('button', { name: 'New task' }).click();
  await page.getByRole('button', { name: 'Add record' }).click();
  await expect(page.locator('#record-title')).toHaveAttribute('aria-invalid', 'true');
  await expect(page.locator('#record-title-error')).toBeVisible();
  await expect(page.locator('#record-title')).toBeFocused();
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(
    true,
  );
});

test('required marks stay beside labels and the brand returns to the correct home', async ({
  page,
}) => {
  const misalignedMarks = async () =>
    page.locator('.required-mark:visible').evaluateAll((marks) =>
      marks.flatMap((mark) => {
        const label = mark.closest('label');
        if (!label) return ['missing label'];
        const markBox = mark.getBoundingClientRect();
        const labelBox = label.getBoundingClientRect();
        return Math.abs(markBox.top - labelBox.top) < 10 && markBox.left > labelBox.left
          ? []
          : [
              `${label.textContent?.trim().slice(0, 40)}: mark top ${markBox.top}, label top ${labelBox.top}`,
            ];
      }),
    );

  await page.goto('/');
  await page.keyboard.press('Tab');
  await expect(page.getByRole('button', { name: 'OpsCopilot AI home' })).toBeFocused();
  expect(
    await page
      .getByRole('button', { name: 'OpsCopilot AI home' })
      .evaluate((button) => getComputedStyle(button).outlineStyle),
  ).toBe('solid');
  await page.getByRole('button', { name: 'New here? Create a workspace' }).click();
  await expect(page.getByRole('heading', { name: 'Create a workspace' })).toBeVisible();
  expect(await misalignedMarks()).toEqual([]);
  await page.emulateMedia({ reducedMotion: 'reduce' });
  const durations = await page
    .getByRole('button', { name: 'Create workspace' })
    .evaluate((button) => getComputedStyle(button).transitionDuration);
  expect(durations.split(',').every((duration) => Number.parseFloat(duration) <= 0.001)).toBe(true);
  await page.setViewportSize({ width: 390, height: 844 });
  expect(await misalignedMarks()).toEqual([]);
  await page.getByRole('button', { name: 'OpsCopilot AI home' }).click();
  await expect(page.getByRole('button', { name: 'Sign in', exact: true })).toBeVisible();

  const email = `brand-${Date.now()}@example.test`;
  await page.getByRole('button', { name: 'New here? Create a workspace' }).click();
  await page.getByLabel('Workspace name').fill('Brand navigation');
  await page.getByLabel('Your name').fill('Avery Morgan');
  await page.getByLabel('Email address').fill(email);
  await page.getByLabel('Password').fill('BrowserTestPassword123!');
  await page.getByRole('button', { name: 'Create workspace' }).click();
  await expect(page.getByText('Workspace created. Sign in to continue.')).toBeVisible();
  await page.getByLabel('Password').fill('BrowserTestPassword123!');
  await page.getByRole('button', { name: 'Sign in', exact: true }).click();
  await page.getByRole('button', { name: 'Toggle navigation' }).click();
  await page.getByRole('button', { name: 'Task', exact: true }).click();
  await page.getByRole('button', { name: 'New task' }).click();
  await expect(page.getByRole('heading', { name: 'Add task' })).toBeVisible();
  expect(await misalignedMarks()).toEqual([]);
  await page.getByRole('dialog').getByRole('button', { name: 'Close', exact: true }).click();
  await page.getByRole('button', { name: 'OpsCopilot AI overview' }).click();
  await expect(page.getByText('Good to see you, Avery.')).toBeVisible();
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true);
  await page.setViewportSize({ width: 1280, height: 900 });
  await page.getByRole('button', { name: 'AI Copilot' }).click();
  await expect(page.getByRole('heading', { name: 'AI Copilot', exact: true })).toBeVisible();
  expect(await misalignedMarks()).toEqual([]);
  await page.getByRole('button', { name: 'Workflows' }).click();
  await expect(page.getByRole('heading', { name: 'Workflows', exact: true })).toBeVisible();
  expect(await misalignedMarks()).toEqual([]);
  await page.getByRole('button', { name: 'Knowledge base' }).click();
  await expect(page.getByRole('heading', { name: 'Company documents' })).toBeVisible();
  expect(await misalignedMarks()).toEqual([]);
  await page.getByRole('button', { name: 'Administration' }).click();
  await expect(page.getByRole('heading', { name: 'Settings & audit' })).toBeVisible();
  expect(await misalignedMarks()).toEqual([]);
  await page.getByRole('button', { name: 'Alerts & predictions' }).click();
  await expect(page.getByRole('heading', { name: 'Alerts & predictions' })).toBeVisible();
  expect(await misalignedMarks()).toEqual([]);
});

test('authentication explains a slow host and enables a safe retry after failure', async ({
  page,
}) => {
  let requests = 0;
  let releaseResponse!: () => void;
  const responseHeld = new Promise<void>((resolve) => {
    releaseResponse = resolve;
  });
  await page.route('**/api/auth/login', async (route) => {
    requests += 1;
    await responseHeld;
    await route.fulfill({
      status: 503,
      contentType: 'application/problem+json',
      body: JSON.stringify({ detail: 'Service unavailable.' }),
    });
  });
  await page.goto('/');
  await page.getByLabel('Email address').fill('slow@example.test');
  await page.getByLabel('Password').fill('BrowserTestPassword123!');
  await page.getByRole('button', { name: 'Sign in', exact: true }).click();
  await expect(page.getByRole('button', { name: 'Please wait…' })).toBeDisabled();
  await expect(
    page.getByRole('status').filter({ hasText: 'free hosted service may be waking up' }),
  ).toBeVisible();
  releaseResponse();
  await expect(page.getByRole('alert').filter({ hasText: 'Please try again' })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Sign in', exact: true })).toBeEnabled();
  expect(requests).toBe(1);
  await expect(page.getByLabel('Email address')).toHaveValue('slow@example.test');

  let releaseRegistration!: () => void;
  const registrationHeld = new Promise<void>((resolve) => {
    releaseRegistration = resolve;
  });
  await page.route('**/api/auth/register', async (route) => {
    await registrationHeld;
    await route.fulfill({ status: 201, contentType: 'application/json', body: '{}' });
  });
  await page.getByRole('button', { name: 'New here? Create a workspace' }).click();
  await page.getByLabel('Workspace name').fill('Slow registration');
  await page.getByLabel('Your name').fill('Avery Morgan');
  await page.getByLabel('Email address').fill('slow-register@example.test');
  await page.getByLabel('Password').fill('BrowserTestPassword123!');
  await page.getByRole('button', { name: 'Create workspace' }).click();
  await expect(
    page.getByRole('status').filter({ hasText: 'free hosted service may be waking up' }),
  ).toBeVisible();
  releaseRegistration();
  await expect(page.getByText('Workspace created. Sign in to continue.')).toBeVisible();
});
