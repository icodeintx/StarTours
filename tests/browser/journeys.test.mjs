import { test } from 'node:test';
import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
import { mkdir } from 'node:fs/promises';
import { join, resolve } from 'node:path';
import { randomUUID } from 'node:crypto';
import { createFixture, secret, repository } from './fixture.mjs';

const require = createRequire(import.meta.url);
const ownerName = 'BrowserOwner', guestName = 'BrowserGuest';
const ownerPassword = 'Owner test passphrase 123!', guestPassword = 'Guest test passphrase 123!';
const visible = locator => locator.waitFor({ state: 'visible', timeout: 35_000 });

async function responseTo(page, path, action, expected = 200) {
  let response;
  try {
    [response] = await Promise.all([
      page.waitForResponse(response => new URL(response.url()).pathname === path && response.request().method() === 'POST'), action()
    ]);
  } catch (error) {
    const alerts = await page.getByRole('alert').allTextContents().catch(() => []);
    const commandValue = await page.locator('#command').inputValue().catch(() => '(no command field)');
    throw new Error(`Waiting for POST ${path} failed. Visible errors: ${alerts.join(' | ') || '(none)'}. Command field: ${JSON.stringify(commandValue)}`, { cause: error });
  }
  assert.equal(response.status(), expected, path + ' returned an unexpected status');
  return response.json();
}
async function command(page, text, path) {
  const input = page.locator('#command');
  await input.fill(text);
  // Use the rendered Execute control and verify the form consumed the command.
  const submit = page.locator('.command-line button[type="submit"]');
  const execute = async () => {
    assert.equal(await input.inputValue(), text, 'The command changed before submission');
    await submit.click();
    await page.waitForFunction(() => document.querySelector('#command')?.value === '', null, { timeout: 2000 });
  };
  if (path) return responseTo(page, path, execute);
  await execute();
}
async function state(page) {
  const sessionResponse = await page.request.get('/api/session');
  assert.equal(sessionResponse.status(), 200);
  const session = await sessionResponse.json(); assert.ok(session.account);
  const response = await page.request.get('/api/game/state', { headers: { 'X-Pilot-ID': session.account.id } });
  assert.equal(response.status(), 200); return response.json();
}
async function login(page, username, password) {
  await visible(page.getByRole('heading', { name: 'Welcome, Captain' }));
  await page.getByLabel('Pilot name', { exact: true }).fill(username);
  await page.getByLabel('Password', { exact: true }).fill(password);
  await responseTo(page, '/api/account/login', () => page.getByRole('button', { name: 'Log in', exact: true }).click());
}
async function live(page) { await visible(page.locator('.live-strip').getByText('Live', { exact: true })); }
async function selectedStation(page, name) {
  // A keypress dispatches the event before Angular's scheduled render necessarily finishes.
  // Wait for the actual selected state rather than reading the previous frame's attribute.
  const tab = page.getByRole('tablist', { name: 'Ship stations' })
    .getByRole('tab', { name, exact: true, selected: true });
  await visible(tab);
  return tab;
}
async function trade(page, side, commodity, quantity, bargain = false) {
  const selection = page.locator('#planetary-exchange').getByRole('combobox', { name: 'Commodity', exact: true });
  const highlighted = await page.locator('tr.selected-market .commodity-select').getAttribute('data-commodity');
  assert.equal(await selection.inputValue(), highlighted.trim(), 'The dropdown must match the highlighted market');
  await selection.selectOption(commodity);
  assert.equal(await selection.inputValue(), commodity);
  await page.getByLabel('Quantity', { exact: true }).fill(String(quantity));
  const quote = await responseTo(page, '/api/game/trade-quotes', () => page.getByRole('button', { name: 'Request offer', exact: true }).click());
  assert.equal(quote.commodity, commodity); assert.equal(quote.side, side); assert.equal(quote.quantity, quantity);
  if (bargain) {
    await page.getByLabel('Your proposed total (CR)', { exact: true }).fill('1');
    const counter = await responseTo(page, '/api/game/counteroffers', () => page.getByRole('button', { name: 'Make counteroffer', exact: true }).click());
    assert.ok(!counter.negotiationMessage.includes('accepted'));
    assert.equal(counter.roundsRemaining, 2);
    assert.ok(counter.total <= quote.total && counter.total >= Math.ceil(quote.total * .95));
    const goodProposal = counter.total - 1;
    await page.getByLabel('Your proposed total (CR)', { exact: true }).fill(String(goodProposal));
    const agreement = await responseTo(page, '/api/game/counteroffers', () => page.getByRole('button', { name: 'Make counteroffer', exact: true }).click());
    assert.equal(agreement.total, goodProposal);
    assert.ok(agreement.negotiationMessage.includes('accepted'));
    const uncommitted = await state(page);
    assert.equal(uncommitted.usedHolds, 0); assert.equal(uncommitted.credits, 10_000);
  }
  return responseTo(page, '/api/game/trades', () => page.getByRole('button', { name: 'Accept offer', exact: true }).click());
}

