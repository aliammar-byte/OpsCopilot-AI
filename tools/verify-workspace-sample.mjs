import { readFile } from 'node:fs/promises';
import { performance } from 'node:perf_hooks';
const base = 'http://localhost:5050';
const envelope = JSON.parse(await readFile(new URL('../frontend/public/import-samples/v1/workspace.json', import.meta.url), 'utf8'));
const email = `workspace-sample-${Date.now()}@example.test`;
const password = 'LocalWorkspaceSample123!';
async function call(path, body, token) {
 const response = await fetch(`${base}${path}`, {method: body ? 'POST' : 'GET', headers: {'Content-Type':'application/json', ...(token ? {Authorization:`Bearer ${token}`} : {})}, ...(body ? {body:JSON.stringify(body)} : {})});
 if (!response.ok) throw new Error(`HTTP ${response.status} at ${path}`);
 return response.json();
}
await call('/api/auth/register',{workspaceName:'Fictional workspace sample verification', name:'Sample Verification Owner',email,password});
const {accessToken} = await call('/api/auth/login',{email,password});
const start = performance.now();
for (let offset=0; offset<envelope.rows.length; offset+=50) {
 const result = await call('/api/imports/execute?kind=workspace',{version:1,rows:envelope.rows.slice(offset,offset+50)},accessToken);
 for(const row of result.results) if(row.status!==201) throw new Error(`Row ${row.externalId}: ${row.status} ${JSON.stringify(row.detail)}`);
}
const elapsedMs = Math.round(performance.now()-start);
const replay = await call('/api/imports/execute?kind=workspace',{version:1,rows:envelope.rows.slice(0,50)},accessToken);
if(replay.results.some(row=>row.status!==200)) throw new Error('Replay failed');
const counts={};
for(const kind of new Set(envelope.rows.map(row=>row.kind))) {
 const page=await call(`/api/records/${kind}`,null,accessToken); counts[kind]=page.total;
 if(page.total!==envelope.rows.filter(row=>row.kind===kind).length) throw new Error(`Wrong ${kind} count`);
 if(['purchase','expense','leave'].includes(kind) && page.items.some(row=>row.status!=='pending')) throw new Error('Approval bypass detected');
}
console.log(JSON.stringify({rows:1000,elapsedMs,counts,totalAfterReplay:Object.values(counts).reduce((a,b)=>a+b,0),approvalStates:'pending',environment:'Local Docker API and SQL Server; synthetic isolated workspace'},null,2));
