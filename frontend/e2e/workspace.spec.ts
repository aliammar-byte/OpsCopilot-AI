import { expect, test } from '@playwright/test';

test('module details persist through forms and can be cleared', async ({ page }) => {
  const email = `details-${Date.now()}-${Math.random().toString(36).slice(2)}@example.test`;
  await page.goto('/');
  await page.getByRole('button', { name: 'New here? Create a workspace' }).click();
  await page.getByLabel('Workspace name').fill('Module detail check');
  await page.getByLabel('Your name').fill('Avery Morgan');
  await page.getByLabel('Email address').fill(email);
  await page.getByLabel('Password').fill('BrowserTestPassword123!');
  await page.getByRole('button', { name: 'Create workspace' }).click();
  await page.getByLabel('Password').fill('BrowserTestPassword123!');
  await page.getByRole('button', { name: 'Sign in', exact: true }).click();
  await expect(page.getByText('Good to see you, Avery.')).toBeVisible();

  const fields = [
    { kind: 'Department', label: 'Cost center', value: 'FIN-01' },
    { kind: 'Employee', label: 'Job title', value: 'Analyst' },
    { kind: 'Leave', label: 'Reason', value: 'Family appointment' },
    { kind: 'Product', label: 'Unit', value: 'box' },
    { kind: 'Supplier', label: 'Phone', value: '+1 555 0123' },
    { kind: 'Purchase', label: 'Needed by', value: '2027-01-10' },
    { kind: 'Expense', label: 'Category', value: 'Travel' },
  ] as const;
  for (const field of fields) {
    await page.getByRole('button', { name: field.kind, exact: true }).click();
    if (!(await page.locator('#record-editor').evaluate((x: HTMLDialogElement) => x.open)))
      await page.getByRole('button', { name: /^New / }).click();
    await page.getByPlaceholder('Enter a title').fill(`${field.kind} detail`);
    await page.getByLabel(field.label).fill(field.value);
    if (field.kind === 'Leave') {
      await page.getByLabel('Start date').fill('2027-01-01');
      await page.getByLabel('End date').fill('2027-01-02');
    }
    await page.getByRole('button', { name: 'Add record' }).click();
    await page.getByRole('button', { name: 'View', exact: true }).click();
    await expect(page.getByRole('dialog').getByText(field.value, { exact: true })).toBeVisible();
    await page.getByRole('dialog').getByRole('button', { name: 'Close', exact: true }).click();
  }
  await page.getByRole('button', { name: 'Task', exact: true }).click();
  if (!(await page.locator('#record-editor').evaluate((x: HTMLDialogElement) => x.open)))
    await page.getByRole('button', { name: /^New / }).click();
  await page.getByPlaceholder('Enter a title').fill('Task detail');
  await page.getByLabel('Priority').selectOption('high');
  await page.getByRole('button', { name: 'Add record' }).click();
  await expect(page.getByRole('cell', { name: 'high / No due date', exact: true })).toBeVisible();
  await page.getByRole('button', { name: 'Edit' }).click();
  await page.getByLabel('Priority').selectOption('');
  await page.getByRole('button', { name: 'Save changes' }).click();
  await expect(page.getByRole('cell', { name: 'high / No due date', exact: true })).toHaveCount(0);
});

