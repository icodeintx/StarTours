import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { createRequire } from 'node:module';

const require = createRequire(import.meta.url);
const ts = require('../src/StarTours.Client/node_modules/typescript');
const source = readFileSync(new URL('../src/StarTours.Client/src/live-reconciliation.ts', import.meta.url), 'utf8');
const compiled = ts.transpileModule(source, { compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.ESNext } });
const { LiveReconciliation } = await import('data:text/javascript;base64,' + Buffer.from(compiled.outputText).toString('base64'));

test('deferred updates coalesce and reconnect intent survives a busy mutation', async () => {
  const queue = new LiveReconciliation(), calls = [];
  queue.request(); queue.request(true); queue.request();
  await queue.drain(true, async flag => calls.push(flag));
  assert.deepEqual(calls, []);
  await queue.drain(false, async flag => calls.push(flag));
  await queue.drain(false, async flag => calls.push(flag));
  assert.deepEqual(calls, [true]);
});

test('no overlapping reconciliation and hints received during a read remain queued', async () => {
  const queue = new LiveReconciliation(); let release, count = 0;
  queue.request();
  const first = queue.drain(false, async () => { count++; await new Promise(resolve => release = resolve); });
  queue.request(); await queue.drain(false, async () => count++);
  assert.equal(count, 1); release(); await first;
  await queue.drain(false, async () => count++); assert.equal(count, 2);
});

test('failed reads can retry, but switching pilot drops the old pending work', async () => {
  const queue = new LiveReconciliation(); let count = 0;
  queue.request(true);
  await assert.rejects(queue.drain(false, async () => { throw Error('offline'); }));
  await queue.drain(false, async reconnect => { assert.equal(reconnect, true); count++; });
  queue.request(); queue.reset();
  await queue.drain(false, async () => count++); assert.equal(count, 1);
});

test('failure from an old pilot cannot requeue work after reset', async () => {
  const queue = new LiveReconciliation(); let reject, count = 0;
  queue.request();
  const running = queue.drain(false, async () => new Promise((_, fail) => reject = fail));
  queue.reset(); reject(Error('old session')); await assert.rejects(running);
  await queue.drain(false, async () => count++); assert.equal(count, 0);
});
