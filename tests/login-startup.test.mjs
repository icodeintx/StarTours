import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import { pathToFileURL, fileURLToPath } from 'node:url';

const require = createRequire(import.meta.url);
const clientRoot = fileURLToPath(new URL('../src/StarTours.Client/', import.meta.url));
const ts = require('../src/StarTours.Client/node_modules/typescript');
const urls = new Map();
function moduleUrl(name) {
  if (urls.has(name)) return urls.get(name);
  let source = readFileSync(new URL('../src/StarTours.Client/src/' + name + '.ts', import.meta.url), 'utf8');
  source = source.replace(/from '(\.\/[^']+)'/g, (_, path) => 'from ' + JSON.stringify(moduleUrl(path.slice(2))));
  source = source.replace("from '@angular/core'", 'from ' + JSON.stringify(pathToFileURL(require.resolve('@angular/core', { paths: [clientRoot] })).href));
  if (name === 'main') {
    source = source.replace("from '@microsoft/signalr'", 'from ' + JSON.stringify(pathToFileURL(require.resolve('@microsoft/signalr', { paths: [clientRoot] })).href));
    // Exercise the actual component with real Angular signals without mounting a DOM.
    source = source.replace("import { bootstrapApplication } from '@angular/platform-browser';", 'const bootstrapApplication = (..._args: unknown[]) => Promise.resolve();');
    source += '\nexport { App };\n';
  }
  const compiled = ts.transpileModule(source, { compilerOptions: { target: ts.ScriptTarget.ES2022,
    module: ts.ModuleKind.ESNext, experimentalDecorators: true } });
  const url = 'data:text/javascript;base64,' + Buffer.from(compiled.outputText + '\n//# sourceURL=star-tours-test-' + name + '.js').toString('base64');
  urls.set(name, url); return url;
}
const { App } = await import(moduleUrl('main'));

async function withApp(send, run) {
  const originalFetch = globalThis.fetch, originalWindow = globalThis.window, originalDocument = globalThis.document;
  globalThis.fetch = send;
  globalThis.window = { addEventListener() {}, removeEventListener() {} };
  globalThis.document = { getElementById() { return null; } };
  const app = new App();
  try {
    for (let count = 0; app.busy() && count < 100; count++) await new Promise(resolve => setImmediate(resolve));
    assert.equal(app.busy(), false, 'startup must settle');
    await run(app);
  } finally { app.ngOnDestroy(); globalThis.fetch = originalFetch; globalThis.window = originalWindow; globalThis.document = originalDocument; }
}
const anonymous = token => Response.json({ token, account: null, bootstrapRequired: false });
const pilot = { id: 'local', username: 'Captain', isAdmin: true, suspended: false, mustChangePassword: true };

function gameState(sector = 1, gameId = 'game-1') {
  return { gameId, sector: { number: sector, neighbors: [sector === 1 ? 2 : 1] }, landed: false, canTrade: false,
    energy: 100, markets: [], ship: { hullId: 'courier', jumpEnergy: 1 }, shipyard: { available: false },
    map: { sectors: [{ number: 1, x: 0, y: 0, current: sector === 1 }, { number: 2, x: 100, y: 100, current: sector === 2 }], connections: [] } };
}
function mapSvg(scale = 1) {
  const captured = new Set();
  return { clientHeight: 400, focus() {}, getScreenCTM: () => ({ inverse: () => ({ a: scale, b: 0, c: 0, d: scale, e: 0, f: 0 }) }),
    setPointerCapture: id => captured.add(id), hasPointerCapture: id => captured.has(id), releasePointerCapture: id => captured.delete(id) };
}
const pointer = (x, y, id = 1) => ({ pointerId: id, clientX: x, clientY: y, button: 0, isPrimary: true, preventDefault() {} });

test('arrivals center the map on the new sector while keeping zoom and camera dimensions', async () => {
  let current = gameState();
  await withApp(async (path, options) => {
    if (path === '/api/session') return anonymous('initial');
    if (path === '/api/game/state') return Response.json(current);
    assert.ok(['/api/game/jumps', '/api/game/route-steps'].includes(path));
    current = gameState(JSON.parse(options.body).destination); return Response.json(current);
  }, async app => {
    app.applyState(current); app.changeMapZoom(2);
    app.beginMapPan(pointer(10, 10), mapSvg()); app.moveMapPan(pointer(30, 20)); app.endMapPan();
    const dimensions = { width: app.mapCamera().width, height: app.mapCamera().height };
    await app.jump(2); assert.equal(app.error(), ''); assert.equal(app.zoom(), 2);
    assert.deepEqual(app.mapCamera(), { x: 100, y: 100, ...dimensions });
    app.beginMapPan(pointer(10, 10), mapSvg()); app.moveMapPan(pointer(30, 20)); app.endMapPan();
    const panned = app.viewBox(); app.applyState(current);
    assert.equal(app.viewBox(), panned, 'Same-sector refreshes preserve manual panning');
    app.routePreview.set({ gameId: 'game-1', origin: 2, destination: 1, sectors: [2, 1], jumpCount: 1,
      energyCost: 1, availableEnergy: 100, requiresLaunch: false, hullId: 'courier' });
    await app.startReturn();
    assert.equal(app.error(), ''); assert.equal(app.state().sector.number, 1);
    assert.equal(app.zoom(), 2); assert.deepEqual(app.mapCamera(), { x: 0, y: 0, ...dimensions });
  });
});

test('pointer dragging uses map coordinates, ignores other pointers, and releases capture', async () => {
  await withApp(async () => anonymous('initial'), async app => {
    app.applyState(gameState()); const svg = mapSvg(2), before = app.mapCamera();
    app.beginMapPan(pointer(100, 100), svg); assert.equal(app.mapPanning(), true);
    app.moveMapPan(pointer(130, 110, 2)); assert.deepEqual(app.mapCamera(), before);
    app.moveMapPan(pointer(130, 110));
    assert.equal(app.mapCamera().x, before.x - 60); assert.equal(app.mapCamera().y, before.y - 20);
    app.endMapPan(pointer(130, 110, 2)); assert.equal(app.mapPanning(), true);
    app.endMapPan(pointer(130, 110)); assert.equal(app.mapPanning(), false); assert.equal(svg.hasPointerCapture(1), false);
  });
});

