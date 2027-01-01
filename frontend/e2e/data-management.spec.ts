import { expect, test } from '@playwright/test';

test('record editing is visible, persists after refresh, and deletion confirms', async ({
  page,
}) => {
  const email = `manage-${Date.now()}@example.test`;
  await page.goto('/');
  await page.getByRole('button', { name: 'New here? Create a workspace' }).click();
  await page.getByLabel('Workspace name').fill('Data management test');
  await page.getByLabel('Your name').fill('Workspace Owner');
  await page.getByLabel('Email address').fill(email);
  await page.getByLabel('Password').fill('BrowserTestPassword123!');
  await page.getByRole('button', { name: 'Create workspace' }).click();
  await expect(page.getByText('Workspace created. Sign in to continue.')).toBeVisible();
  await page.getByLabel('Password').fill('BrowserTestPassword123!');
  await page.getByRole('button', { name: 'Sign in', exact: true }).click();
  await expect(page.getByText('Good to see you, Workspace.')).toBeVisible();
  for (const kind of [
    'Department',
    'Employee',
    'Supplier',
    'Product',
    'Purchase',
    'Expense',
    'Task',
    'Policy',
  ]) {
    await page.getByRole('button', { name: kind, exact: true }).click();
    await page.getByPlaceholder('Enter a title').fill(`${kind} original`);
    await page.getByRole('button', { name: 'Add record' }).click();
    await expect(page.getByRole('heading', { name: `${kind} original` })).toBeVisible();
    await page.getByRole('button', { name: 'Edit', exact: true }).click();
    await expect(page.getByPlaceholder('Enter a title')).toBeFocused();
    await page.getByPlaceholder('Enter a title').fill(`${kind} updated`);
    await page.getByRole('button', { name: 'Save changes' }).click();
    await expect(page.getByRole('heading', { name: `${kind} updated` })).toBeVisible();
    await page.reload();
    await page.getByRole('button', { name: kind, exact: true }).click();
    await expect(page.getByRole('heading', { name: `${kind} updated` })).toBeVisible();
    page.once('dialog', (dialog) => dialog.accept());
    await page.getByRole('button', { name: 'Delete', exact: true }).click();
    await expect(page.getByRole('heading', { name: `${kind} updated` })).toHaveCount(0);
  }
});