test('analytics, inventory movement, and administration controls use stored data', async ({
  page,
}) => {
  const email = `controls-${Date.now()}-${Math.random().toString(36).slice(2)}@example.test`;
  await page.goto('/');
  await page.getByRole('button', { name: 'New here? Create a workspace' }).click();
  await page.getByLabel('Workspace name').fill('Controls workspace');
  await page.getByLabel('Your name').fill('Avery Morgan');
  await page.getByLabel('Email address').fill(email);
  await page.getByLabel('Password').fill('BrowserTestPassword123!');
  await page.getByRole('button', { name: 'Create workspace' }).click();
  await page.getByLabel('Password').fill('BrowserTestPassword123!');
  await page.getByRole('button', { name: 'Sign in', exact: true }).click();
  await page.getByRole('button', { name: 'Product', exact: true }).click();
  if (!(await page.locator('#record-editor').evaluate((x: HTMLDialogElement) => x.open)))
    await page.getByRole('button', { name: /^New / }).click();
  await page.getByPlaceholder('Enter a title').fill('At reorder limit');
  await page.getByRole('spinbutton', { name: 'Quantity' }).fill('5');
  await page.getByRole('spinbutton', { name: 'Reorder level' }).fill('5');
  await page.getByRole('button', { name: 'Add record' }).click();
  await page.getByRole('button', { name: 'Alerts & predictions' }).click();
  await expect(page.getByText('At reorder limit', { exact: true })).toBeVisible();
  await page.getByRole('spinbutton', { name: 'Change in units' }).fill('2');
  await page.getByLabel('Reason').selectOption('restock');
  await page.getByRole('button', { name: 'Save movement' }).click();
  await expect(page.getByText('Inventory movement saved.')).toBeVisible();
  await expect(page.getByText('No low stock products.')).toBeVisible();
  await page.getByRole('button', { name: 'Forecast selected product' }).click();
  await expect(
    page.getByText('At least 30 consumption movements across 15 days are required.'),
  ).toBeVisible();
  const releaseWorkspace = Promise.withResolvers<void>();
  await page.route(
    '**/api/workspace',
    async (route) => {
      await releaseWorkspace.promise;
      await route.continue();
    },
    { times: 1 },
  );
  await page.getByRole('button', { name: 'Administration' }).click();
  try {
    await expect(page.getByLabel('Workspace name')).toBeDisabled();
    await expect(page.getByRole('button', { name: 'Save name' })).toBeDisabled();
  } finally {
    releaseWorkspace.resolve();
  }
  await expect(page.getByLabel('Workspace name')).toHaveValue('Controls workspace');
  await page.getByLabel('Workspace name').fill('X');
  await expect(page.getByLabel('Workspace name')).toHaveValue('X');
  await page.getByRole('button', { name: 'Save name' }).click();
  await expect(page.getByText('Workspace name must contain 2 to 160 characters.')).toBeVisible();
  await page.getByLabel('Workspace name').fill('Controls renamed');
  await page.getByRole('button', { name: 'Save name' }).click();
  await page.getByLabel('Member name').fill('Jordan Lee');
  await page.getByLabel('Member email').fill(`member-${Date.now()}@example.test`);
  await page.getByLabel('Initial password').fill('short');
  await page.getByRole('button', { name: 'Add member' }).click();
  await expect(page.getByText('Password must contain at least 12 characters.')).toBeVisible();
  await page.getByLabel('Initial password').fill('MemberPassword123!');
  await page.getByRole('button', { name: 'Add member' }).click();
  await expect(page.getByText('Jordan Lee')).toBeVisible();
  await page.getByRole('button', { name: 'Notifications' }).click();
  await expect(page.getByRole('heading', { name: 'Inbox' })).toBeVisible();
  await page.getByRole('button', { name: 'Refresh' }).click();
  await page.setViewportSize({ width: 390, height: 844 });
  await page.getByRole('button', { name: 'Toggle navigation' }).click();
  await page.getByRole('button', { name: 'Task', exact: true }).click();
  await page.getByRole('button', { name: /^New / }).click();
  await expect(page.getByPlaceholder('Enter a title')).toBeVisible();
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(
    true,
  );
});

test('workflow notification arrives live and can be marked read', async ({ page }) => {
  const email = `signalr-${Date.now()}-${Math.random().toString(36).slice(2)}@example.test`;
  await page.goto('/');
  await page.getByRole('button', { name: 'New here? Create a workspace' }).click();
  await page.getByLabel('Workspace name').fill('Notification workspace');
  await page.getByLabel('Your name').fill('Avery Morgan');
  await page.getByLabel('Email address').fill(email);
  await page.getByLabel('Password').fill('BrowserTestPassword123!');
  await page.getByRole('button', { name: 'Create workspace' }).click();
  await page.getByLabel('Password').fill('BrowserTestPassword123!');
  await page.getByRole('button', { name: 'Sign in', exact: true }).click();
  await expect(page.getByText('Good to see you, Avery.')).toBeVisible();
  const token = await page.evaluate(() => sessionStorage.getItem('ops-token'));
  const headers = { Authorization: `Bearer ${token}` };
  const created = await page.request.post('/api/workflows', {
    headers,
    data: {
      title: 'Stock notification',
      trigger: 'event',
      cron: null,
      timeZone: 'UTC',
      condition: 'low_stock',
      threshold: 10,
      action: 'notify',
      maxRunsPerDay: 5,
    },
  });
  expect(created.status()).toBe(201);
  const workflow = await created.json();
  expect(
    (
      await page.request.post(`/api/workflows/${workflow.id}/enabled?enabled=true`, { headers })
    ).status(),
  ).toBe(200);
  await page.getByRole('button', { name: 'Notifications' }).click();
  await expect(page.getByText('No notifications yet.')).toBeVisible();
  expect(
    (
      await page.request.post('/api/records/product', {
        headers,
        data: { title: 'Low stock signal', quantity: 1 },
      })
    ).status(),
  ).toBe(201);
  await expect(page.getByText('Operational alert')).toBeVisible({ timeout: 10_000 });
  await page.getByRole('button', { name: 'Mark read' }).click();
  await expect(page.getByText('Read', { exact: true })).toBeVisible();
});