test('mouse wheel zoom anchors the point under the cursor and respects zoom limits', async () => {
  await withApp(async () => anonymous('initial'), async app => {
    app.applyState(gameState()); const svg = mapSvg(), before = app.mapCamera(); let prevented = 0;
    const wheel = deltaY => app.wheelMap({ clientX: 75, clientY: 80, deltaMode: 0, deltaY, preventDefault() { prevented++; } }, svg);
    wheel(-120); assert.ok(app.zoom() > 1); assert.equal(prevented, 1);
    const after = app.mapCamera();
    assert.ok(Math.abs((75 - before.x) / before.width - (75 - after.x) / (after.width / app.zoom())) < 1e-10);
    assert.ok(Math.abs((80 - before.y) / before.height - (80 - after.y) / (after.height / app.zoom())) < 1e-10);
    for (let count = 0; count < 30; count++) wheel(-120);
    assert.equal(app.zoom(), 3);
    for (let count = 0; count < 30; count++) wheel(120);
    assert.equal(app.zoom(), .5);
  });
});

test('map center/reset controls recover the view and a new universe clears the old camera', async () => {
  await withApp(async () => anonymous('initial'), async app => {
    app.applyState(gameState()); app.changeMapZoom(2); app.centerMapOnShip();
    assert.equal(app.zoom(), 2); assert.equal(app.mapCamera().x, 0); assert.equal(app.mapCamera().y, 0);
    const camera = app.mapCamera();
    const updated = gameState(); updated.map.sectors.push({ number: 3, x: 500, y: 500, current: false });
    app.applyState(updated, false); assert.deepEqual(app.mapCamera(), camera); assert.equal(app.zoom(), 2);
    app.resetMapView(); assert.equal(app.zoom(), 1); assert.equal(app.mapCamera().x, 250);
    app.mapKey({ key: 'ArrowRight', preventDefault() {} }); assert.ok(app.mapCamera().x > 250);
    app.applyState(gameState(1, 'new-game')); assert.equal(app.zoom(), 1); assert.equal(app.mapCamera().x, 50);
    app.clearPilot(); assert.equal(app.mapCamera(), null);
  });
});

test('the actual cockpit reaches the signed-out login state and can clear empty presence', async () => {
  await withApp(async path => { assert.equal(path, '/api/session'); return anonymous('initial'); }, async app => {
    assert.equal(app.error(), ''); assert.equal(app.sessionReady(), true); assert.equal(app.account(), null);
    app.nearbyPilots.set(['Old pilot']);
    assert.doesNotThrow(() => app.clearPilot());
    assert.deepEqual(app.nearbyPilots(), []);
    await app.refresh(); assert.equal(app.error(), ''); assert.equal(app.sessionReady(), true);
  });
});

test('a background refresh keeps controls available and cannot overwrite a completed jump', async () => {
  let releaseRead, jumps = 0;
  await withApp(async (path, options) => {
    if (path === '/api/session') return anonymous('initial');
    if (path === '/api/game/state') return new Promise(resolve => { releaseRead = () => resolve(Response.json(gameState(1))); });
    assert.equal(path, '/api/game/jumps'); jumps++;
    return Response.json(gameState(JSON.parse(options.body).destination));
  }, async app => {
    app.applyState(gameState(1));
    const refresh = app.reconcileLive(false);
    assert.equal(app.busy(), false);
    await app.jump(2); assert.equal(app.state().sector.number, 2);
    releaseRead(); await refresh;
    assert.equal(app.state().sector.number, 2); assert.equal(jumps, 1);
    assert.equal(app.busy(), false); assert.equal(app.error(), '');
  });
});

test('a blocked command stays in the input until it can execute, and empty submits do nothing', async () => {
  let jumps = 0;
  await withApp(async (path, options) => {
    if (path === '/api/session') return anonymous('initial');
    assert.equal(path, '/api/game/jumps'); jumps++;
    return Response.json(gameState(JSON.parse(options.body).destination));
  }, async app => {
    app.applyState(gameState(1)); app.busy.set(true);
    const input = { value: 'jump 2' }, event = { preventDefault() {} };
    app.submitCommand(event, input);
    assert.equal(input.value, 'jump 2'); assert.equal(jumps, 0);
    app.busy.set(false); app.submitCommand(event, input);
    for (let count = 0; app.busy() && count < 100; count++) await new Promise(resolve => setImmediate(resolve));
    assert.equal(jumps, 1); assert.equal(input.value, ''); assert.equal(app.state().sector.number, 2);
    app.submitCommand(event, input); assert.equal(app.message(), ''); assert.equal(jumps, 1);
  });
});

test('returning with a full ore hold selects the sale market and quotes the requested command quantity', async () => {
  let request;
  await withApp(async (path, options) => {
    if (path === '/api/session') return anonymous('initial');
    assert.equal(path, '/api/game/trade-quotes'); request = JSON.parse(options.body);
    return Response.json({ ...request, total: 700, revision: 0, offerToken: 'test-offer', roundsRemaining: 3 });
  }, async app => {
    const game = gameState(); game.landed = true; game.canTrade = true;
    game.capacity = 20; game.usedHolds = 20; game.cargo = [{ commodity: 'ore', quantity: 20 }];
    game.markets = [{ commodity: 'equipment', side: 'buy', stock: 180, unitPrice: 63, maximumQuantity: 0 },
      { commodity: 'ore', side: 'sell', stock: 200, unitPrice: 35, maximumQuantity: 20 }];
    app.applyState(game); assert.equal(app.selectedCommodity(), 'ore');
    const input = { value: 'sell ore 20' };
    app.submitCommand({ preventDefault() {} }, input);
    for (let count = 0; app.busy() && count < 100; count++) await new Promise(resolve => setImmediate(resolve));
    assert.equal(app.error(), ''); assert.equal(input.value, '');
    assert.equal(request.commodity, 'ore'); assert.equal(request.side, 'sell'); assert.equal(request.quantity, 20);
    assert.equal(app.tradeQuote().quantity, 20);
  });
});

