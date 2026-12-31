import { expect, test } from '@playwright/test';

test('major views expose named controls and fit a mobile viewport', async ({ page }) => {
  const email = `accessibility-${Date.now()}-${Math.random().toString(36).slice(2)}@example.test`;
  await page.goto('/');
  await page.getByRole('button', { name: 'New here? Create a workspace' }).click();
  await page.getByLabel('Workspace name').fill('Accessibility workspace');
  await page.getByLabel('Your name').fill('Avery Morgan');
  await page.getByLabel('Email address').fill(email);
  await page.getByLabel('Password').fill('BrowserTestPassword123!');
  await page.getByRole('button', { name: 'Create workspace' }).click();
  await page.getByLabel('Password').fill('BrowserTestPassword123!');
  await page.getByRole('button', { name: 'Sign in', exact: true }).click();
  await expect(page.getByText('Good to see you, Avery.')).toBeVisible();

  const views = [
    'Overview',
    'Department',
    'Employee',
    'Leave',
    'Product',
    'Supplier',
    'Purchase',
    'Expense',
    'Task',
    'Policy',
    'AI Copilot',
    'Knowledge base',
    'Workflows',
    'Approvals',
    'Reports',
    'Alerts & predictions',
    'Notifications',
    'Administration',
  ];
  const navigation = page.getByRole('navigation', { name: 'Main navigation' });
  for (const name of views) {
    await navigation.getByRole('button', { name, exact: true }).click({ timeout: 5_000 });
    const unnamed = await page.evaluate(() =>
      [...document.querySelectorAll('button, input, select, textarea, a[href]')]
        .filter((element) => element.getClientRects().length > 0)
        .filter((element) => {
          const control = element as HTMLInputElement;
          return !(
            element.getAttribute('aria-label')?.trim() ||
            element.getAttribute('aria-labelledby')?.trim() ||
            (control.labels && [...control.labels].some((label) => label.textContent?.trim())) ||
            element.textContent?.trim() ||
            (control.value && (control.type === 'submit' || control.type === 'button'))
          );
        })
        .map((element) => element.outerHTML.slice(0, 120)),
    );
    expect(unnamed, `Unnamed controls in ${name}`).toEqual([]);
  }

  await page.setViewportSize({ width: 390, height: 844 });
  for (const name of [
    'Overview',
    'Product',
    'Task',
    'AI Copilot',
    'Workflows',
    'Reports',
    'Administration',
  ]) {
    await page.getByRole('button', { name: 'Toggle navigation' }).click();
    await navigation.getByRole('button', { name, exact: true }).click({ timeout: 5_000 });
    expect(
      await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth),
      `Horizontal overflow in ${name}`,
    ).toBe(true);
  }
});