test('record paging and search work with persisted rows', async ({ page }) => {
  const email = `paging-${Date.now()}-${Math.random().toString(36).slice(2)}@example.test`;
  await page.goto('/');
  await page.getByRole('button', { name: 'New here? Create a workspace' }).click();
  await page.getByLabel('Workspace name').fill('Paging workspace');
  await page.getByLabel('Your name').fill('Avery Morgan');
  await page.getByLabel('Email address').fill(email);
  await page.getByLabel('Password').fill('BrowserTestPassword123!');
  await page.getByRole('button', { name: 'Create workspace' }).click();
  await page.getByLabel('Password').fill('BrowserTestPassword123!');
  await page.getByRole('button', { name: 'Sign in', exact: true }).click();
  await expect(page.getByText('Good to see you, Avery.')).toBeVisible();
  const token = await page.evaluate(() => sessionStorage.getItem('ops-token'));
  const headers = { Authorization: `Bearer ${token}` };
  for (let index = 0; index < 22; index++) {
    const response = await page.request.post('/api/records/task', {
      headers,
      data: { title: index === 0 ? 'Needle task' : `Paging task ${index}` },
    });
    expect(response.status()).toBe(201);
  }
  await page.getByRole('button', { name: 'Task', exact: true }).click();
  await expect(page.getByText('Needle task')).toHaveCount(0);
  await page.getByRole('button', { name: 'Next' }).click();
  await expect(page.getByText('Needle task')).toBeVisible();
  await page.getByRole('button', { name: 'Previous' }).click();
  await page.getByPlaceholder('Search records').fill('Needle');
  await page.getByRole('button', { name: 'Search', exact: true }).click();
  await expect(page.getByText('Needle task')).toBeVisible();
  await expect(page.getByText('Paging task 21')).toHaveCount(0);
});