test('an existing initial-password session reaches the password screen instead of throwing at startup', async () => {
  await withApp(async path => {
    assert.equal(path, '/api/session'); return Response.json({ token: 'authenticated', account: pilot, bootstrapRequired: false });
  }, async app => {
    assert.equal(app.error(), ''); assert.equal(app.sessionReady(), true);
    assert.equal(app.account().mustChangePassword, true); assert.equal(app.state(), null);
  });
});

test('the actual login flow renews a rejected token and reaches initial password setup', async () => {
  let signedIn = false, sessions = 0; const posts = [];
  await withApp(async (path, options) => {
    if (path === '/api/session') {
      sessions++;
      return signedIn ? Response.json({ token: 'signed-in', account: pilot, bootstrapRequired: false }) : anonymous('anonymous-' + sessions);
    }
    assert.equal(path, '/api/account/login');
    posts.push({ token: options.headers['X-CSRF-TOKEN'], body: options.body });
    if (posts.length === 1) return Response.json({ code: 'session_expired' }, { status: 400 });
    signedIn = true; return Response.json({ account: pilot });
  }, async app => {
    const password = { value: 'Initial password for test' }, invitation = { value: '' };
    await app.authenticate({ preventDefault() {} }, { value: 'Captain' }, password, invitation);
    assert.equal(app.error(), ''); assert.equal(app.account().id, 'local');
    assert.equal(app.account().mustChangePassword, true); assert.equal(app.sessionReady(), true);
    assert.equal(posts.length, 2); assert.notEqual(posts[0].token, posts[1].token);
    assert.equal(posts[0].body, posts[1].body); assert.equal(password.value, '');
  });
});

test('an invited pilot returns to login after session expiry and can sign back in without registering again', async () => {
  let signedIn = false; const account = { ...pilot, mustChangePassword: false }; const actions = [];
  await withApp(async (path, options) => {
    if (path === '/api/session') return Response.json({ token: signedIn ? 'authenticated' : 'anonymous',
      account: signedIn ? account : null, bootstrapRequired: false });
    if (path === '/api/game/state') return Response.json(gameState());
    assert.ok(['/api/account/register', '/api/account/login'].includes(path));
    actions.push(path); signedIn = true; return Response.json({ account });
  }, async app => {
    app.registering.set(true);
    await app.authenticate({ preventDefault() {} }, { value: 'Captain' }, { value: 'Guest test password 123' }, { value: 'test-invitation' });
    assert.equal(app.error(), ''); assert.equal(app.account().id, account.id);
    assert.equal(app.registering(), false); assert.ok(app.state());
    signedIn = false;
    await app.liveTick();
    assert.equal(app.account(), null); assert.equal(app.state(), null);
    assert.equal(app.sessionReady(), true); assert.equal(app.registering(), false);
    await app.authenticate({ preventDefault() {} }, { value: 'Captain' }, { value: 'Guest test password 123' }, { value: '' });
    assert.equal(app.error(), ''); assert.ok(app.state());
    assert.deepEqual(actions, ['/api/account/register', '/api/account/login']);
  });
});


test('viewport map loads sectors beyond the local map without changing camera or blocking commands', async () => {
  let query;
  const extra = { sectors: [{ number: 90, x: 50, y: 50, visited: true, current: false }], connections: [], truncated: false };
  await withApp(async path => {
    if (path === '/api/session') return anonymous('initial');
    query = new URL(path, 'http://localhost').searchParams;
    return Response.json({ gameId: 'game-1', map: extra });
  }, async app => {
    const state = gameState(); state.map.truncated = true; app.applyState(state);
    app.changeMapZoom(2); const camera = app.viewBox();
    await app.loadMap();
    assert.equal(query.get('gameId'), 'game-1');
    assert.equal(Number(query.get('width')), app.mapCamera().width / 2);
    assert.equal(app.displayedMap().sectors[0].number, 90);
    assert.equal(app.viewBox(), camera); assert.equal(app.busy(), false);
    assert.equal(app.mapLoading(), false); assert.equal(app.mapError(), '');
  });
});

test('retired viewport, travel, and pilot responses cannot overwrite the current map', async () => {
  const pending = [];
  await withApp(async path => {
    if (path === '/api/session') return anonymous('initial');
    return new Promise(resolve => pending.push(resolve));
  }, async app => {
    const state = gameState(); state.map.truncated = true; app.applyState(state);
    const first = app.loadMap(); app.changeMapZoom(2);
    const second = app.loadMap();
    const result = number => Response.json({ gameId: 'game-1', map: { sectors: [{ number }], connections: [], truncated: false } });
    pending[1](result(91)); await second; pending[0](result(90)); await first;
    assert.equal(app.displayedMap().sectors[0].number, 91);
    const third = app.loadMap(); app.applyState({ ...state, sector: { number: 2, neighbors: [1] } });
    pending[2](result(92)); await third; assert.equal(app.displayedMap().sectors[0].number, 91);
    const fourth = app.loadMap(); app.clearPilot(); pending[3](result(93)); await fourth;
    assert.equal(app.state(), null); assert.deepEqual(app.displayedMap().sectors, []);
    assert.equal(app.mapLoading(), false);
  });
});