test('browser journeys: bootstrap, first upgrade, invited trading, reconnect, session expiry, reset', { timeout: 300_000 }, async t => {
  let browser, fixture; const pages = [], pageErrors = [];
  const resultDirectory = join(repository, '.local/browser-results', randomUUID());
  try {
    let chromium;
    try { ({ chromium } = require(process.env.STAR_TOURS_PLAYWRIGHT_MODULE || 'playwright-core')); }
    catch { throw Error('Install browser test tooling with: npm install --prefix tests/browser'); }
    browser = await chromium.launch({ headless: true, channel: process.env.STAR_TOURS_BROWSER_CHANNEL || 'msedge' });
    fixture = await createFixture();
    const baseURL = await fixture.start();
    const ownerContext = await browser.newContext({ baseURL, viewport: { width: 1440, height: 1000 } });
    const guestContext = await browser.newContext({ baseURL, viewport: { width: 1440, height: 1000 } });
    const page = async context => {
      const result = await context.newPage(); pages.push(result);
      result.setDefaultTimeout(20_000);
      result.on('pageerror', error => pageErrors.push(error.message)); return result;
    };
    const owner = await page(ownerContext), guest = await page(guestContext);

    t.diagnostic('Checking health and the first-account setup screen.');
    for (const path of ['/health/live', '/health/ready']) {
      const response = await owner.request.get(path); assert.equal(response.status(), 200, path);
    }
    await owner.goto('/'); await visible(owner.getByText(/Administrator setup is required/));
    assert.equal(await owner.getByRole('button', { name: 'Log in', exact: true }).isDisabled(), true);
    await fixture.stop();
    const initialPassword = secret(fixture.admin('account', 'bootstrap', '--username', ownerName), 'Initial password (shown only now):');
    const invitation = secret(fixture.admin('invite', 'create'), 'Invitation token (shown only now):');
    await fixture.start(); await owner.reload();
    await login(owner, ownerName, initialPassword);
    await visible(owner.getByRole('heading', { name: 'Choose your password' }));
    await owner.getByLabel('Initial password', { exact: true }).fill(initialPassword);
    await owner.getByLabel('New password', { exact: true }).fill(ownerPassword);
    await responseTo(owner, '/api/account/password', () => owner.getByRole('button', { name: 'Save password and enter' }).click());
    await live(owner);
    let current = await state(owner); const originalGame = current.gameId;

    t.diagnostic('Naming the ship once and checking the header settings gear.');
    assert.equal(await owner.getByRole('tab', { name: 'Account', exact: true }).count(), 0);
    await owner.getByLabel('Ship name', { exact: true }).fill('Wayfarer');
    const named = await responseTo(owner, '/api/game/ship/settings', () => owner.getByRole('button', { name: 'Name ship and save', exact: true }).click());
    assert.equal(named.ship.customName, 'Wayfarer'); assert.equal(named.ship.nameAssigned, true);
    assert.equal(await owner.getByLabel('Ship name', { exact: true }).evaluate(input => input.readOnly), true);
    await owner.getByLabel('Center the map on my ship after arrival', { exact: true }).uncheck();
    await responseTo(owner, '/api/game/ship/settings', () => owner.getByRole('button', { name: 'Save navigation settings', exact: true }).click());
    await owner.getByLabel('Center the map on my ship after arrival', { exact: true }).check();
    await responseTo(owner, '/api/game/ship/settings', () => owner.getByRole('button', { name: 'Save navigation settings', exact: true }).click());
    await owner.getByRole('button', { name: 'Settings', exact: true }).click();
    await owner.getByRole('navigation', { name: 'Pilot settings' }).getByRole('button', { name: 'Account', exact: true }).click();
    await visible(owner.getByLabel('Current password', { exact: true }));
    await owner.getByRole('tab', { name: 'Map', exact: true }).click();

    t.diagnostic('Checking station keyboard navigation, focus, and skip links.');
    const stationTabs = owner.getByRole('tablist', { name: 'Ship stations' });
    const mapTab = stationTabs.getByRole('tab', { name: 'Map', exact: true });
    await mapTab.focus(); await mapTab.press('ArrowRight');
    const cargoTab = await selectedStation(owner, 'Cargo');
    assert.equal(await cargoTab.evaluate(element => element === document.activeElement), true);
    await cargoTab.press('End');
    const standingsTab = await selectedStation(owner, 'Standings');
    await standingsTab.press('ArrowRight');
    await selectedStation(owner, 'Map');
    await mapTab.press('Tab');
    assert.equal(await owner.getByRole('tabpanel', { name: 'Map', exact: true }).evaluate(element => element === document.activeElement), true);
    const skipStation = owner.getByRole('link', { name: 'Skip to ship station' });
    await skipStation.focus(); await skipStation.press('Enter');
    assert.equal(await owner.locator('#station-content').evaluate(element => element === document.activeElement), true);
    const focusStyle = await owner.locator('#station-content').evaluate(element => getComputedStyle(element).outlineStyle);
    assert.equal(focusStyle, 'solid');

    t.diagnostic('Checking viewport map privacy and stale-universe refusal.');
    const mapSession = await (await owner.request.get('/api/session')).json();
    const mapOptions = { headers: { 'X-Pilot-ID': mapSession.account.id } };
    const mapQuery = new URLSearchParams({ gameId: originalGame, x: '500', y: '500', width: '2000', height: '2000' });
    const viewportResponse = await owner.request.get('/api/game/map?' + mapQuery, mapOptions);
    assert.equal(viewportResponse.status(), 200);
    const viewport = await viewportResponse.json();
    assert.equal(viewport.gameId, originalGame);
    assert.deepEqual(viewport.map.sectors.map(s => s.number).sort((a, b) => a - b),
      [current.sector.number, ...current.sector.neighbors].sort((a, b) => a - b));
    assert.ok(viewport.map.sectors.every(s => s.planet === null && (s.visited || s.name === null)));
    const shipNode = current.map.sectors.find(s => s.number === current.sector.number);
    const tightQuery = new URLSearchParams({ gameId: originalGame, x: String(shipNode.x), y: String(shipNode.y), width: '.01', height: '.01' });
    const tightResponse = await owner.request.get('/api/game/map?' + tightQuery, mapOptions);
    assert.equal(tightResponse.status(), 200);
    const tightMap = (await tightResponse.json()).map;
    for (const neighbor of current.sector.neighbors) {
      assert.ok(tightMap.sectors.some(s => s.number === neighbor), 'Zoom must retain each directly connected sector');
      assert.ok(tightMap.connections.some(e => e.from === Math.min(current.sector.number, neighbor) && e.to === Math.max(current.sector.number, neighbor)),
        'Zoom must retain every link from the current sector');
    }
    mapQuery.set('gameId', randomUUID());
    assert.equal((await owner.request.get('/api/game/map?' + mapQuery, mapOptions)).status(), 409);

    t.diagnostic('Checking sector-only rendering, mouse-wheel zoom, and drag-to-pan.');
    const map = owner.locator('.map-surface svg'); await visible(map);
    assert.equal(await map.locator('.planet-ring').count(), 0);
    const initialView = await map.getAttribute('viewBox'), box = await map.boundingBox(); assert.ok(box);
    await owner.mouse.move(box.x + box.width * .65, box.y + box.height * .55);
    await owner.mouse.wheel(0, -180);
    await owner.waitForFunction(previous => document.querySelector('.map-surface svg')?.getAttribute('viewBox') !== previous, initialView);
    const zoomedView = await map.getAttribute('viewBox');
    assert.ok(Number(zoomedView.split(' ')[2]) < Number(initialView.split(' ')[2]));
    await owner.mouse.down();
    await owner.mouse.move(box.x + box.width * .65 + 50, box.y + box.height * .55 + 20, { steps: 5 });
    await owner.mouse.up();
    await owner.waitForFunction(previous => document.querySelector('.map-surface svg')?.getAttribute('viewBox') !== previous, zoomedView);
    const pannedView = await map.getAttribute('viewBox');
    assert.equal(pannedView.split(' ')[2], zoomedView.split(' ')[2]);

    t.diagnostic('Completing the guided trading round trip and first cargo upgrade through the UI.');
    const exchange = await command(owner, 'land', '/api/game/land');
    t.diagnostic('Checking the ten-commodity catalog, production information, and market search.');
    assert.equal(exchange.productionEconomy, true); assert.equal(exchange.commodities.length, 10);
    assert.ok(exchange.commodities.some(c => c.name === 'Food'));
    assert.ok(exchange.commodities.some(c => c.name === 'Machinery'));
    await owner.getByText('Commodities and supply chains', { exact: true }).click();
    await visible(owner.getByRole('heading', { name: 'Medicine', exact: true }));
    await owner.getByText('Commodities and supply chains', { exact: true }).click();
    await owner.getByRole('searchbox', { name: 'Find product' }).fill('machinery');
    await owner.waitForFunction(() => document.querySelectorAll('#planetary-exchange .commodity-select').length === 1);
    await visible(owner.locator('[data-commodity="equipment"]'));
    await owner.getByRole('searchbox', { name: 'Find product' }).fill('');
    await owner.waitForFunction(count => document.querySelectorAll('#planetary-exchange .commodity-select').length === count, exchange.markets.length);
    const commodityChoice = owner.getByRole('combobox', { name: 'Commodity', exact: true });
    await commodityChoice.selectOption('metals');
    await visible(owner.locator('tr.selected-market [data-commodity="metals"]'));
    const machineryRow = owner.locator('tr').filter({ has: owner.locator('[data-commodity="equipment"]') });
    await machineryRow.locator('td').nth(2).click();
    await visible(owner.locator('tr.selected-market [data-commodity="equipment"]'));
    assert.equal(await commodityChoice.inputValue(), 'equipment', 'Clicking a price cell must synchronize the commodity dropdown');
    t.diagnostic('Checking that an aggressive bid is countered, a good bid is accepted, and bargaining does not commit a trade.');
    await trade(owner, 'buy', 'equipment', 20, true);
    const neighbor = Math.min(...current.sector.neighbors);
    await command(owner, 'launch', '/api/game/launch');
    await command(owner, `jump ${neighbor}`, '/api/game/jumps');
    await visible(map);
    await owner.waitForFunction(() => {
      const svg = document.querySelector('.map-surface svg');
      const ship = svg?.querySelector('.current-node')?.getScreenCTM();
      const bounds = svg?.getBoundingClientRect();
      // SVG matrices use single precision. Check visible centering in screen pixels.
      return ship && bounds && Math.abs(bounds.x + bounds.width / 2 - ship.e) < .5 &&
        Math.abs(bounds.y + bounds.height / 2 - ship.f) < .5;
    });
    const arrivedView = (await map.getAttribute('viewBox')).split(' ');
    assert.deepEqual(arrivedView.slice(2), pannedView.split(' ').slice(2), 'Arrival centers the ship without changing zoom');
    await command(owner, 'land', '/api/game/land');
    t.diagnostic('Checking guide sale quantities and progress after a partial cargo sale.');
    const partialSale = await trade(owner, 'sell', 'equipment', 5);
    assert.equal(partialSale.tutorial.steps[2].complete, false);
    assert.equal(partialSale.tutorial.trade.commodity, 'equipment');
    assert.equal(partialSale.tutorial.trade.quantity, 15);
    const clearedEquipment = await trade(owner, 'sell', 'equipment', 15);
    assert.equal(clearedEquipment.tutorial.steps[2].complete, true);
    assert.equal(clearedEquipment.usedHolds, 0);
    await trade(owner, 'buy', 'ore', 20);
    await command(owner, 'launch', '/api/game/launch');
    await command(owner, 'jump 1', '/api/game/jumps');
    await command(owner, 'land', '/api/game/land');
    current = await trade(owner, 'sell', 'ore', 20);
    assert.ok(current.credits > 10_000); assert.equal(current.usedHolds, 0);
    await command(owner, 'shipyard');
    t.diagnostic('Checking all eight hulls and their SVG artwork in Terra shipyard.');
    await visible(owner.getByRole('heading', { name: 'Shipyard', exact: true }));
    await owner.waitForFunction(() => document.querySelectorAll('.shipyard-hull').length === 8);
    assert.equal(await owner.locator('.shipyard-hull').count(), 8);
    for (const hull of current.shipyard.hulls) {
      const art = owner.getByRole('img', { name: hull.name + ' spacecraft', exact: true });
      await art.scrollIntoViewIfNeeded();
      await owner.waitForFunction(name => Array.from(document.querySelectorAll('.shipyard-hull img')).some(img => img.alt === name && img.complete && img.naturalWidth > 0), hull.name + ' spacecraft');
    }
    await responseTo(owner, '/api/game/shipyard/quotes', () => owner.getByRole('button', { name: 'Preview cargo upgrade' }).click());
    await responseTo(owner, '/api/game/shipyard/purchases', () => owner.getByRole('button', { name: 'Confirm purchase', exact: true }).click());
    await command(owner, 'guide'); await visible(owner.getByRole('heading', { name: 'Training complete' }));
    assert.equal(await owner.locator('.guide-steps li.complete').count(), 6);
    t.diagnostic('Checking Terra banking, military purchases, and standing orders through the UI.');
    await command(owner, 'fleet');
    await visible(owner.getByRole('heading', { name: 'Terra bank', exact: true }));
    await owner.getByLabel('Bank amount', { exact: true }).fill('1000');
    await owner.getByRole('button', { name: 'Review deposit', exact: true }).click();
    await owner.waitForFunction(() => { const card = document.activeElement; const rect = card?.getBoundingClientRect(); return card?.id === 'fleet-review-bank-' && rect.top >= 0 && rect.bottom <= innerHeight; });
    const deposited = await responseTo(owner, '/api/game/fleet', () => owner.getByRole('button', { name: 'Confirm fleet order', exact: true }).click());
    assert.equal(deposited.bank, 1000);
    await visible(owner.locator('#fleet-review-bank-').getByRole('status'));
    await owner.getByRole('button', { name: 'Review withdrawal', exact: true }).click();
    await owner.waitForFunction(() => document.activeElement?.id === 'fleet-review-bank-');
    await owner.getByRole('button', { name: 'Cancel', exact: true }).click();
    await owner.waitForFunction(() => document.activeElement?.textContent === 'Review withdrawal');
    await owner.getByRole('button', { name: 'Review withdrawal', exact: true }).click();
    const withdrawn = await responseTo(owner, '/api/game/fleet', () => owner.getByRole('button', { name: 'Confirm fleet order', exact: true }).click());
    assert.equal(withdrawn.bank, 0);
    assert.equal(await owner.locator('.fleet-panel select').count(), 0);
    assert.equal(await owner.locator('.outfitter-table tbody tr:not(.fleet-review-row)').count(), 8);
    await owner.getByLabel('Fighters quantity', { exact: true }).fill('2');
    await owner.getByRole('button', { name: 'Review Fighters purchase', exact: true }).click();
    await owner.waitForFunction(() => document.activeElement?.id === 'fleet-review-outfitter-fighters');
    const reviewRow = owner.locator('.fleet-review-row');
    await visible(reviewRow.getByText(/Buy 2 Fighters for 300 CR/));
    const armed = await responseTo(owner, '/api/game/fleet', () => owner.getByRole('button', { name: 'Confirm fleet order', exact: true }).click());
    assert.equal(armed.fighters, 2);
    await owner.getByRole('radio', { name: 'Hold position', exact: true }).check();
    await owner.getByRole('button', { name: 'Review orders', exact: true }).click();
    const orders = await responseTo(owner, '/api/game/fleet', () => owner.getByRole('button', { name: 'Confirm fleet order', exact: true }).click());
    assert.equal(orders.order, 'hold');
    t.diagnostic('Checking contextual help and unambiguous surrender/retreat explanations.');
    assert.equal(await owner.getByLabel('Attempt escape at hull integrity', { exact: true }).count(), 0);
    const hullHelp = owner.getByRole('button', { name: 'About hull integrity', exact: true });
    await hullHelp.focus();
    try { await visible(owner.getByRole('tooltip').filter({ hasText: 'remaining structural condition' })); }
    catch (error) {
      const details = await owner.evaluate(() => ({ focused: document.activeElement?.getAttribute('aria-label') ?? document.activeElement?.id,
        tips: Array.from(document.querySelectorAll('.help-popover')).map(t => ({ text: t.textContent.slice(0,70), open: t.matches(':popover-open') })) }));
      throw new Error('Keyboard help failed: ' + JSON.stringify(details) + '; page errors: ' + pageErrors.join('; '), { cause: error });
    }
    await hullHelp.press('Escape');
    await owner.waitForFunction(() => !document.querySelector('.help-popover:popover-open'));
    await owner.getByRole('radio', { name: 'Surrender cargo', exact: true }).check();
    await owner.getByRole('button', { name: 'Review orders', exact: true }).click();
    const orderReview = owner.locator('#fleet-review-orders-');
    await visible(orderReview.getByText(/^Surrender cargo:/));
    assert.doesNotMatch(await orderReview.textContent(), /30%|threshold|retreat/i);
    await owner.getByRole('button', { name: 'Cancel', exact: true }).click();
    await owner.getByRole('radio', { name: 'Attempt retreat', exact: true }).check();
    await visible(owner.getByLabel('Attempt escape at hull integrity', { exact: true }));
    await owner.getByRole('button', { name: 'Review orders', exact: true }).click();
    await visible(orderReview.getByText(/30% of the hull remains/));
    await owner.getByRole('button', { name: 'Cancel', exact: true }).click();

    await command(owner, 'trade');
    const saved = await state(owner);
    await owner.reload(); await live(owner);
    const reloaded = await state(owner);
    for (const key of ['gameId', 'credits', 'capacity', 'sector', 'cargo', 'discoveredCount', 'landed']) assert.deepEqual(reloaded[key], saved[key], key);
    assert.equal(reloaded.capacity, 25);
    t.diagnostic('Checking recorded market prices from personally visited planets.');
    await responseTo(owner, '/api/game/market-notes', () => owner.getByRole('button', { name: 'Record prices in notebook', exact: true }).click());
    await command(owner, 'markets');
    await visible(owner.getByRole('heading', { name: 'Market notebook' }));
    await visible(owner.getByRole('cell', { name: '#1 / Terra', exact: true }));
    assert.equal(await owner.getByRole('combobox', { name: 'Product', exact: true }).locator('option').count(), 10);
    assert.equal(await owner.getByRole('combobox', { name: 'Product', exact: true }).inputValue(), 'equipment');
    assert.ok(await owner.locator('.notebook-panel tbody tr').count() >= 2);
    await command(owner, 'trade');

    t.diagnostic('Redeeming an invitation and checking independent pilots, live presence, and stale market offers.');
    await guest.goto('/'); await guest.getByRole('button', { name: 'I have an invitation' }).click();
    await guest.getByLabel('Pilot name', { exact: true }).fill(guestName);
    await guest.getByLabel('Password', { exact: true }).fill(guestPassword);
    await guest.getByLabel('Invitation token', { exact: true }).fill(invitation);
    await responseTo(guest, '/api/account/register', () => guest.getByRole('button', { name: 'Create account and enter' }).click());
    await live(guest); await live(owner);
    await visible(owner.locator('.live-strip').getByText(new RegExp(guestName)));
    const guestStart = await state(guest); assert.equal(guestStart.credits, 10_000); assert.equal(guestStart.capacity, 20);
    const guestNotebookSession = await (await guest.request.get('/api/session')).json();
    const privateNotes = await guest.request.get('/api/game/market-notes?' + new URLSearchParams({ gameId: originalGame, commodity: 'equipment' }),
      { headers: { 'X-Pilot-ID': guestNotebookSession.account.id } });
    assert.equal(privateNotes.status(), 200); assert.equal((await privateNotes.json()).notes.length, 0);
    assert.equal(guestStart.discoveredCount, 1); assert.equal(guestStart.gameId, originalGame);
    // An invitation cannot be claimed by a second browser after redemption.
    const reuseContext = await browser.newContext({ baseURL });
    try {
      const reuse = await page(reuseContext); await reuse.goto('/');
      await reuse.getByRole('button', { name: 'I have an invitation' }).click();
      await reuse.getByLabel('Pilot name', { exact: true }).fill('DuplicateInvite');
      await reuse.getByLabel('Password', { exact: true }).fill(guestPassword);
      await reuse.getByLabel('Invitation token', { exact: true }).fill(invitation);
      await responseTo(reuse, '/api/account/register', () => reuse.getByRole('button', { name: 'Create account and enter' }).click(), 409);
      await visible(reuse.getByRole('alert'));
    } finally { await reuseContext.close(); }
    await command(guest, 'land', '/api/game/land');
    await command(owner, 'buy equipment 1', '/api/game/trade-quotes');
    const beforeRejectedTrade = await state(owner);
    const guestPurchase = await trade(guest, 'buy', 'equipment', 1);
    const stock = guestPurchase.markets.find(item => item.commodity === 'equipment').stock;
    const ownerMarketRow = owner.locator('tbody tr').filter({ has: owner.locator('[data-commodity="equipment"]') });
    await visible(ownerMarketRow.getByText(`${stock} / ${guestPurchase.markets.find(item => item.commodity === 'equipment').capacity} in stock`, { exact: true }));
    const rejected = await responseTo(owner, '/api/game/trades', () => owner.getByRole('button', { name: 'Accept offer', exact: true }).click(), 409);
    assert.equal(rejected.code, 'quote_changed');
    assert.equal((await state(owner)).credits, beforeRejectedTrade.credits);
    await owner.reload(); await live(owner);
    const guestSession = await (await guest.request.get('/api/session')).json();
    const crossPilot = await owner.request.get('/api/game/state', { headers: { 'X-Pilot-ID': guestSession.account.id } });
    assert.equal(crossPilot.status(), 409);

    t.diagnostic('Disconnecting a browser and checking that missed updates reconcile without repeated trades.');
    const beforeOffline = await state(owner);
    await ownerContext.setOffline(true);
    await visible(owner.locator('.live-strip').getByText('Reconnecting', { exact: true }));
    const secondPurchase = await trade(guest, 'buy', 'equipment', 1);
    await ownerContext.setOffline(false); await live(owner);
    const afterOffline = await state(owner);
    assert.equal(afterOffline.credits, beforeOffline.credits); assert.deepEqual(afterOffline.cargo, beforeOffline.cargo);
    assert.equal(afterOffline.markets.find(item => item.commodity === 'equipment').stock,
      secondPurchase.markets.find(item => item.commodity === 'equipment').stock);

    t.diagnostic('Expiring a browser session and signing back in through the rendered login form.');
    await guestContext.clearCookies({ name: 'StarTours.Session' });
    await visible(guest.getByRole('heading', { name: 'Welcome, Captain' }));
    assert.equal(await guest.getByRole('heading', { name: 'Create your pilot account' }).count(), 0);
    assert.equal(await guest.locator('.telemetry').count(), 0);
    await login(guest, guestName, guestPassword); await live(guest);
    assert.equal((await state(guest)).usedHolds, 2);

    t.diagnostic('Restarting into a reset universe and checking both browsers reject old game context.');
    await fixture.stop();
    fixture.admin('reset', '--sectors', '250', '--confirm', originalGame);
    await fixture.start();
    await live(owner); await live(guest);
    const resetOwner = await state(owner), resetGuest = await state(guest);
    assert.notEqual(resetOwner.gameId, originalGame); assert.equal(resetGuest.gameId, resetOwner.gameId);
    const gameBadge = 'GAME ' + resetOwner.gameId.slice(0, 8).toUpperCase();
    for (const page of [owner, guest]) {
      await page.waitForFunction(id => document.querySelector('.workspace')?.getAttribute('data-game-id') === id, resetOwner.gameId);
      await command(page, 'map');
    }
    await visible(owner.locator('.map-panel').getByText(gameBadge, { exact: true }));
    await visible(guest.locator('.map-panel').getByText(gameBadge, { exact: true }));
    for (const reset of [resetOwner, resetGuest]) {
      assert.equal(reset.credits, 10_000); assert.equal(reset.capacity, 20); assert.equal(reset.discoveredCount, 1);
      assert.equal(reset.usedHolds, 0); assert.equal(reset.sector.number, 1);
    }
    // Exercise real keyboard submission too, once the preceding station has settled.
    await owner.locator('#command').fill('cargo'); await owner.locator('#command').press('Enter');
    await visible(owner.getByText('Cargo holds are empty.'));
    await owner.setViewportSize({ width: 390, height: 844 });
    const fits = await owner.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth + 1);
    assert.ok(fits, 'The narrow cockpit must not overflow horizontally.');
    await command(owner, 'map');
    await owner.setViewportSize({ width: 320, height: 740 });
    assert.ok(await owner.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth + 1),
      'The map and header must fit a 320-pixel viewport.');
    await visible(owner.getByRole('button', { name: 'Center map on your ship' }));
    assert.deepEqual(pageErrors, [], 'Uncaught browser JavaScript errors');
    t.diagnostic('All browser journey checks passed.');
  } catch (error) {
    await mkdir(resultDirectory, { recursive: true });
    for (let index = 0; index < pages.length; index++) {
      if (!pages[index].isClosed()) await pages[index].screenshot({ path: join(resultDirectory, `failure-${index}.png`), fullPage: true }).catch(() => {});
    }
    t.diagnostic('Failure screenshots, when available: ' + resultDirectory);
    throw error;
  } finally {
    await browser?.close();
    await fixture?.close();
  }
});
