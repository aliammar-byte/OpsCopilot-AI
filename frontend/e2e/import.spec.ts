import { expect, test } from '@playwright/test';

for (const mobile of [false, true]) {
  test(`bulk CSV import and replay ${mobile ? 'mobile' : 'desktop'}`, async ({ page }) => {
    if (mobile) {
      await page.setViewportSize({ width: 390, height: 844 });
      await page.emulateMedia({ reducedMotion: 'reduce' });
    }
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
    await expect(center.getByRole('link', { name: /sample/i })).toHaveCount(0);
    const downloadPromise = page.waitForEvent('download');
    await center.getByRole('button', { name: 'Download CSV template', exact: true }).click();
    expect((await downloadPromise).suggestedFilename()).toBe('opscopilot-task-v1.csv');
    const releasePreview = Promise.withResolvers<void>();
    await page.route(
      '**/api/imports/preview/csv?kind=task',
      async (route) => {
        await releasePreview.promise;
        await route.continue();
      },
      { times: 1 },
    );
    await center.getByLabel('Choose file').setInputFiles({
      name: 'tasks.csv',
      mimeType: 'text/csv',
      buffer: Buffer.from(
        'version,kind,externalId,title\n1,task,test-1,Imported task\n1,task,test-2,Second task\n1,task,test-3,',
      ),
    });
    try {
      await expect(center.getByRole('status').filter({ hasText: 'Validating file' })).toBeVisible();
      await expect(center.locator('.import-spinner')).toHaveCSS(
        'animation-name',
        mobile ? 'none' : /import-spin/,
      );
    } finally {
      releasePreview.resolve();
    }
    await expect(center.getByText('3 rows loaded.', { exact: false })).toBeVisible();
    const releaseBatch = Promise.withResolvers<void>();
    await page.route(
      '**/api/imports/execute?kind=task',
      async (route) => {
        await releaseBatch.promise;
        const batch = route.request().postDataJSON();
        const response = await route.fetch({
          postData: { ...batch, rows: batch.rows.slice(0, 1) },
        });
        await route.fulfill({ response, json: { ...(await response.json()), interrupted: true } });
      },
      { times: 1 },
    );
    await center.getByRole('button', { name: 'Import valid rows' }).click();
    try {
      await expect(
        center.getByRole('status').filter({ hasText: '0 of 2 rows processed' }),
      ).toBeVisible();
      const progress = center.getByRole('progressbar', { name: 'Import progress' });
      await expect(progress).toHaveAttribute('max', '2');
      await expect(progress).toHaveAttribute('value', '0');
      await expect(center.getByRole('button', { name: 'Stop after current batch' })).toBeEnabled();
    } finally {
      releaseBatch.resolve();
    }
    await expect(center.getByRole('alert')).toContainText('server time limit');
    await expect(
      center.getByText('1 rows processed. 1 created, 0 skipped, 0 failed.', { exact: false }),
    ).toBeVisible();
    await expect(center.getByText('1 rows await confirmation.', { exact: false })).toBeVisible();
    await center.getByRole('button', { name: 'Import valid rows' }).click();
    await expect(
      center.getByText('2 rows processed. 2 created, 0 skipped, 0 failed.', { exact: false }),
    ).toBeVisible();
    const records = await page.request.get('/api/records/task', {
      headers: {
        Authorization: `Bearer ${await page.evaluate(() => sessionStorage.getItem('ops-token'))}`,
      },
    });
    expect((await records.json()).total).toBe(2);
    await center.getByRole('button', { name: 'Import valid rows' }).click();
    await expect(
      center.getByText('2 rows processed. 0 created, 2 skipped, 0 failed.', { exact: false }),
    ).toBeVisible();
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
    await expect(
      center.getByText('1 rows processed. 1 created, 0 skipped, 0 failed.', { exact: false }),
    ).toBeVisible();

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
    await expect(workspace.getByRole('link', { name: /sample/i })).toHaveCount(0);
    await expect(workspace.getByRole('button', { name: 'Download JSON template' })).toBeVisible();
    const longSource = 'workspace-' + 'x'.repeat(80);
    await workspace.getByLabel('Choose file').setInputFiles({
      name: 'workspace.json',
      mimeType: 'application/json',
      buffer: Buffer.from(
        JSON.stringify({
          version: 1,
          rows: Array.from({ length: 1000 }, (_, i) => ({
            kind: 'department',
            externalId: `${longSource}-${i}`,
            data: { title: `Department ${i} ${'long title '.repeat(12)}` },
          })),
        }),
      ),
    });
    await expect(
      workspace.getByText('1000 rows loaded. 0 rows need correction.', { exact: false }),
    ).toBeVisible();
    const preview = workspace.getByRole('region', { name: 'Import preview' });
    await expect(preview.locator('tbody tr')).toHaveCount(20);
    expect(
      await preview
        .locator('tbody tr')
        .first()
        .locator('td')
        .evaluateAll((cells) =>
          cells.every((cell) => {
            const range = document.createRange();
            range.selectNodeContents(cell);
            const text = range.getBoundingClientRect();
            const box = cell.getBoundingClientRect();
            return text.left >= box.left && text.right <= box.right;
          }),
        ),
    ).toBeTruthy();
    expect(
      await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth),
    ).toBeTruthy();
    if (mobile) {
      await preview.focus();
      await page.keyboard.press('ArrowRight');
      await expect.poll(() => preview.evaluate((el) => el.scrollLeft)).toBeGreaterThan(0);
    }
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
