import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { createRequire } from 'node:module';

const require = createRequire(import.meta.url);
const ts = require('../src/StarTours.Client/node_modules/typescript');
const source = readFileSync(new URL('../src/StarTours.Client/src/session-request.ts', import.meta.url), 'utf8');
const compiled = ts.transpileModule(source, { compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.ESNext } });
const { sessionRequest } = await import('data:text/javascript;base64,' + Buffer.from(compiled.outputText).toString('base64'));
const expired = () => Response.json({ code: 'session_expired' }, { status: 400 });

test('an expired login form renews its token before retrying the same credentials once', async () => {
  let token = 'old'; const calls = [];
  const body = JSON.stringify({ username: 'Captain', password: 'example password' });
  const response = await sessionRequest(async () => {
    calls.push({ token, body }); return token === 'old' ? expired() : Response.json({ account: { id: 'pilot-1' } });
  }, async () => { token = 'fresh'; });
  assert.equal(response.status, 200); assert.equal(calls.length, 2);
  assert.equal(calls[1].token, 'fresh'); assert.equal(calls[0].body, calls[1].body);
});

test('a second rejected token is returned without an infinite login loop', async () => {
  let sends = 0, renews = 0;
  const response = await sessionRequest(async () => { sends++; return expired(); }, async () => { renews++; });
  assert.equal(sends, 2); assert.equal(renews, 1); assert.equal(response.status, 400);
  assert.equal((await response.json()).code, 'session_expired');
});

test('incorrect passwords, other errors, and successful requests are never retried', async () => {
  for (const status of [200, 400, 401, 403, 409, 429, 500]) {
    let sends = 0, renews = 0;
    const response = await sessionRequest(async () => { sends++; return Response.json({ code: 'login_failed' }, { status }); }, async () => { renews++; });
    assert.equal(sends, 1); assert.equal(renews, 0); assert.equal(response.status, status);
    assert.equal((await response.json()).code, 'login_failed');
  }
});

test('an uncertain network outcome never retries a mutation', async () => {
  let sends = 0, renews = 0;
  await assert.rejects(sessionRequest(async () => { sends++; throw Error('network timeout'); }, async () => { renews++; }));
  assert.equal(sends, 1); assert.equal(renews, 0);
});

test('failed renewal and a pilot switch cannot resend the original mutation', async () => {
  let sends = 0;
  await assert.rejects(sessionRequest(async () => { sends++; return expired(); }, async () => { throw Error('session unavailable'); }));
  assert.equal(sends, 1);
  let pilot = 'pilot-1'; sends = 0;
  await assert.rejects(sessionRequest(async () => {
    if (pilot !== 'pilot-1') throw Error('pilot_changed');
    sends++; return expired();
  }, async () => { pilot = 'pilot-2'; }));
  assert.equal(sends, 1);
});