test('map failures keep navigation available and a map-only retry recovers', async () => {
  let fail = true;
  await withApp(async path => {
    if (path === '/api/session') return anonymous('initial');
    if (fail) throw new Error('offline');
    return Response.json({ gameId: 'game-1', map: { sectors: [], connections: [], truncated: false } });
  }, async app => {
    const state = gameState(); state.map.truncated = true; app.applyState(state);
    await app.loadMap(); assert.equal(app.mapError(), 'Map update unavailable.');
    assert.equal(app.error(), ''); assert.equal(app.busy(), false);
    assert.equal(app.displayedMap().sectors.length, 2);
    fail = false; await app.loadMap(); assert.equal(app.mapError(), '');
    assert.deepEqual(app.displayedMap().sectors.map(n => n.number).sort(), [1, 2]);
  });
});


test('camera gestures coalesce viewport reads and dense maps can zoom past the local limit', async () => {
  const queries = [];
  await withApp(async path => {
    if (path === '/api/session') return anonymous('initial');
    queries.push(new URL(path, 'http://localhost').searchParams);
    return Response.json({ gameId: 'game-1', map: { sectors: [], connections: [], truncated: false } });
  }, async app => {
    const state = gameState(); state.map.truncated = true; app.applyState(state);
    app.changeMapZoom(4); app.changeMapZoom(5); app.centerMapOnShip();
    assert.equal(app.zoom(), 5);
    assert.equal(queries.length, 0);
    await new Promise(resolve => setTimeout(resolve, 220));
    assert.equal(queries.length, 1); assert.equal(Number(queries[0].get('width')), app.mapCamera().width / 5);
    app.changeMapZoom(6); app.ngOnDestroy();
    await new Promise(resolve => setTimeout(resolve, 220)); assert.equal(queries.length, 1);
  });
});


test('station keyboard navigation skips unavailable stations, wraps, and leaves unrelated keys alone', async () => {
  await withApp(async () => anonymous('initial'), async app => {
    app.applyState(gameState());
    const focused = [], scrolled = []; let prevented = 0;
    const buttons = app.stations.filter(station => !app.stationDisabled(station.id)).map(station => ({
      dataset: { station: station.id }, focus() { focused.push(station.id); }, scrollIntoView() { scrolled.push(station.id); }
    }));
    const element = { querySelectorAll: () => buttons };
    const key = (name, target, extra = {}) => app.stationKey({ key: name, target, preventDefault() { prevented++; }, ...extra }, element);
    key('ArrowRight', buttons[0]); assert.equal(app.activePanel(), 'cargo');
    assert.deepEqual(focused, ['cargo']); assert.deepEqual(scrolled, ['cargo']);
    key('ArrowLeft', buttons[0]); assert.equal(app.activePanel(), 'standings');
    key('ArrowRight', buttons.at(-1)); assert.equal(app.activePanel(), 'navigation');
    key('End', buttons[0]); assert.equal(app.activePanel(), 'standings');
    key('Home', buttons.at(-1)); assert.equal(app.activePanel(), 'navigation');
    assert.equal(prevented, 5);
    key('Tab', buttons[0]); key('ArrowRight', buttons[0], { ctrlKey: true }); key('ArrowRight', {});
    assert.equal(prevented, 5); assert.equal(app.activePanel(), 'navigation');
    assert.equal(app.stationDisabled('trade'), true); assert.equal(app.stationDisabled('shipyard'), true);
    const landed = gameState(); landed.canTrade = true; landed.shipyard.available = true; app.applyState(landed);
    assert.equal(app.stationDisabled('trade'), false); assert.equal(app.stationDisabled('shipyard'), false);
  });
});


test('zoomed viewport retains every current jump link and labels offscreen connected sectors', async () => {
  await withApp(async path => {
    if (path === '/api/session') return anonymous('initial');
    return Response.json({ gameId: 'game-1', map: { sectors: [], connections: [], truncated: false } });
  }, async app => {
    const state = gameState(); state.sector.neighbors = [2, 3, 4, 5]; state.map.truncated = true;
    state.map.sectors = [
      { number: 1, x: 0, y: 0, current: true, visited: true },
      { number: 2, x: 1000, y: 0, visited: true }, { number: 3, x: 0, y: 1000, visited: false },
      { number: 4, x: -1000, y: 0 }, { number: 5, x: 0, y: -1000 }
    ];
    app.applyState(state); app.mapCamera.set({ x: 0, y: 0, width: 200, height: 200 }); app.changeMapZoom(2);
    const before = app.viewBox(); await app.loadMap();
    assert.equal(app.viewBox(), before);
    assert.deepEqual(app.displayedMap().sectors.map(n => n.number).sort(), [1, 2, 3, 4, 5]);
    assert.deepEqual(app.edges().map(e => e.key).sort(), ['1-2', '1-3', '1-4', '1-5']);
    assert.ok(app.edges().every(e => e.adjacent));
    const markers = app.neighborMarkers(); assert.deepEqual(markers.map(n => n.number), [2, 3, 4, 5]);
    assert.deepEqual(markers.map(n => n.visited), [true, false, false, false], 'Indicators use the same personal visit status as their map nodes');
    assert.ok(markers.every(m => Number.isFinite(m.x) && Number.isFinite(m.y) && Math.abs(m.x) < 50 && Math.abs(m.y) < 50));
    app.changeMapZoom(.5); app.mapCamera.set({ x: 0, y: 0, width: 4000, height: 4000 });
    assert.deepEqual(app.neighborMarkers(), [], 'Visible endpoints do not need duplicate indicators');
  });
});

