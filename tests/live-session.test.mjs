import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { createRequire } from 'node:module';

const require = createRequire(import.meta.url);
const ts = require('../src/StarTours.Client/node_modules/typescript');
function moduleUrl(name, replacements = {}) {
  let source = readFileSync(new URL('../src/StarTours.Client/src/' + name + '.ts', import.meta.url), 'utf8');
  for (const [from, to] of Object.entries(replacements)) source = source.replace(from, to);
  const compiled = ts.transpileModule(source, { compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.ESNext } });
  return 'data:text/javascript;base64,' + Buffer.from(compiled.outputText).toString('base64');
}
const queueUrl = moduleUrl('live-reconciliation');
const { LiveSession } = await import(moduleUrl('live-session', { "'./live-reconciliation'": JSON.stringify(queueUrl) }));

class FakeHub {
  state = 'Disconnected'; starts = 0; stops = 0; calls = []; callbacks = {};
  async start() { this.starts++; this.state = 'Connected'; }
  async stop() { this.stops++; this.state = 'Disconnected'; this.callbacks.close?.(); }
  async invoke(method, pilotId, gameId) { this.calls.push([method, pilotId, gameId]); return { gameId, sector: 1, pilots: ['Captain', 'Guest'] }; }
  on(method, callback) { this.callbacks[method] = callback; }
  onclose(callback) { this.callbacks.close = callback; }
  onreconnecting(callback) { this.callbacks.reconnecting = callback; }
  onreconnected(callback) { this.callbacks.reconnected = callback; }
}
function fixture(configure = () => {}) {
  let now = 100, busy = false, pilot = 'pilot-1';
  const links = [], reads = [], statuses = [], presence = []; let interrupted = 0;
  const hooks = {
    busy: () => busy, validate: async () => pilot,
    refresh: async reconnected => { reads.push(reconnected); },
    interrupted: () => interrupted++, status: value => statuses.push(value), presence: value => presence.push(value)
  };
  const live = new LiveSession(() => { const hub = new FakeHub(); configure(hub); links.push(hub); return hub; }, hooks, () => now);
  const identity = { pilotId: pilot, gameId: 'game-1', sector: 1 };
  return { live, hooks, links, reads, statuses, presence, identity,
    tick: (value = identity) => live.tick(value), advance: value => now += value,
    busy: value => busy = value, pilot: value => pilot = value, interrupted: () => interrupted };
}

test('authenticated start watches the bound game, reconciles and displays local presence', async () => {
  const f = fixture(); await f.tick();
  assert.deepEqual(f.links[0].calls, [['Watch', 'pilot-1', 'game-1']]);
  assert.deepEqual(f.reads, [true]); assert.equal(f.statuses.at(-1), 'Live');
  assert.deepEqual(f.presence.at(-1).pilots, ['Captain', 'Guest']);
  assert.equal(f.links[0].starts, 1); f.live.stop();
});

test('foreign game hints are ignored and local market hints coalesce behind a command', async () => {
  const f = fixture(); await f.tick(); f.reads.length = 0;
  const changed = f.links[0].callbacks.Changed;
  changed({ gameId: 'another-game', kind: 'market' }); await f.tick(); assert.deepEqual(f.reads, []);
  f.busy(true);
  changed({ gameId: 'game-1', kind: 'market' }); changed({ gameId: 'game-1', kind: 'pilot' });
  await f.tick(); assert.deepEqual(f.reads, []);
  f.busy(false); await f.tick(); assert.deepEqual(f.reads, [false]); f.live.stop();
});

test('reconnect stops travel immediately and defers authoritative refresh until a command finishes', async () => {
  const f = fixture(); await f.tick(); f.reads.length = 0; f.busy(true);
  const hub = f.links[0]; hub.state = 'Reconnecting'; hub.callbacks.reconnecting();
  assert.equal(f.interrupted(), 1); assert.equal(f.presence.at(-1), null);
  hub.state = 'Connected'; hub.callbacks.reconnected(); await f.tick();
  assert.deepEqual(f.reads, []); assert.equal(f.statuses.at(-1), 'Syncing');
  f.busy(false); await f.tick();
  assert.deepEqual(f.reads, [true]); assert.equal(f.statuses.at(-1), 'Live');
  assert.ok(hub.calls.every(call => call[0] === 'Watch')); f.live.stop();
});

