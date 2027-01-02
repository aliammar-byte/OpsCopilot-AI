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
    if (!(await page.locator('#record-editor').evaluate((x: HTMLDialogElement) => x.open)))
      await page.getByRole('button', { name: /^New / }).click();
    await page.getByPlaceholder('Enter a title').fill(`${kind} original`);
    await page.getByRole('button', { name: 'Add record' }).click();
    await expect(page.getByText(`${kind} original`, { exact: true })).toBeVisible();
    await page.getByRole('button', { name: 'Edit', exact: true }).click();
    await expect(page.getByPlaceholder('Enter a title')).toBeFocused();
    if (!(await page.locator('#record-editor').evaluate((x: HTMLDialogElement) => x.open)))
      await page.getByRole('button', { name: /^New / }).click();
    await page.getByPlaceholder('Enter a title').fill(`${kind} updated`);
    await page.getByRole('button', { name: 'Save changes' }).click();
    await expect(page.getByText(`${kind} updated`, { exact: true })).toBeVisible();
    await page.reload();
    await page.getByRole('button', { name: kind, exact: true }).click();
    await expect(page.getByText(`${kind} updated`, { exact: true })).toBeVisible();
    await page.getByRole('button', { name: 'Delete', exact: true }).click();
    await page.getByRole('button', { name: 'Confirm deletion' }).click();
    await expect(page.getByText(`${kind} updated`, { exact: true })).toHaveCount(0);
  }
});

test('owner can empty one module and then reset only workspace data', async ({ page }) => {
  const email = `bulk-delete-${Date.now()}@example.test`;
  await page.goto('/');
  await page.getByRole('button', { name: 'New here? Create a workspace' }).click();
  await page.getByLabel('Workspace name').fill('Deletion browser workspace');
  await page.getByLabel('Your name').fill('Workspace Owner');
  await page.getByLabel('Email address').fill(email);
  await page.getByLabel('Password').fill('BrowserTestPassword123!');
  await page.getByRole('button', { name: 'Create workspace' }).click();
  await expect(page.getByText('Workspace created. Sign in to continue.')).toBeVisible();
  await page.getByLabel('Password').fill('BrowserTestPassword123!');
  await page.getByRole('button', { name: 'Sign in', exact: true }).click();
  await expect(page.getByText('Good to see you, Workspace.')).toBeVisible();
  await page.getByRole('button', { name: 'Task', exact: true }).click();
  if (!(await page.locator('#record-editor').evaluate((x: HTMLDialogElement) => x.open)))
    await page.getByRole('button', { name: /^New / }).click();
  await page.getByPlaceholder('Enter a title').fill('Disposable task');
  await page.getByRole('button', { name: 'Add record' }).click();
  await expect(page.getByText('Disposable task', { exact: true })).toBeVisible();
  const token = await page.evaluate(() => sessionStorage.getItem('ops-token'));
  for (let i = 0; i < 24; i++) {
    const created = await page.request.post('/api/records/task', {
      headers: { Authorization: `Bearer ${token}` },
      data: { title: `Selection task ${String(i).padStart(2, '0')}` },
    });
    expect(created.status()).toBe(201);
  }
  await page.getByRole('button', { name: 'Search', exact: true }).click();
  await expect(page.getByText('25 records', { exact: true })).toBeVisible();
  await page.getByRole('button', { name: /Name/ }).click();
  await expect(page.locator('tbody tr').first()).toContainText('Disposable task');
  await page.getByLabel('Select current page', { exact: true }).check();
  await expect(page.getByText('20 selected', { exact: true })).toBeVisible();
  await page.getByRole('button', { name: 'Select all 25 matching records' }).click();
  await expect(page.getByText('25 selected', { exact: true })).toBeVisible();
  await page.getByRole('button', { name: 'Delete selected', exact: true }).click();
  await expect(page.getByRole('heading', { name: 'Delete 25 records?' })).toBeVisible();
  await page.getByRole('dialog').getByRole('button', { name: 'Cancel', exact: true }).focus();
  await page.keyboard.press('Escape');
  await expect(page.getByRole('button', { name: 'Delete selected', exact: true })).toBeFocused();
  await page.getByRole('button', { name: 'Delete selected', exact: true }).click();
  await page.getByRole('button', { name: 'Confirm deletion' }).click();
  await expect(page.getByText('Disposable task', { exact: true })).toHaveCount(0);
  await page.getByRole('button', { name: 'Department', exact: true }).click();
  if (!(await page.locator('#record-editor').evaluate((x: HTMLDialogElement) => x.open)))
    await page.getByRole('button', { name: /^New / }).click();
  await page.getByPlaceholder('Enter a title').fill('Disposable department');
  await page.getByRole('button', { name: 'Add record' }).click();
  await page.getByRole('button', { name: 'Administration', exact: true }).click();
  await expect(page.getByRole('button', { name: 'Empty workspace data' })).toBeDisabled();
  await page.setViewportSize({ width: 390, height: 844 });
  await expect(page.getByLabel('Type DELETE WORKSPACE DATA to confirm')).toBeVisible();
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(
    true,
  );
  await page.getByLabel('Type DELETE WORKSPACE DATA to confirm').fill('DELETE WORKSPACE DATA');
  await page.getByRole('button', { name: 'Empty workspace data' }).click();
  await expect(page.getByText(/operational records deleted/)).toBeVisible();
  await page.getByRole('button', { name: 'Toggle navigation' }).click();
  await page.getByRole('button', { name: 'Department', exact: true }).click();
  await expect(page.getByText('Disposable department', { exact: true })).toHaveCount(0);
});