test('offscreen sector labels retain their screen size across zoom and map resizing', async () => {
  const originalObserver = globalThis.ResizeObserver;
  let resize, disconnected = 0;
  globalThis.ResizeObserver = class {
    constructor(callback) { resize = callback; }
    observe() {}
    disconnect() { disconnected++; }
  };
  try {
    await withApp(async () => anonymous('initial'), async app => {
      const state = gameState(); state.map.truncated = true;
      state.map.sectors[1] = { number: 2, x: 1000, y: 0 };
      app.applyState(state);
      app.mapElement = { nativeElement: {} };
      for (const size of [{ width: 480, height: 280 }, { width: 900, height: 350 }]) {
        resize([{ contentRect: size }]);
        for (const zoom of [1, 2, 4]) {
          app.mapCamera.set({ x: 0, y: 0, width: 200, height: 400 });
          app.changeMapZoom(zoom);
          const marker = app.neighborMarkers()[0];
          assert.ok(marker);
          const pixelsPerUnit = Math.min(size.width / (200 / zoom), size.height / (400 / zoom));
          assert.ok(Math.abs(12 * marker.scale * pixelsPerUnit - 12) < 1e-9, 'Text stays 12 CSS pixels');
          assert.ok(Math.abs(48 * marker.scale * pixelsPerUnit - 48) < 1e-9, 'Box fits five-digit sector numbers');
          assert.ok(marker.x + 24 * marker.scale < size.width / pixelsPerUnit / 2, 'Box stays inside the visible right edge');
        }
      }
      app.mapElement = undefined;
      assert.equal(disconnected, 1, 'Leaving navigation disconnects the observer');
      app.mapElement = { nativeElement: {} };
    });
    assert.equal(disconnected, 2, 'Destroying the cockpit disconnects the observer');
  } finally { globalThis.ResizeObserver = originalObserver; }
});

test('connected-sector indicators follow the visible viewport even with the ship panned away', async () => {
  let query;
  await withApp(async path => {
    if (path === '/api/session') return anonymous('initial');
    query = new URL(path, 'http://localhost').searchParams;
    return Response.json({ gameId: 'game-1', map: { sectors: [], connections: [], truncated: false } });
  }, async app => {
    const state = gameState(); state.map.truncated = true; state.sector.neighbors = [2, 3];
    state.map.sectors = [{ number: 1, x: 0, y: 0, current: true, visited: true },
      { number: 2, x: 300, y: 0, visited: true }, { number: 3, x: 1000, y: 0, visited: false }];
    app.applyState(state); app.mapSize.set({ width: 800, height: 200 });
    app.mapCamera.set({ x: 150, y: 0, width: 200, height: 200 });
    assert.deepEqual(app.neighborMarkers().map(m => m.number), [3], 'A sector in the SVG side area is already visible');
    await app.loadMap();
    assert.equal(Number(query.get('width')), 800, 'Fetch the full visible width, including SVG side areas');
    for (const x of [500, 510, 520]) {
      app.mapCamera.set({ x, y: 0, width: 200, height: 200 });
      assert.deepEqual(app.neighborMarkers().map(m => [m.number, m.visited]), [[3, false]], 'The crossing connection keeps its label when the ship is outside the viewport');
      assert.ok(app.neighborMarkers().every(m => Number.isFinite(m.x) && Number.isFinite(m.y)));
    }
    app.mapCamera.set({ x: 150, y: 0, width: 200, height: 200 });
    app.changeMapZoom(4);
    assert.deepEqual(app.neighborMarkers().map(m => m.number), [2, 3]);
    app.changeMapZoom(1);
    assert.deepEqual(app.neighborMarkers().map(m => m.number), [3]);
  });
});

test('crowded sector boxes remain on their own connection lines near edges and with the ship offscreen', async () => {
  await withApp(async () => anonymous('initial'), async app => {
    const state = gameState(); state.map.truncated = true; state.sector.neighbors = [2, 3];
    state.map.sectors = [{ number: 1, x: 0, y: 0, current: true, visited: true },
      { number: 2, x: 1000, y: 300, visited: true }, { number: 3, x: 1000, y: 305 }];
    app.applyState(state);
    for (const center of [{ x: 95, y: 0 }, { x: 400, y: 100 }]) {
      app.mapCamera.set({ ...center, width: 200, height: 200 });
      const markers = app.neighborMarkers();
      assert.equal(markers.length, 2);
      for (const marker of markers) {
        const node = state.map.sectors.find(n => n.number === marker.number);
        assert.ok(Math.abs(marker.x * node.y - marker.y * node.x) < 1e-7, 'Label center lies on the actual ship-to-sector segment');
        assert.ok(marker.x >= center.x - 100 && marker.x <= center.x + 100);
        assert.ok(marker.y >= center.y - 100 && marker.y <= center.y + 100);
      }
      const [a, b] = markers;
      assert.ok(Math.abs(a.x - b.x) >= 52 * a.scale || Math.abs(a.y - b.y) >= 28 * a.scale, 'Separation slides along the connection instead of sideways');
    }
    app.mapCamera.set({ x: -500, y: -500, width: 200, height: 200 });
    assert.deepEqual(app.neighborMarkers(), [], 'A connection entirely outside the viewport has no detached floating label');
  });
});

test('travel replaces pinned jump links immediately while the viewport is stale and keeps rendering bounded', async () => {
  await withApp(async () => anonymous('initial'), async app => {
    const state = gameState(); state.map.truncated = true; app.applyState(state);
    app.viewportMap.set({ sectors: Array.from({ length: 200 }, (_, i) => ({ number: 100 + i, x: i, y: i })), connections: [], truncated: true });
    const next = gameState(2); next.map.truncated = true; next.sector.neighbors = [6];
    next.map.sectors = [{ number: 2, x: 100, y: 100, visited: true, current: true }, { number: 6, x: 1000, y: 1000 }];
    const camera = app.mapCamera(); app.applyState(next);
    assert.deepEqual(app.mapCamera(), { ...camera, x: 100, y: 100 });
    assert.equal(app.displayedMap().sectors.length, 200);
    assert.deepEqual(app.displayedMap().sectors.filter(n => n.current).map(n => n.number), [2]);
    assert.ok(app.edges().some(e => e.key === '2-6' && e.adjacent));
  });
});