test('heartbeat revalidates the HTTP session while auto-navigation is busy', async () => {
  const f = fixture(); await f.tick(); f.busy(true); f.advance(15_000); f.pilot(null);
  await f.tick(); assert.equal(f.links[0].stops, 1); assert.equal(f.statuses.at(-1), 'Offline');
  assert.equal(f.links[0].calls.length, 1); f.live.stop();
});

test('pilot switches stop the old hub and ignore all its late callbacks', async () => {
  const f = fixture(); await f.tick(); const old = f.links[0];
  f.pilot('pilot-2'); await f.tick({ ...f.identity, pilotId: 'pilot-2' });
  assert.equal(old.stops, 1); const readCount = f.reads.length, interrupted = f.interrupted();
  old.callbacks.Changed({ gameId: 'game-1', kind: 'pilot' }); old.callbacks.reconnecting(); old.callbacks.reconnected(); old.callbacks.close();
  await f.tick({ ...f.identity, pilotId: 'pilot-2' });
  assert.equal(f.reads.length, readCount); assert.equal(f.interrupted(), interrupted);
  assert.equal(f.links[1].calls[0][1], 'pilot-2'); f.live.stop();
});

test('failed initial connection retries after backoff while HTTP reconciliation stays available', async () => {
  const f = fixture(); let first = true;
  const originalValidate = f.hooks.validate;
  f.hooks.validate = async () => {
    if (first) { first = false; throw Error('connection unavailable'); }
    return originalValidate();
  };
  await f.tick(); assert.deepEqual(f.reads, [true]); assert.equal(f.statuses.at(-1), 'Reconnecting');
  await f.tick(); assert.equal(f.links.length, 0);
  f.advance(5000); await f.tick(); assert.equal(f.links.length, 1); assert.equal(f.statuses.at(-1), 'Live'); f.live.stop();
});

test('a failed hub start is retired and retried with a fresh connection', async () => {
  let first = true;
  const f = fixture(hub => {
    if (first) { first = false; hub.start = async () => { throw Error('hub unavailable'); }; }
  });
  await f.tick(); assert.equal(f.links[0].stops, 1); assert.deepEqual(f.reads, [true]);
  await f.tick(); assert.equal(f.links.length, 1);
  f.advance(5000); await f.tick();
  assert.equal(f.links.length, 2); assert.equal(f.statuses.at(-1), 'Live'); f.live.stop();
});

test('reset rejection reconciles the new game and discards the old subscription', async () => {
  const f = fixture(); await f.tick(); const old = f.links[0];
  old.invoke = async () => { throw Error('game_changed'); };
  f.advance(15_000); await f.tick(); assert.equal(old.stops, 1);
  await f.tick({ ...f.identity, gameId: 'game-2' });
  assert.deepEqual(f.links[1].calls[0], ['Watch', 'pilot-1', 'game-2']); f.live.stop();
});

test('moving sectors wakes presence without rebuilding the authenticated connection', async () => {
  const f = fixture(); await f.tick(); const hub = f.links[0];
  hub.invoke = async () => ({ gameId: 'game-1', sector: 2, pilots: ['Captain'] });
  await f.tick({ ...f.identity, sector: 2 });
  assert.equal(f.links.length, 1); assert.equal(f.presence.at(-1).sector, 2); f.live.stop();
});

test('a connection that finishes starting after logout never watches or refreshes', async () => {
  let release;
  const f = fixture(hub => { hub.start = async () => new Promise(resolve => release = resolve); });
  const running = f.tick();
  while (!release) await new Promise(resolve => setImmediate(resolve));
  f.live.stop(); release(); await running;
  assert.deepEqual(f.links[0].calls, []); assert.deepEqual(f.reads, []);
});
