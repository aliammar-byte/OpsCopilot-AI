import { performance } from 'node:perf_hooks';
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
const rows = Array.from({length: 200}, (_, index) => ({ kind: 'task', externalId: `benchmark-${index}`, data: {title: `Synthetic task ${index}`, priority: 'normal'} }));
async function run() {
  const start = performance.now();
  for (let offset = 0; offset < rows.length; offset += 50) {
    const result = await request('/api/imports/execute', {version: 1, rows: rows.slice(offset, offset + 50)}, accessToken);
    if (result.results.some(row => row.status >= 400)) throw new Error('A benchmark row failed.');
  }
  return Math.round(performance.now() - start);
}
const createMs = await run();
const replayMs = await run();
const records = await request('/api/records/task', null, accessToken);
if (records.total !== 200) throw new Error(`Unexpected record count: ${records.total}`);
console.log(JSON.stringify({rows: 200, batchSize: 50, createMs, replayMs, persistedRecords: records.total, conditions: 'Local Docker API and SQL Server; sequential HTTP; warm API; synthetic tasks; workflow lookup included'}, null, 2));