test('ten-commodity market labels, search, directions, and recipes use the catalog', async () => {
  await withApp(async () => anonymous('initial'), async app => {
    const state = gameState(); state.canTrade = true;
    state.commodities = [
      { id: 'equipment', name: 'Machinery', inputs: [{ commodity: 'metals', quantity: 1 }, { commodity: 'electronics', quantity: 1 }], outputPerBatch: 4 },
      { id: 'metals', name: 'Metals', inputs: [] }, { id: 'electronics', name: 'Electronics', inputs: [] },
      { id: 'provisions', name: 'Food', inputs: [{ commodity: 'water', quantity: 1 }], outputPerBatch: 2 }
    ];
    state.markets = [{ commodity: 'equipment', side: 'buy', maximumQuantity: 20, activity: 'Waiting for Electronics' },
      { commodity: 'metals', side: 'sell', maximumQuantity: 2, activity: 'Industrial input' }];
    app.applyState(state);
    assert.equal(app.commodityName('equipment'), 'Machinery'); assert.equal(app.commodityName('provisions'), 'Food');
    assert.equal(app.recipeText('equipment'), '4 Machinery from 1 Metals + 1 Electronics');
    app.marketSearchText.set('machinery'); assert.deepEqual(app.filteredMarkets().map(m => m.commodity), ['equipment']);
    app.marketSide.set('sell'); assert.deepEqual(app.filteredMarkets(), []);
    app.marketSearchText.set(''); assert.deepEqual(app.filteredMarkets().map(m => m.commodity), ['metals']);
    app.marketSide.set('all'); app.marketSearchText.set('waiting');
    assert.deepEqual(app.filteredMarkets().map(m => m.commodity), ['equipment']);
  });
});

test('food and machinery command aliases use existing saved commodity IDs', async () => {
  const requests = [];
  await withApp(async (path, options) => {
    if (path === '/api/session') return anonymous('initial');
    assert.equal(path, '/api/game/trade-quotes');
    const body = JSON.parse(options.body); requests.push(body);
    return Response.json({ ...body, total: 100, roundsRemaining: 3, offerToken: 'offer' });
  }, async app => {
    const state = gameState(); state.canTrade = true; state.markets = [
      { commodity: 'equipment', side: 'buy', maximumQuantity: 20 }, { commodity: 'provisions', side: 'buy', maximumQuantity: 20 },
      { commodity: 'luxuries', side: 'sell', maximumQuantity: 2 }
    ]; app.applyState(state);
    for (const text of ['buy machinery 5', 'buy food 5', 'sell luxury goods 1']) {
      app.walkAway(); app.submitCommand({ preventDefault() {} }, { value: text });
      for (let i = 0; app.busy() && i < 50; i++) await new Promise(resolve => setImmediate(resolve));
      assert.equal(app.error(), '');
    }
    assert.deepEqual(requests.map(r => r.commodity), ['equipment', 'provisions', 'luxuries']);
  });
});


test('market notebook discards stale product and pilot responses', async () => {
  const pending = [];
  await withApp(async path => {
    if (path === '/api/session') return anonymous('initial');
    return new Promise(resolve => pending.push(resolve));
  }, async app => {
    app.applyState(gameState());
    const first = app.loadMarketNotes(); app.notebookCommodity.set('ore'); const second = app.loadMarketNotes();
    pending[0](Response.json({ gameId: 'game-1', commodity: 'equipment', notes: [{ sector: 1 }], nextAfterSector: null }));
    await first; assert.equal(app.notebook(), null);
    pending[1](Response.json({ gameId: 'game-1', commodity: 'ore', notes: [{ sector: 2 }], nextAfterSector: null }));
    await second; assert.equal(app.notebook().commodity, 'ore'); assert.equal(app.notebookLoading(), false);
    const third = app.loadMarketNotes(); app.clearPilot();
    pending[2](Response.json({ gameId: 'game-1', commodity: 'ore', notes: [{ sector: 3 }], nextAfterSector: null }));
    await third; assert.equal(app.notebook(), null); assert.equal(app.notebookLoading(), false);
  });
});

test('market bulletins describe only the current landed exchange', async () => {
  await withApp(async () => anonymous('initial'), async app => {
    const state = gameState(); state.productionEconomy = true; state.canTrade = true;
    state.commodities = [{ id: 'equipment', name: 'Machinery', inputs: [] }, { id: 'water', name: 'Water', inputs: [] }];
    state.markets = [{ commodity: 'equipment', side: 'buy', stock: 10, capacity: 200, activity: 'Waiting for Electronics' },
      { commodity: 'water', side: 'sell', stock: 190, capacity: 200, activity: 'Local consumption' }];
    app.applyState(state); assert.equal(app.localMarketNews().length, 2);
    assert.ok(app.localMarketNews()[0].includes('Waiting for Electronics'));
    app.applyState({ ...state, markets: [], landed: false, canTrade: false }); assert.deepEqual(app.localMarketNews(), []);
  });
});


test('settings gear opens ship setup separately from stations and closes on Escape or outside clicks', async () => {
  await withApp(async () => anonymous('initial'), async app => {
    app.toggleSettings(); assert.equal(app.settingsOpen(), false);
    const state = gameState(); state.ship = { ...state.ship, customName: '', nameAssigned: false, centerMapOnArrival: true };
    app.applyState(state); assert.equal(app.activePanel(), 'ship');
    assert.ok(!app.stations.some(s => s.id === 'account' || s.id === 'ship'));
    app.toggleSettings(); assert.equal(app.settingsOpen(), true);
    app.closeSettings({ preventDefault() {} }); assert.equal(app.settingsOpen(), false);
    app.toggleSettings(); app.dismissSettings({ target: { closest: () => ({}) } });
    assert.equal(app.settingsOpen(), true);
    app.dismissSettings({ target: { closest: () => null } }); assert.equal(app.settingsOpen(), false);
    app.toggleSettings(); app.selectPanel('account');
    assert.equal(app.settingsOpen(), false); assert.equal(app.activePanel(), 'account');
    app.toggleSettings(); app.clearPilot(); assert.equal(app.settingsOpen(), false);
    await Promise.resolve();
  });
});