test('workspace owner can create records and approve a purchase', async ({ page }) => {
  const email = `browser-${Date.now()}-${Math.random().toString(36).slice(2)}@example.test`;
  await page.goto('/');
  await page.getByRole('button', { name: 'New here? Create a workspace' }).click();
  await page.getByLabel('Workspace name').fill('Harborline Operations');
  await page.getByLabel('Your name').fill('Avery Morgan');
  await page.getByLabel('Email address').fill(email);
  await page.getByLabel('Password').fill('BrowserTestPassword123!');
  await page.getByRole('button', { name: 'Create workspace' }).click();
  await expect(page.getByText('Workspace created. Sign in to continue.')).toBeVisible();
  await page.getByLabel('Password').fill('BrowserTestPassword123!');
  await page.getByRole('button', { name: 'Sign in', exact: true }).click();
  await expect(page.getByText('Good to see you, Avery.')).toBeVisible();

  await page.getByRole('button', { name: 'Department', exact: true }).click();
  if (!(await page.locator('#record-editor').evaluate((x: HTMLDialogElement) => x.open)))
    await page.getByRole('button', { name: /^New / }).click();
  await page.getByPlaceholder('Enter a title').fill('Operations');
  await page.getByLabel('Code').fill('OPS');
  await page.getByRole('button', { name: 'Add record' }).click();
  await expect(page.getByText('Operations', { exact: true })).toBeVisible();
  await expect(page.getByText('Code: OPS')).toBeVisible();
  await page.getByRole('button', { name: 'Employee', exact: true }).click();
  if (!(await page.locator('#record-editor').evaluate((x: HTMLDialogElement) => x.open)))
    await page.getByRole('button', { name: /^New / }).click();
  await page.getByPlaceholder('Enter a title').fill('Jordan Lee');
  await page.getByLabel('Contact email').fill('jordan@example.test');
  await page.getByLabel('Department').selectOption({ label: 'Operations' });
  await page.getByRole('button', { name: 'Add record' }).click();
  await expect(page.getByText('Jordan Lee')).toBeVisible();
  await expect(page.getByText('Email: jordan@example.test')).toBeVisible();
  await expect(page.getByText('department: Operations')).toBeVisible();

  await page.getByRole('button', { name: 'Product', exact: true }).click();
  if (!(await page.locator('#record-editor').evaluate((x: HTMLDialogElement) => x.open)))
    await page.getByRole('button', { name: /^New / }).click();
  await page.getByPlaceholder('Enter a title').fill('Printer paper');
  await page.getByRole('spinbutton', { name: 'Quantity' }).fill('4');
  await page.getByRole('spinbutton', { name: 'Reorder level' }).fill('6');
  await page.getByRole('button', { name: 'Add record' }).click();
  await expect(page.getByText('Printer paper')).toBeVisible();
  await expect(page.getByText('Reorder at 6')).toBeVisible();
  await page.getByRole('button', { name: 'Edit' }).click();
  await expect(page.getByRole('spinbutton', { name: 'Reorder level' })).toHaveValue('6');
  await page.getByRole('spinbutton', { name: 'Reorder level' }).fill('8');
  await expect(page.getByRole('spinbutton', { name: 'Reorder level' })).toHaveValue('8');
  await page.getByRole('button', { name: 'Save changes' }).click();
  await expect(page.getByText('Reorder at 8')).toBeVisible();

  await page.getByRole('button', { name: 'Task', exact: true }).click();
  if (!(await page.locator('#record-editor').evaluate((x: HTMLDialogElement) => x.open)))
    await page.getByRole('button', { name: /^New / }).click();
  await page.getByPlaceholder('Enter a title').fill('Review stock');
  await page.getByRole('button', { name: 'Add record' }).click();
  await page.getByRole('button', { name: 'Edit' }).click();
  await page.locator('select[name="editStatus"]').selectOption('done');
  await page.getByRole('button', { name: 'Save changes' }).click();
  await expect(page.getByText('done', { exact: true })).toBeVisible();

  await page.getByRole('button', { name: 'Purchase', exact: true }).click();
  if (!(await page.locator('#record-editor').evaluate((x: HTMLDialogElement) => x.open)))
    await page.getByRole('button', { name: /^New / }).click();
  await page.getByPlaceholder('Enter a title').fill('Paper restock');
  await page.getByRole('button', { name: 'Add record' }).click();
  await expect(page.getByText('Paper restock')).toBeVisible();
  await page.getByLabel('Filter by status').selectOption('pending');
  await expect(page.getByText('Paper restock')).toBeVisible();
  await page.getByRole('button', { name: 'Approvals' }).click();
  await expect(page.getByText('Paper restock')).toBeVisible();
  await page.getByRole('button', { name: 'Approve' }).click();
  await expect(page.getByText('No requests await approval.')).toBeVisible();

  await page.getByRole('button', { name: 'Reports' }).click();
  await expect(page.getByText('purchase · approved')).toBeVisible();
  const download = page.waitForEvent('download');
  await page.getByRole('button', { name: 'Download Excel' }).click();
  expect((await download).suggestedFilename()).toBe('operations.xlsx');
});

test('mobile navigation remains usable', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto('/');
  await expect(page.getByRole('heading', { name: 'Sign in' })).toBeVisible();
});

