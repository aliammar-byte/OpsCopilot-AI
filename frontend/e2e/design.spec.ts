import { expect, test, type Page } from '@playwright/test';

const sample = {
  id: 'fixture-product',
  title: 'Office supplies',
  description: 'Reorder when needed.',
  quantity: 6,
  reorderLevel: 10,
  status: 'active',
};
const views = [
  'Overview',
  'Employee',
  'Department',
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

async function mockWorkspace(page: Page, demo = false) {
  await page.route('**/api/**', async (route) => {
    const path = new URL(route.request().url()).pathname;
    let body: unknown = [];
    if (path === '/api/auth/login' || path === '/api/demo/start') {
      body = {
        accessToken: 'ui-fixture-token',
        name: 'Avery Morgan',
        role: demo ? 'demo' : 'admin',
      };
      if (demo) await new Promise((resolve) => setTimeout(resolve, 500));
    } else if (path === '/api/dashboard') {
      body = { employees: 12, pendingApprovals: 3, openTasks: 8, lowStock: 2 };
    } else if (path.startsWith('/api/records/')) {
      body = {
        items: path.endsWith('/product') ? [sample] : [],
        total: path.endsWith('/product') ? 1 : 0,
      };
    } else if (path === '/api/ai/conversations') {
      body = [{ id: 'chat', title: 'Inventory review' }];
    } else if (path === '/api/ai/conversations/chat') {
      body = [
        { id: 'user', role: 'user', content: 'Which items need replenishment?' },
        {
          id: 'assistant',
          role: 'assistant',
          content: 'Office supplies are below the reorder threshold.',
        },
      ];
    } else if (path === '/api/ai/ask') {
      body = { conversationId: 'chat', answer: 'Check the reorder threshold.' };
    } else if (path === '/api/workspace') {
      body = { id: 'fixture', name: 'Sample operations' };
    } else if (path === '/api/analytics/alerts') {
      body = { lowStock: [sample], overdueApprovals: [] };
    } else if (path === '/api/analytics/expenses/anomalies') {
      body = { available: false, reason: 'Not enough data.' };
    } else if (path === '/api/reports/summary') {
      body = { counts: [{ kind: 'product', status: 'active', count: 2, totalAmount: 0 }] };
    }
    await route.fulfill({ json: body });
  });
  await page.route('**/hubs/**', (route) => route.abort());
}

async function expectNoOverflow(page: Page, context: string) {
  expect(
    await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth),
    context,
  ).toBe(true);
}
async function contrast(page: Page, selector: string) {
  return page
    .locator(selector)
    .first()
    .evaluate((el) => {
      const style = getComputedStyle(el);
      const parse = (value: string) =>
        value
          .match(/[\d.]+/g)!
          .slice(0, 3)
          .map(Number);
      const lum = (rgb: number[]) =>
        rgb
          .map((x) => x / 255)
          .map((v) => (v <= 0.04045 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4))
          .reduce((sum, v, i) => sum + v * [0.2126, 0.7152, 0.0722][i], 0);
      const fg = lum(parse(style.color)),
        bg = lum(parse(style.backgroundColor));
      return (Math.max(fg, bg) + 0.05) / (Math.min(fg, bg) + 0.05);
    });
}

test('redesigned workspace is responsive and theme persists across all modules (fixture API)', async ({
  page,
}) => {
  await mockWorkspace(page);
  await page.goto('/');
  await expect(page.getByRole('heading', { name: 'Sign in' })).toBeVisible();
  await page.getByLabel('Email address').fill('fixture@example.test');
  await page.getByLabel('Password').fill('FixturePassword123!');
  await page.getByRole('button', { name: 'Sign in', exact: true }).click();
  await expect(page.getByText('Good to see you, Avery.')).toBeVisible();
  await expect(page.locator('.stat strong')).toHaveText(['12', '3', '8', '2']);
  for (const dark of [false, true]) {
    if (dark) await page.getByRole('button', { name: 'Use dark theme' }).click();
    for (const size of [
      { width: 1440, height: 900 },
      { width: 390, height: 844 },
    ]) {
      await page.setViewportSize(size);
      for (const name of views) {
        if (size.width < 861) await page.getByRole('button', { name: 'Toggle navigation' }).click();
        await page
          .getByRole('navigation', { name: 'Main navigation' })
          .getByRole('button', { name, exact: true })
          .click();
        await expect(page.getByRole('main').getByRole('heading', { level: 1 })).toBeVisible();
        await expectNoOverflow(page, `${name}, ${size.width}px, ${dark ? 'dark' : 'light'}`);
      }
    }
  }
  await page.setViewportSize({ width: 1440, height: 900 });
  await page
    .getByRole('navigation')
    .getByRole('button', { name: 'AI Copilot', exact: true })
    .click();
  await page.getByRole('button', { name: 'Inventory review' }).click();
  await expect(page.getByText('Office supplies are below the reorder threshold.')).toBeVisible();
  expect(await contrast(page, '.chat-message.user .message-bubble')).toBeGreaterThanOrEqual(4.5);
  expect(await contrast(page, '.chat-message:not(.user) .message-bubble')).toBeGreaterThanOrEqual(
    4.5,
  );
  expect(await contrast(page, '.conversation-history button')).toBeGreaterThanOrEqual(4.5);
  expect(await contrast(page, '.theme')).toBeGreaterThanOrEqual(4.5);
  await page.getByRole('button', { name: 'Use light theme' }).click();
  expect(await contrast(page, '.chat-message.user .message-bubble')).toBeGreaterThanOrEqual(4.5);
  expect(await contrast(page, '.chat-message:not(.user) .message-bubble')).toBeGreaterThanOrEqual(
    4.5,
  );
  expect(await contrast(page, '.conversation-history button')).toBeGreaterThanOrEqual(4.5);
  expect(await contrast(page, '.theme')).toBeGreaterThanOrEqual(4.5);
  await page.getByRole('button', { name: 'Use dark theme' }).click();
  await page.reload();
  await expect(page.getByRole('button', { name: 'Use light theme' })).toBeVisible();
  await page.getByRole('button', { name: 'Sign out', exact: true }).click();
  await expect(page.getByRole('heading', { name: 'Sign in' })).toBeVisible();
});

test('demo start shows feedback and enters restricted workspace (fixture API)', async ({
  page,
}) => {
  await mockWorkspace(page, true);
  await page.goto('/');
  await page.getByRole('button', { name: 'Explore a one-hour sample workspace' }).click();
  await expect(page.getByText('Preparing your sample workspace…')).toBeDisabled();
  await expect(
    page.getByText('The free hosted service may take a moment to wake up.', { exact: false }),
  ).toBeVisible();
  await expect(page.getByText('Good to see you, Avery.')).toBeVisible();
  await expect(
    page.getByRole('navigation').getByRole('button', { name: 'Administration' }),
  ).toHaveCount(0);
  await expect(
    page.getByRole('navigation').getByRole('button', { name: 'Approvals', exact: true }),
  ).toHaveCount(0);
  await page.getByRole('navigation').getByRole('button', { name: 'Product', exact: true }).click();
  await expect(page.getByRole('button', { name: 'Add record' })).toHaveCount(0);
  await page.getByRole('navigation').getByRole('button', { name: 'Task', exact: true }).click();
  await page.getByRole('button', { name: 'New task' }).click();
  await expect(page.getByRole('button', { name: 'Add record' })).toBeVisible();
});