test('ship setup saves a permanent name and later edits only navigation preferences', async () => {
  let state = gameState(); state.ship = { ...state.ship, customName: '', nameAssigned: false, centerMapOnArrival: true };
  const requests = [];
  await withApp(async (path, options) => {
    if (path === '/api/session') return anonymous('initial');
    assert.equal(path, '/api/game/ship/settings');
    const body = JSON.parse(options.body); requests.push(body);
    state = { ...state, ship: { ...state.ship, customName: 'Wayfarer', nameAssigned: true, centerMapOnArrival: body.centerMapOnArrival } };
    return Response.json(state);
  }, async app => {
    app.applyState(state); app.changeMapZoom(2); app.shipNameDraft.set('Wayfarer'); app.centerMapDraft.set(false);
    const camera = app.mapCamera(); await app.saveShipSettings();
    assert.deepEqual(requests[0], { gameId: 'game-1', name: 'Wayfarer', centerMapOnArrival: false });
    assert.equal(app.state().ship.customName, 'Wayfarer'); assert.deepEqual(app.mapCamera(), camera);
    app.shipNameDraft.set('Attempted rename'); app.centerMapDraft.set(true); await app.saveShipSettings();
    assert.equal(requests[1].name, null, 'Once registered, normal settings saves never submit a rename');
    assert.equal(app.state().ship.customName, 'Wayfarer');
    app.applyState({ ...gameState(2), ship: { ...state.ship, centerMapOnArrival: false } });
    assert.deepEqual(app.mapCamera(), camera, 'Disabling arrival centering preserves the panned map');
    assert.equal(app.zoom(), 2);
    await Promise.resolve();
  });
});

test('an explicit stale-market rejection clears the offer so the pilot can negotiate again', async () => {
  let trades = 0; const state = gameState(); state.canTrade = true; state.landed = true; state.credits = 10000;
  await withApp(async path => {
    if (path === '/api/session') return anonymous('initial');
    if (path === '/api/game/state') return Response.json(state);
    if (path === '/api/game/trades') { trades++; return Response.json({ code: 'quote_changed', message: 'Market changed. Request a fresh offer.' }, { status: 409 }); }
    throw new Error('Unexpected path ' + path);
  }, async app => {
    app.applyState(state); app.tradeQuote.set({ gameId: 'game-1', sector: 1, commodity: 'equipment', side: 'buy', quantity: 1, total: 100, revision: 0, offerToken: 'offer' });
    await app.acceptTrade();
    assert.equal(trades, 1); assert.equal(app.pendingTrade(), null); assert.equal(app.tradeQuote(), null);
    assert.equal(app.state().credits, 10000); assert.ok(app.error().includes('Market changed'));
  });
});

test('stale prices release the negotiation while invalid proposals keep the current offer', async () => {
  const state = gameState(); state.landed = true; state.canTrade = true;
  let stale = false;
  await withApp(async path => {
    if (path === '/api/session') return anonymous('initial');
    if (path === '/api/game/state') return Response.json(state);
    return Response.json({ code: stale ? 'quote_changed' : 'invalid_counteroffer',
      message: stale ? 'Prices changed. Request a fresh offer; this is not a dealer refusal.' : 'Offer a lower total.' }, { status: 409 });
  }, async app => {
    app.applyState(state);
    const quote = { gameId: 'game-1', sector: 1, commodity: 'equipment', side: 'buy', quantity: 1,
      total: 100, revision: 0, offerToken: 'offer', roundsRemaining: 3 };
    app.tradeQuote.set(quote); app.proposedTotal.set(110);
    await app.counteroffer(); assert.equal(app.tradeQuote(), quote);
    stale = true; app.proposedTotal.set(90);
    await app.counteroffer(); assert.equal(app.tradeQuote(), null);
    assert.ok(app.error().includes('not a dealer refusal'));
  });
});

test('a bargaining pause hides further counters but still permits a quoted-price purchase', async () => {
  const state = gameState(); state.landed = true; state.canTrade = true; state.credits = 10000;
  state.markets = [{ commodity: 'equipment', side: 'buy', stock: 200, maximumQuantity: 20 }];
  const paused = { gameId: 'game-1', sector: 1, commodity: 'equipment', side: 'buy', quantity: 1,
    total: 100, revision: 0, offerToken: 'paused-offer', roundsRemaining: 0,
    negotiationMessage: 'Bargaining paused. Quoted-price trading remains available.', bargainingPausedUntil: '2026-12-03T12:05:00Z' };
  let counters = 0, trades = 0;
  await withApp(async path => {
    if (path === '/api/session') return anonymous('initial');
    if (path === '/api/game/trade-quotes') return Response.json(paused);
    if (path === '/api/game/counteroffers') { counters++; throw new Error('A paused offer cannot bargain'); }
    if (path === '/api/game/trades') { trades++; return Response.json({ ...state, credits: 9900 }); }
    throw new Error('Unexpected path ' + path);
  }, async app => {
    app.applyState(state); await app.requestQuote();
    assert.equal(app.tradeQuote().bargainingPausedUntil, paused.bargainingPausedUntil);
    await app.counteroffer(); assert.equal(counters, 0);
    await app.acceptTrade(); assert.equal(trades, 1); assert.equal(app.state().credits, 9900);
  });
});

test('an uncertain counteroffer keeps the token and proposal for a safe explicit retry', async () => {
  const requests = [];
  await withApp(async (path, options) => {
    if (path === '/api/session') return anonymous('initial');
    requests.push(JSON.parse(options.body));
    if (requests.length === 1) throw new Error('Connection lost');
    return Response.json({ gameId: 'game-1', sector: 1, commodity: 'equipment', side: 'buy', quantity: 1,
      total: 98, revision: 0, offerToken: 'next-offer', roundsRemaining: 2 });
  }, async app => {
    app.applyState(gameState());
    app.tradeQuote.set({ gameId: 'game-1', sector: 1, commodity: 'equipment', side: 'buy', quantity: 1,
      total: 100, revision: 0, offerToken: 'offer', roundsRemaining: 3 });
    app.proposedTotal.set(90); await app.counteroffer();
    assert.equal(app.tradeQuote().offerToken, 'offer'); assert.equal(app.proposedTotal(), 90);
    await app.counteroffer(); assert.deepEqual(requests[1], requests[0]);
    assert.equal(app.tradeQuote().offerToken, 'next-offer');
  });
});