test('workspace owner edits a disabled workflow draft', async ({ page }) => {
  const email = `workflow-browser-${Date.now()}-${Math.random().toString(36).slice(2)}@example.test`;
  await page.goto('/');
  await page.getByRole('button', { name: 'New here? Create a workspace' }).click();
  await page.getByLabel('Workspace name').fill('Workflow browser check');
  await page.getByLabel('Your name').fill('Workflow Owner');
  await page.getByLabel('Email address').fill(email);
  await page.getByLabel('Password').fill('BrowserTestPassword123!');
  await page.getByRole('button', { name: 'Create workspace' }).click();
  await expect(page.getByText('Workspace created. Sign in to continue.')).toBeVisible();
  await page.getByLabel('Password').fill('BrowserTestPassword123!');
  await page.getByRole('button', { name: 'Sign in', exact: true }).click();
  await page.getByRole('button', { name: 'Workflows' }).click();
  await page.getByLabel('Workflow name').fill('Original workflow');
  await page.getByRole('button', { name: 'Create draft' }).click();
  await expect(page.getByRole('heading', { name: 'Original workflow' })).toBeVisible();
  await page.getByRole('button', { name: 'Edit' }).click();
  await page.getByLabel('Workflow name').fill('Revised workflow');
  await page.getByRole('button', { name: 'Save draft' }).click();
  await expect(page.getByRole('heading', { name: 'Revised workflow' })).toBeVisible();
  await page.getByRole('button', { name: 'Enable' }).click();
  await expect(page.getByText('Enabled', { exact: false })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Edit' })).toHaveCount(0);
});

test('demo sessions isolate tasks and reject sensitive writes', async ({ browser }) => {
  const first = await browser.newContext();
  const second = await browser.newContext();
  try {
    const firstPage = await first.newPage();
    await firstPage.goto('/');
    await firstPage.getByRole('button', { name: 'Explore a one-hour sample workspace' }).click();
    await expect(firstPage.getByText('Fictional sample data', { exact: false })).toBeVisible();
    await firstPage.getByRole('button', { name: 'Task', exact: true }).click();
    if (!(await firstPage.locator('#record-editor').evaluate((x: HTMLDialogElement) => x.open)))
      await firstPage.getByRole('button', { name: /^New / }).click();
    await firstPage.getByPlaceholder('Enter a title').fill('Private browser demo task');
    await firstPage.getByRole('button', { name: 'Add record' }).click();
    await expect(firstPage.getByText('Private browser demo task')).toBeVisible();
    await firstPage.getByRole('button', { name: 'Purchase', exact: true }).click();
    await expect(firstPage.getByRole('button', { name: 'Add record' })).toHaveCount(0);
    const token = await firstPage.evaluate(() => sessionStorage.getItem('ops-token'));
    const forbidden = await first.request.post('http://localhost:4200/api/records/purchase', {
      headers: { Authorization: `Bearer ${token}` },
      data: { title: 'Forbidden demo purchase', amount: 10, quantity: 1 },
    });
    expect(forbidden.status()).toBe(403);

    const secondPage = await second.newPage();
    await secondPage.goto('/');
    await secondPage.getByRole('button', { name: 'Explore a one-hour sample workspace' }).click();
    await expect(secondPage.getByText('Fictional sample data', { exact: false })).toBeVisible();
    await secondPage.getByRole('button', { name: 'Task', exact: true }).click();
    await expect(secondPage.getByText('Private browser demo task')).toHaveCount(0);
  } finally {
    await first.close();
    await second.close();
  }
});

test('expired access token refreshes before a record write', async ({ page }) => {
  const email = `refresh-${Date.now()}-${Math.random().toString(36).slice(2)}@example.test`;
  await page.goto('/');
  await page.getByRole('button', { name: 'New here? Create a workspace' }).click();
  await page.getByLabel('Workspace name').fill('Refresh Test');
  await page.getByLabel('Your name').fill('Taylor Morgan');
  await page.getByLabel('Email address').fill(email);
  await page.getByLabel('Password').fill('BrowserTestPassword123!');
  await page.getByRole('button', { name: 'Create workspace' }).click();
  await expect(page.getByText('Workspace created. Sign in to continue.')).toBeVisible();
  await page.getByLabel('Password').fill('BrowserTestPassword123!');
  await page.getByRole('button', { name: 'Sign in', exact: true }).click();
  await expect(page.getByText('Good to see you, Taylor.')).toBeVisible();
  await page.evaluate(() => sessionStorage.setItem('ops-token', 'invalid-token'));
  const refreshed = page.waitForResponse((response) =>
    response.url().endsWith('/api/auth/refresh'),
  );
  await page.getByRole('button', { name: 'Reports' }).click();
  expect((await refreshed).status()).toBe(200);
  await expect
    .poll(() => page.evaluate(() => sessionStorage.getItem('ops-token')))
    .not.toBe('invalid-token');
  await page.getByRole('button', { name: 'Task', exact: true }).click();
  if (!(await page.locator('#record-editor').evaluate((x: HTMLDialogElement) => x.open)))
    await page.getByRole('button', { name: /^New / }).click();
  await page.getByPlaceholder('Enter a title').fill('Refreshed session task');
  await page.getByRole('button', { name: 'Add record' }).click();
  await expect(page.getByText('Refreshed session task')).toBeVisible();
});
