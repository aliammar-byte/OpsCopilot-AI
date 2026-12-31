import { expect, test } from '@playwright/test';

for (const mobile of [false, true]) {
  test(`bulk CSV import and replay ${mobile ? 'mobile' : 'desktop'}`, async ({ page }) => {
    if (mobile) await page.setViewportSize({ width: 390, height: 844 });
    const email = `import-browser-${Date.now()}-${Math.random().toString(36).slice(2)}@example.test`;
    await page.goto('/');
    await page.getByRole('button', { name: 'New here? Create a workspace' }).click();
    await page.getByLabel('Workspace name').fill('Import workspace');
    await page.getByLabel('Your name').fill('Import Owner');
    await page.getByLabel('Email address').fill(email);
    await page.getByLabel('Password').fill('BrowserTestPassword123!');
    await page.getByRole('button', { name: 'Create workspace' }).click();
    await expect(page.getByText('Workspace created. Sign in to continue.')).toBeVisible();
    await page.getByLabel('Password').fill('BrowserTestPassword123!');
    await page.getByRole('button', { name: 'Sign in', exact: true }).click();
    await expect(page.getByText('Good to see you, Import.')).toBeVisible();
    if (mobile) await page.getByRole('button', { name: 'Toggle navigation' }).click();
    await page.getByRole('button', { name: 'Task', exact: true }).click();
    const center = page.locator('app-import-center');
    await expect(center.getByRole('heading', { name: 'Import task data' })).toBeVisible();
    await expect(center.getByRole('button', { name: 'Workspace JSON template' })).toHaveCount(0);
    await expect(center.getByRole('link', { name: 'Download large CSV sample' })).toHaveAttribute(
      'href',
      '/import-samples/v1/task.csv',
    );
    const downloadPromise = page.waitForEvent('download');
    await center.getByRole('button', { name: 'Download CSV template', exact: true }).click();
    expect((await downloadPromise).suggestedFilename()).toBe('opscopilot-task-v1.csv');
    await center.getByLabel('Choose file').setInputFiles({
      name: 'tasks.csv',
      mimeType: 'text/csv',
      buffer: Buffer.from(
        'version,kind,externalId,title\n1,task,test-1,Imported task\n1,task,test-2,Second task\n1,task,test-3,',
      ),
    });
    await expect(center.getByText('3 rows loaded.', { exact: false })).toBeVisible();
    await center.getByRole('button', { name: 'Import valid rows' }).click();
    await expect(center.getByText('2 rows processed. 0 failed.', { exact: false })).toBeVisible();
    await center.getByRole('button', { name: 'Import valid rows' }).click();
    await expect(center.getByText('2 rows processed. 0 failed.', { exact: false })).toBeVisible();
    const records = await page.request.get('/api/records/task', {
      headers: {
        Authorization: `Bearer ${await page.evaluate(() => sessionStorage.getItem('ops-token'))}`,
      },
    });
    expect((await records.json()).total).toBe(2);
    const failedDownload = page.waitForEvent('download');
    await center.getByRole('button', { name: 'Download failed rows JSON' }).click();
    expect((await failedDownload).suggestedFilename()).toBe('failed-import-rows-v1.json');
    await center.getByLabel('Choose file').setInputFiles({
      name: 'corrected.json',
      mimeType: 'application/json',
      buffer: Buffer.from(
        JSON.stringify({
          version: 1,
          rows: [{ kind: 'task', externalId: 'test-3', data: { title: 'Corrected task' } }],
        }),
      ),
    });
    await expect(center.getByText('1 rows loaded.', { exact: false })).toBeVisible();
    await center.getByRole('button', { name: 'Import valid rows' }).click();
    await expect(center.getByText('1 rows processed. 0 failed.', { exact: false })).toBeVisible();

    expect(
      await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth),
    ).toBeTruthy();
    if (mobile) await page.getByRole('button', { name: 'Toggle navigation' }).click();
    await page.getByRole('button', { name: 'Workspace import', exact: true }).click();
    await expect(
      page.getByRole('heading', { name: 'Workspace import', exact: true }),
    ).toBeVisible();
    const workspace = page.locator('app-import-center');
    await expect(workspace.getByRole('heading', { name: 'Import workspace data' })).toBeVisible();
    await expect(
      workspace.getByRole('link', { name: 'Download large JSON sample' }),
    ).toHaveAttribute('href', '/import-samples/v1/workspace.json');
    const sample = await page.request.get('/import-samples/v1/workspace.json');
    expect(sample.ok()).toBeTruthy();
    expect((await sample.json()).rows).toHaveLength(1000);
    if (mobile) await page.getByRole('button', { name: 'Toggle navigation' }).click();
    await page.getByRole('button', { name: 'Department', exact: true }).click();
    await expect(
      page.locator('app-import-center').getByRole('heading', { name: 'Import department data' }),
    ).toBeVisible();
    await expect(
      page.locator('app-import-center').getByText('1 rows loaded.', { exact: false }),
    ).toHaveCount(0);
  });
}
