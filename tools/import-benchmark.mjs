import { performance } from 'node:perf_hooks';
import { readFile } from 'node:fs/promises';
const base = 'http://localhost:5050';
const email = `import-perf-${Date.now()}@example.test`;
const password = 'LocalImportBenchmark123!';
async function request(path, body, token) {
  const response = await fetch(`${base}${path}`, { method: body ? 'POST' : 'GET', headers: { 'Content-Type': 'application/json', ...(token ? { Authorization: `Bearer ${token}` } : {}) }, ...(body ? { body: JSON.stringify(body) } : {}) });
  if (!response.ok) throw new Error(`${path}: HTTP ${response.status}`);
  return response.json();
}
await request('/api/auth/register', { workspaceName: 'Synthetic import benchmark', name: 'Benchmark Owner', email, password });
const { accessToken } = await request('/api/auth/login', {email, password});
const { rows } = JSON.parse(await readFile(new URL('./import-samples/v1/workspace.json', import.meta.url), 'utf8'));
const preview = await request('/api/imports/preview/json', { version: 1, rows }, accessToken);
if (preview.rows.length !== 1000 || preview.rows.some(row => row.error)) throw new Error('Workspace preview failed.');
const order = kind => ['department', 'supplier'].includes(kind) ? 0 : ['employee', 'product'].includes(kind) ? 1 : 2;
rows.sort((a, b) => order(a.kind) - order(b.kind));
async function run(expectedStatus) {
  const start = performance.now();
  for (let offset = 0; offset < rows.length; offset += 50) {
    const result = await request('/api/imports/execute', {version: 1, rows: rows.slice(offset, offset + 50)}, accessToken);
    if (result.interrupted || result.results.length !== Math.min(50, rows.length - offset) || result.results.some(row => row.status !== expectedStatus)) throw new Error('A benchmark batch failed or was incomplete.');
  }
  return Math.round(performance.now() - start);
}
const createMs = await run(201);
const replayMs = await run(200);
let persistedRecords = 0;
for (const kind of new Set(rows.map(row => row.kind))) {
  const records = await request(`/api/records/${kind}`, null, accessToken);
  if (records.total !== rows.filter(row => row.kind === kind).length) throw new Error(`Unexpected ${kind} count`);
  if (['purchase', 'expense', 'leave'].includes(kind) && records.items.some(row => row.status !== 'pending')) throw new Error('Approval state was bypassed');
  persistedRecords += records.total;
}
console.log(JSON.stringify({rows: rows.length, batchSize: 50, createMs, replayMs, persistedRecords, conditions: 'Local Docker API and SQL Server; sequential HTTP; warm API; ten linked synthetic modules; approvals and workflow lookup included'}, null, 2));