test('an uncertain trade preserves its request and an explicit retry uses the same settlement ID', async () => {
  const requests = []; const state = gameState(); state.canTrade = true; state.landed = true; state.credits = 10000;
  await withApp(async (path, options) => {
    if (path === '/api/session') return anonymous('initial');
    if (path === '/api/game/state') return Response.json(state);
    if (path === '/api/game/trades') {
      requests.push(JSON.parse(options.body));
      if (requests.length === 1) throw new Error('Connection lost');
      return Response.json({ ...state, credits: 9900 });
    }
    throw new Error('Unexpected path ' + path);
  }, async app => {
    app.applyState(state); app.tradeQuote.set({ gameId: 'game-1', sector: 1, commodity: 'equipment', side: 'buy', quantity: 1, total: 100, revision: 0, offerToken: 'offer' });
    await app.acceptTrade(); assert.equal(requests.length, 1); assert.ok(app.pendingTrade());
    await app.acceptTrade(); assert.deepEqual(requests[1], requests[0]);
    assert.equal(app.pendingTrade(), null); assert.equal(app.state().credits, 9900);
  });
});


function fleetFixture() {
  return { gameId: 'game-1', vesselId: 'vessel-1', sector: 1, bank: 0, credits: 1000,
    fighters: 18, fighterCapacity: 20, marines: 0, marineCapacity: 10, slots: 0, maximumSlots: 4,
    shields: 0, armor: 0, sensors: 0, cloak: 0, charge: 0, integrity: 100, order: 'retreat', retreatAt: 30,
    items: [{ id: 'fighters', name: 'Fighters', price: 150 }, { id: 'charge', name: 'Cloak power cell', price: 50 }], contacts: [] };
}

test('outfitter quantities respect funds, ship capacity, and cloak prerequisites, and edits invalidate the review', async () => {
  await withApp(async () => anonymous('initial'), async app => {
    app.applyState(gameState()); app.fleet.set(fleetFixture());
    const item = app.fleet().items[0];
    assert.equal(app.supplyMaximum(item), 2);
    app.setSupplyQuantity('fighters', '3'); assert.equal(app.validSupplyQuantity(item), false);
    app.setSupplyQuantity('fighters', '2'); assert.equal(app.validSupplyQuantity(item), true);
    app.prepareFleet('buy', 'fighters', 2);
    assert.match(app.fleetReview('outfitter', 'fighters'), /Buy 2 Fighters for 300 CR/);
    assert.equal(app.fleetReview('bank'), '');
    app.setSupplyQuantity('fighters', '1'); assert.equal(app.fleetProposal(), null);
    app.fleet.set({ ...app.fleet(), credits: 100 }); assert.equal(app.supplyMaximum(item), 0);
    assert.equal(app.supplyMaximum(app.fleet().items[1]), 0);
    assert.equal(app.supplyUnavailable(app.fleet().items[1]), 'Install cloak first');
  });
});

test('inline fleet errors retain the same order for uncertain retries and show completion beside the original action', async () => {
  const posted = []; let attempt = 0;
  await withApp(async (path, options) => {
    if (path === '/api/session') return anonymous('initial');
    if (path === '/api/game/state') return Response.json(gameState());
    assert.equal(path, '/api/game/fleet'); posted.push(JSON.parse(options.body));
    if (attempt++ === 0) throw new Error('Connection interrupted');
    return Response.json({ ...fleetFixture(), fighters: 20, credits: 700 });
  }, async app => {
    app.applyState(gameState()); app.fleet.set(fleetFixture()); app.prepareFleet('buy', 'fighters', 2);
    await app.confirmFleet();
    assert.ok(app.pendingFleet()); assert.equal(app.fleetFeedbackError('outfitter', 'fighters'), true);
    assert.match(app.fleetFeedbackFor('outfitter', 'fighters'), /Connection interrupted/);
    app.cancelFleet(); assert.ok(app.pendingFleet(), 'Uncertain orders cannot be discarded');
    await app.confirmFleet();
    assert.equal(posted.length, 2); assert.deepEqual(posted[0], posted[1]);
    assert.equal(app.pendingFleet(), null); assert.equal(app.fleetProposal(), null);
    assert.equal(app.fleetFeedbackError('outfitter', 'fighters'), false);
    assert.match(app.fleetFeedbackFor('outfitter', 'fighters'), /Order completed/);
    assert.equal(app.fleetFeedbackFor('bank'), '');
  });
});


test('defensive confirmations describe only the selected response and explain remaining hull for retreat', async () => {
  await withApp(async () => anonymous('initial'), async app => {
    app.applyState(gameState()); app.fleet.set(fleetFixture());
    app.prepareFleet('orders', '', 0, '', 'surrender', 30);
    const surrender = app.fleetReview('orders');
    assert.match(surrender, /^Surrender cargo:/); assert.doesNotMatch(surrender, /30%|threshold|retreat/i);
    app.prepareFleet('orders', '', 0, '', 'hold', 30);
    const hold = app.fleetReview('orders');
    assert.match(hold, /^Hold position:/); assert.match(hold, /destroyed/); assert.doesNotMatch(hold, /30%|surrender|retreat/i);
    app.prepareFleet('orders', '', 0, '', 'retreat', 30);
    const retreat = app.fleetReview('orders');
    assert.match(retreat, /at or below 30%/); assert.match(retreat, /30% of the hull remains/); assert.match(retreat, /Requires 1 travel energy/);
  });
});
