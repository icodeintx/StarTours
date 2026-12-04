import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { createRequire } from 'node:module';

const require = createRequire(import.meta.url);
const ts = require('../src/StarTours.Client/node_modules/typescript');
const source = readFileSync(new URL('../src/StarTours.Client/src/auto-navigation.ts', import.meta.url), 'utf8');
const compiled = ts.transpileModule(source, { compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.ESNext } });
const { travelRoute } = await import('data:text/javascript;base64,' + Buffer.from(compiled.outputText).toString('base64'));

function fixture() {
  const route = { gameId: 'game-1', origin: 4, destination: 1, sectors: [4, 2, 1], jumpCount: 2,
    energyCost: 2, availableEnergy: 10, requiresLaunch: true, hullId: 'courier' };
  const game = { gameId: 'game-1', sector: { number: 4 }, landed: true, energy: 10, ship: { hullId: 'courier', jumpEnergy: 1 } };
  const calls = [], updates = [];
  const snapshot = () => structuredClone(game);
  const transport = {
    state: async () => snapshot(),
    launch: async () => { calls.push('launch'); game.landed = false; return snapshot(); },
    jump: async (_state, destination) => { calls.push(destination); game.sector.number = destination; game.energy -= game.ship.jumpEnergy; return snapshot(); },
    pause: async () => {}
  };
  let cancelled = false;
  return { route, game, calls, updates, transport, cancel: () => { cancelled = true; },
    run: () => travelRoute(route, transport, () => cancelled, (state, jumps) => updates.push({ state, jumps })) };
}

test('confirmed return launches once and awaits each jump, arriving in space', async () => {
  const f = fixture();
  assert.equal((await f.run()).status, 'arrived');
  assert.deepEqual(f.calls, ['launch', 2, 1]);
  assert.equal(f.game.energy, 8);
  assert.equal(f.game.landed, false);
  assert.equal(f.updates.at(-1).jumps, 2);
});

test('cancellation before departure performs no launch or jump', async () => {
  const f = fixture(); f.cancel();
  assert.equal((await f.run()).status, 'cancelled');
  assert.deepEqual(f.calls, []);
  assert.equal(f.game.landed, true);
});

test('cancellation between steps saves the completed jump and sends no next jump', async () => {
  const f = fixture(); f.transport.pause = async () => f.cancel();
  assert.equal((await f.run()).status, 'cancelled');
  assert.deepEqual(f.calls, ['launch', 2]);
  assert.equal(f.game.sector.number, 2);
  assert.equal(f.game.energy, 9);
});

test('cancellation during an in-flight jump still reconciles its successful result', async () => {
  const f = fixture(), jump = f.transport.jump;
  f.transport.jump = async (...args) => { const state = await jump(...args); f.cancel(); return state; };
  assert.equal((await f.run()).status, 'cancelled');
  assert.deepEqual(f.calls, ['launch', 2]);
  assert.equal(f.updates.at(-1).state.sector.number, 2);
});

test('energy shortage stops at the last affordable sector', async () => {
  const f = fixture(); f.game.energy = 1;
  assert.equal((await f.run()).status, 'stopped');
  assert.deepEqual(f.calls, ['launch', 2]);
  assert.equal(f.game.energy, 0);
});

test('no energy leaves a landed ship on its planet', async () => {
  const f = fixture(); f.game.energy = 0;
  assert.equal((await f.run()).status, 'stopped');
  assert.deepEqual(f.calls, []);
  assert.equal(f.game.landed, true);
});

test('changed preview origin, hull, or game prevents departure and reconciles current state', async () => {
  for (const change of [game => { game.sector.number = 8; }, game => { game.ship.hullId = 'hauler'; }, game => { game.gameId = 'new-game'; }]) {
    const f = fixture(); change(f.game);
    assert.equal((await f.run()).status, 'stopped');
    assert.deepEqual(f.calls, []);
    assert.deepEqual(f.updates.at(-1).state, f.game);
  }
});

test('another tab moving, landing, or resetting between jumps stops the route', async () => {
  for (const change of [game => { game.sector.number = 8; }, game => { game.landed = true; }, game => { game.gameId = 'new-game'; }]) {
    const f = fixture(); f.transport.pause = async () => change(f.game);
    assert.equal((await f.run()).status, 'stopped');
    assert.deepEqual(f.calls, ['launch', 2]);
  }
});

test('uncertain jump result is never retried or followed by another command', async () => {
  const f = fixture(), jump = f.transport.jump;
  f.transport.jump = async (...args) => { await jump(...args); throw new Error('Response lost after commit'); };
  await assert.rejects(f.run(), /Response lost/);
  assert.deepEqual(f.calls, ['launch', 2]);
  assert.equal(f.game.sector.number, 2);
});

test('server rejection stops without attempting later jumps', async () => {
  const f = fixture(); f.transport.jump = async () => { f.calls.push('rejected'); throw new Error('route_changed'); };
  await assert.rejects(f.run(), /route_changed/);
  assert.deepEqual(f.calls, ['launch', 'rejected']);
});

test('already at home does not launch or charge energy', async () => {
  const f = fixture(); f.game.sector.number = 1; Object.assign(f.route, { origin: 1, sectors: [1], jumpCount: 0, energyCost: 0, requiresLaunch: false });
  assert.equal((await f.run()).status, 'arrived');
  assert.deepEqual(f.calls, []);
  assert.equal(f.game.landed, true);
});
