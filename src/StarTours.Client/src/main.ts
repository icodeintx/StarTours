import { ChangeDetectionStrategy, Component, computed, ElementRef, provideZonelessChangeDetection, signal, ViewChild } from '@angular/core';
import { bootstrapApplication } from '@angular/platform-browser';
import { RoutePreview, travelRoute } from './auto-navigation';
import { HubConnectionBuilder, LogLevel } from '@microsoft/signalr';
import { LiveSession } from './live-session';
import { sessionRequest } from './session-request';
import { FleetReview } from './fleet-review';
import { HelpTip } from './help-tip';

interface Planet { name: string; products: { commodity: string; sellsToPlayer: boolean }[]; }
interface Sector { number: number; name: string; planet: Planet | null; neighbors: number[]; }
interface MapSector { number: number; name: string | null; visited: boolean; current: boolean; x: number; y: number; }
interface MapCamera { x: number; y: number; width: number; height: number; }
interface MapView { sectors: MapSector[]; connections: { from: number; to: number }[]; truncated: boolean; }
interface Cargo { commodity: string; quantity: number; }
interface CommodityInfo { id: string; name: string; description: string; consumerGood: boolean; outputPerBatch?: number; inputs: { commodity: string; quantity: number }[]; }
interface Market { commodity: string; side: 'buy' | 'sell'; stock: number; unitPrice: number; maximumQuantity: number; capacity?: number; rate?: number; activity?: string; inputs?: { commodity: string; quantity: number }[]; }
interface TradeQuote { gameId: string; sector: number; commodity: string; side: 'buy' | 'sell'; quantity: number; total: number; revision: number; offerToken: string; roundsRemaining: number; negotiationMessage: string | null; dealerRefused?: boolean; bargainingPausedUntil?: string | null; }
interface TradeRequest { gameId: string; requestId: string; sector: number; commodity: string; side: 'buy' | 'sell'; quantity: number; expectedTotal: number; expectedRevision: number; offerToken: string; }
interface ShipHull { id: string; name: string; startingHolds: number; maximumHolds: number; price: number; holdPrice: number; jumpEnergy: number; recoveryMinutes: number; role: string; description: string; fighterCapacity: number; marineCapacity: number; equipmentSlots: number; signature: number; }
interface FleetContact { id: string; vesselId: string; name: string; hull: string; threat: string; npc: boolean; protected: boolean; }
interface MilitaryItem { id: string; name: string; price: number; description: string; }
interface FleetView { gameId: string; vesselId: string; sector: number; bank: number; credits: number; fighters: number; marines: number; shields: number; armor: number; sensors: number; cloak: number; charge: number; cloaked: boolean; integrity: number; destroyed: boolean; order: string; retreatAt: number; protectionUntil: string | null; recoveryUntil: string | null; dockedUntil: string | null; fighterCapacity: number; marineCapacity: number; slots: number; maximumSlots: number; signature: number; atTerra: boolean; items: MilitaryItem[]; contacts: FleetContact[]; }
interface FleetOrder { gameId: string; requestId: string; action: string; sector: number; vesselId: string; item: string; quantity: number; target: string; order: string; retreatAt: number; }
interface ShipyardQuote { gameId: string; action: 'purchase' | 'upgrade'; hullId: string; quantity: number; expectedHull: string; expectedCapacity: number; expectedTotal: number; resultingCapacity: number; }
interface ShipyardRequest extends ShipyardQuote { requestId: string; }
class ApiError extends Error { constructor(message: string, readonly status: number, readonly code?: string) { super(message); } }
type Station = 'navigation' | 'trade' | 'shipyard' | 'cargo' | 'log' | 'guide' | 'standings' | 'notebook' | 'account' | 'ship' | 'fleet';
interface PilotAccount { id: string; username: string; isAdmin: boolean; suspended: boolean; mustChangePassword: boolean; }
interface Session { token: string; account: PilotAccount | null; bootstrapRequired: boolean; }
interface Tutorial { dismissed: boolean; complete: boolean; steps: { title: string; complete: boolean }[]; instruction: string; trade: { commodity: string; side: string; quantity: number; estimatedTotal: number } | null; }
interface MarketNote { sector: number; planet: string; commodity: string; side: string; unitPrice: number; stock: number; capacity: number; recordedAt: string; }
interface MarketNotePage { gameId: string; commodity: string; notes: MarketNote[]; nextAfterSector: number | null; }
interface HistoryItem { sequence: number; at: string; message: string; }
interface EventPage { gameId: string; items: HistoryItem[]; nextBefore: number | null; }
interface Standings { gameId: string; archived: boolean; valuedAt: string; entries: { rank: number; pilot: string; pilotId: string; credits: number; cargoValue: number; hullValue: number; upgradeValue: number; bank?: number; militaryValue?: number; netWorth: number }[]; }
interface GameState {
  gameId: string; startedAt: string; sectorCount: number; seed: number; sector: Sector;
  credits: number; capacity: number; energy: number; nextEnergyAt: string | null; discoveredCount: number; landed: boolean; canTrade: boolean; usedHolds: number; cargo: Cargo[]; markets: Market[];
  map: { sectors: MapSector[]; connections: { from: number; to: number }[]; truncated: boolean };
  commodities?: CommodityInfo[]; productionEconomy?: boolean;
  events: { at: string; message: string }[];
  ship: { hullId: string; name: string; maximumHolds: number; jumpEnergy: number; recoveryMinutes: number; customName?: string; centerMapOnArrival?: boolean; nameAssigned?: boolean; destroyed?: boolean; integrity?: number };
  shipyard: { available: boolean; hulls: ShipHull[] };
  tutorial: Tutorial;
}

@Component({
  selector: 'app-root', standalone: true, imports: [FleetReview, HelpTip], changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="app-shell" (click)="dismissSettings($event)" (keydown.escape)="closeSettings($event)">
      <a class="skip-link" href="#main-content">Skip to main content</a>
      @if (state()) { <a class="skip-link" href="#station-content">Skip to ship station</a><a class="skip-link" href="#command">Skip to command entry</a> }
      <header class="topbar">
        <div class="brand">STAR TOURS <small>COMMAND DECK</small></div>
        <div class="header-actions">@if (account(); as pilot) {
          <span class="pilot-name">{{ pilot.username }}</span>
          <div class="pilot-settings">
            <button id="pilot-settings-button" class="quiet settings-gear" type="button" aria-label="Settings" title="Settings"
              aria-controls="pilot-settings-menu" [attr.aria-expanded]="settingsOpen()" [class.active]="isSettingsPanel()" [disabled]="!state()" (click)="toggleSettings()">
              <svg viewBox="0 0 24 24" width="20" height="20" aria-hidden="true" focusable="false" fill="none" stroke="currentColor" stroke-width="1.6">
                <path d="m9.5 3-.6 2.3-1.5.9-2.3-.6-2.5 4.3 1.7 1.7v1.8l-1.7 1.7 2.5 4.3 2.3-.6 1.5.9.6 2.3h5l.6-2.3 1.5-.9 2.3.6 2.5-4.3-1.7-1.7v-1.8l1.7-1.7-2.5-4.3-2.3.6-1.5-.9-.6-2.3z"/><circle cx="12" cy="12.5" r="3"/>
              </svg>
            </button>
            @if (settingsOpen()) {
              <nav id="pilot-settings-menu" class="settings-menu" aria-label="Pilot settings">
                <button id="settings-my-ship" type="button" (click)="selectPanel('ship')">My Ship</button>
                <button type="button" (click)="selectPanel('account')">Account</button>
              </nav>
            }
          </div>
          <button class="quiet" (click)="logout()" [disabled]="busy()">Log out</button>
        }<span class="ship-name">{{ state()?.ship?.customName ? state()?.ship?.customName + ' · ' : '' }}{{ state()?.ship?.name ?? '' }}</span><button class="quiet" (click)="refresh()" [disabled]="busy()">Refresh</button></div>
      </header>
      <main id="main-content" tabindex="-1">
        @if (error()) { <div role="alert" class="notice error">{{ error() }} <button class="quiet" (click)="refresh()">Retry</button><button class="notice-close" (click)="error.set('')" aria-label="Dismiss error">&times;</button></div> }
        @if (message()) { <div role="status" class="notice">{{ message() }}<button class="notice-close" (click)="message.set('')" aria-label="Dismiss message">&times;</button></div> }
        @if (sessionReady() && !account()) {
          <section class="panel auth-panel"><span class="eyebrow">INVITATION-ONLY UNIVERSE</span><h1>{{ registering() ? 'Create your pilot account' : 'Welcome, Captain' }}</h1>
            @if (bootstrapRequired()) { <p class="setup-note">Administrator setup is required. Stop the server and run <code>dotnet run --project src/StarTours.Admin -- account bootstrap --username YourName</code>, then restart. The first account keeps the existing local pilot’s progress.</p> }
            <form (submit)="authenticate($event, username, password, invitation)">
              <label for="pilot-name">Pilot name<input #username id="pilot-name" name="username" autocomplete="username" required minlength="3" maxlength="24" pattern="[A-Za-z0-9_]+" [disabled]="busy()"></label>
              <label for="pilot-password">Password<input #password id="pilot-password" name="password" type="password" [attr.autocomplete]="registering() ? 'new-password' : 'current-password'" required maxlength="128" [disabled]="busy()"></label>
              <label for="pilot-invitation" [hidden]="!registering()">Invitation token<input #invitation id="pilot-invitation" name="invitation" autocomplete="off" [required]="registering()" maxlength="64" [disabled]="busy()"></label>
              @if (registering()) { <p class="market-help">Use 3–24 letters, numbers, or underscores for your name, and a password of 12–128 characters. Invitations are single use.</p> }
              <button class="flight-button" type="submit" [disabled]="busy() || bootstrapRequired()">{{ registering() ? 'Create account and enter' : 'Log in' }}</button>
              <button type="button" class="walk-away" (click)="registering.set(!registering())" [disabled]="busy()">{{ registering() ? 'I already have an account' : 'I have an invitation' }}</button>
            </form>
          </section>
        }
        @if (account()?.mustChangePassword) {
          <section class="panel auth-panel"><span class="eyebrow">ACCOUNT SECURITY</span><h1>Choose your password</h1><p class="market-help">Replace the initial password before entering the universe.</p>
            <form (submit)="changePassword($event, initialPassword, replacementPassword)"><label>Initial password<input #initialPassword type="password" autocomplete="current-password" required maxlength="128" [disabled]="busy()"></label><label>New password<input #replacementPassword type="password" autocomplete="new-password" required minlength="12" maxlength="128" [disabled]="busy()"></label><button class="flight-button" type="submit" [disabled]="busy()">Save password and enter</button></form>
          </section>
        }
        @if (state(); as game) {
          <h1 class="sr-only">Captain command deck</h1>
          @if (game.ship.destroyed) { <div class="battle-warning" role="alert">Your ship was destroyed. Bank deposits and discoveries are safe. <button (click)="selectPanel('fleet')">Commission a replacement at Terra</button></div> }
          <div class="live-strip" role="status"><span>{{ liveStatus() }}</span><span>{{ nearbyPilots().length ? 'In this sector: ' + nearbyPilots().join(', ') : 'Waiting for sector presence' }}</span></div>
          <section class="telemetry" aria-label="Ship telemetry">
            <div><span>SECTOR</span><strong>#{{ game.sector.number }}</strong><small>{{ game.sector.name }}</small></div>
            <div><span>CREDITS</span><strong>{{ format(game.credits) }} <i>CR</i></strong></div>
            <div><span>CARGO</span><strong>{{ game.usedHolds }} <i>/ {{ game.capacity }} holds</i></strong></div>
            <div><span>ENERGY</span><strong>{{ game.energy }} <i>/ 100</i></strong><small>{{ game.ship.jumpEnergy }} per jump &middot; +1 / {{ game.ship.recoveryMinutes }} min</small></div>
          </section>
          <div class="workspace" [attr.data-game-id]="game.gameId">
            <aside class="flight-rail" aria-label="Sector and flight controls">
              <section class="panel sector-panel">
                <span class="eyebrow">CURRENT SECTOR</span>
                <div class="sector-number">{{ game.sector.number }}<span> / {{ game.sector.name }}</span></div>
                <div class="planet-card"><span class="planet-icon" aria-hidden="true">&#9673;</span><div>
                  <strong>{{ game.sector.planet?.name ?? 'Deep space' }}</strong>
                  <small>{{ game.sector.planet ? 'Planetary exchange' : 'No planet detected in this sector' }}</small>
                </div></div>
                <div class="facts"><span>FLIGHT STATUS<strong>{{ game.landed ? 'Landed' : 'In space' }}</strong></span><span>CARGO CAPACITY<strong>{{ game.capacity }} holds</strong></span><span>SHIP CLASS<strong>{{ game.ship.name }}</strong></span></div>
                @if (game.sector.planet) {
                  <button class="flight-button" (click)="flight(game.landed ? 'launch' : 'land')" [disabled]="busy()">{{ game.landed ? 'Launch into space' : 'Land on ' + game.sector.planet.name }}</button>
                  <p class="muted flight-hint">{{ game.landed ? 'Launch before making a sector jump.' : 'Land to access the planetary exchange.' }}</p>
                }
              </section>

              <section class="panel return-panel" aria-label="Return to Terra">
                @if (routePreview(); as route) {
                  <span class="eyebrow">RETURN TO TERRA / SECTOR 1</span>
                  <p>{{ route.jumpCount }} jumps &middot; {{ route.energyCost }} energy total</p>
                  @if (autoTravelling()) {
                    <p class="route-status" role="status">{{ travelCancelled() ? 'Stopping...' : 'Auto-navigation active' }} &middot; {{ travelJumps() }} / {{ route.jumpCount }} jumps</p>
                    <button class="cancel-travel" (click)="cancelTravel()" [disabled]="travelCancelled()">Cancel travel</button>
                  } @else {
                    <p class="route-hint">{{ route.requiresLaunch ? 'Launch from the current planet, then follow this route.' : 'Follow this route through discovered sectors.' }} Arrive in space; landing is manual.</p>
                    @if (route.energyCost > game.energy) { <p class="route-warning">Only {{ game.energy }} energy available. Travel will stop when energy is insufficient.</p> }
                    <button class="flight-button" (click)="startReturn()" [disabled]="busy() || route.jumpCount === 0 || game.energy < game.ship.jumpEnergy">{{ route.requiresLaunch ? 'Launch and return to Terra' : 'Begin return to Terra' }}</button>
                    <button class="quiet dismiss-route" (click)="routePreview.set(null)" [disabled]="busy()">Dismiss preview</button>
                  }
                  <details class="route-details"><summary>View route</summary><ol>@for (sector of route.sectors; track $index) { <li [class.route-reached]="$index <= travelJumps()">Sector {{ sector }}</li> }</ol></details>
                } @else {
                  <button class="return-button" (click)="previewReturn()" [disabled]="busy() || game.sector.number === 1 || !!pendingTrade() || !!pendingShipyard()">{{ game.sector.number === 1 ? 'At Terra’s sector' : 'Return to Terra' }}</button>
                }
              </section>
              <section class="panel jump-panel"><div class="panel-title"><div><span class="eyebrow">WARP CONNECTIONS</span><h2>Available jumps</h2></div><span class="badge">{{ game.sector.neighbors.length }} ROUTES</span></div><p class="muted">{{ game.landed ? 'Launch from the planet to unlock jumps.' : 'Each jump uses ' + game.ship.jumpEnergy + ' travel energy.' }}</p><div class="jump-list">@for (number of game.sector.neighbors; track number) { <button class="jump-button" (click)="jump(number)" [disabled]="busy() || game.energy < game.ship.jumpEnergy || game.landed"><span><small>SECTOR</small><strong>{{ number }}</strong></span><span class="destination">{{ knownName(number) }}</span><span class="jump-arrow">↗</span></button> }</div></section>

              @if (!game.tutorial.dismissed && !game.tutorial.complete) {
                <button class="guide-shortcut" (click)="selectPanel('guide')">First trade guide <span>{{ completedSteps() }} / {{ game.tutorial.steps.length }}</span></button>
              }
            </aside>
            <div class="station">
              <p id="station-help" class="sr-only">Use Left and Right arrows, Home, or End to choose a station. Trade requires landing on a planet. The shipyard requires landing on Terra.</p>
              <div #stationTabs class="station-nav" role="tablist" aria-label="Ship stations" aria-describedby="station-help" (keydown)="stationKey($event, stationTabs)">
                @for (station of stations; track station.id) {
                  <button role="tab" [id]="'station-tab-' + station.id" [attr.data-station]="station.id"
                    aria-controls="station-content" [attr.aria-selected]="activePanel() === station.id"
                    [attr.tabindex]="activePanel() === station.id || isSettingsPanel() && station.id === 'navigation' ? 0 : -1" [disabled]="stationDisabled(station.id)"
                    [attr.title]="station.id === 'trade' && !game.canTrade ? 'Land on a planet to trade' : station.id === 'shipyard' && !game.shipyard.available ? 'Land on Terra to use the shipyard' : null"
                    (click)="selectPanel(station.id)">{{ station.label }}</button>
                }
              </div>
              <div class="station-content" id="station-content" role="tabpanel" tabindex="0" [attr.aria-labelledby]="(isSettingsPanel() ? 'settings-heading-' : 'station-tab-') + activePanel()">
                @switch (activePanel()) {
                  @case ('navigation') {
            <section class="panel map-panel">
              <div class="panel-title"><div><span class="eyebrow">NAVIGATION ARRAY</span><h2>Known space</h2></div><span class="badge">GAME {{ game.gameId.slice(0, 8).toUpperCase() }}</span></div>
              <div class="map-toolbar"><span><b class="legend current"></b>Your ship</span><span><b class="legend visited"></b>Charted</span><span><b class="legend unknown"></b>Unexplored</span><div class="zoom"><button (click)="changeMapZoom(zoom() + .25)" aria-label="Zoom in">+</button><button (click)="changeMapZoom(zoom() - .25)" aria-label="Zoom out">-</button><button (click)="centerMapOnShip()" aria-label="Center map on your ship">Center</button><button (click)="resetMapView()" aria-label="Reset map view">Reset</button></div></div>
              <div class="map-surface" [class.panning]="mapPanning()">
                <div class="map-grid"></div>
                <svg #mapSvg [attr.viewBox]="viewBox()" role="img" tabindex="0" aria-label="Sector map. Scroll to zoom, drag or use arrow keys to pan. Use the jump buttons to travel."
                  (wheel)="wheelMap($event, mapSvg)" (pointerdown)="beginMapPan($event, mapSvg)" (pointermove)="moveMapPan($event)"
                  (pointerup)="endMapPan($event)" (pointercancel)="endMapPan($event)" (lostpointercapture)="endMapPan($event)" (keydown)="mapKey($event)">
                  @for (edge of edges(); track edge.key) { <line [attr.x1]="edge.a.x" [attr.y1]="edge.a.y" [attr.x2]="edge.b.x" [attr.y2]="edge.b.y" [class.adjacent-edge]="edge.adjacent" [class.route-edge]="routeConnections().has(edge.key)" /> }
                  @for (node of displayedMap().sectors; track node.number) {
                    <g [attr.transform]="'translate(' + node.x + ',' + node.y + ')'" [class.route-node]="routePreview()?.sectors?.includes(node.number)" [class.current-node]="node.current" [class.visited-node]="node.visited" [class.neighbor-node]="game.sector.neighbors.includes(node.number)">
                      @if (node.current) { <circle r="22" class="ship-ring" /> }
                      <circle r="8" class="node" /><text y="-17" text-anchor="middle">{{ node.number }}</text>
                      @if (node.current) { <text y="37" text-anchor="middle" class="ship-label">YOU ARE HERE</text> }
                      <title>{{ node.visited ? node.name : 'Unexplored sector' }} — Sector {{ node.number }}</title>
                    </g>
                  }
                  @for (marker of neighborMarkers(); track marker.number) {
                    <g class="neighbor-marker" [class.visited-marker]="marker.visited" [attr.transform]="'translate(' + marker.x + ',' + marker.y + ')'">
                      <rect [attr.x]="-24 * marker.scale" [attr.y]="-12 * marker.scale" [attr.width]="48 * marker.scale" [attr.height]="24 * marker.scale" [attr.rx]="5 * marker.scale" vector-effect="non-scaling-stroke" />
                      <text text-anchor="middle" dominant-baseline="central" [style.font-size.px]="12 * marker.scale">{{ marker.number }}</text>
                      <title>{{ marker.visited ? 'Visited' : 'Unexplored' }} connected sector {{ marker.number }} is outside this view. Pan or zoom out to see it.</title>
                    </g>
                  }
                </svg>
                <span class="map-coordinate">SECTOR NETWORK / LIVE</span>
                <span class="map-tip">Scroll to zoom · Drag to pan{{ displayedMap().truncated ? " · Zoom in for more sectors" : "" }}</span>
              </div>
              <div class="map-footer"><span>{{ format(game.sectorCount) }} sectors · Seed {{ game.seed }}</span><span>{{ displayedMap().sectors.length }} visible · {{ displayedMap().connections.length }} connections</span></div>
              <div class="map-feedback" role="status" aria-live="polite">@if (mapLoading()) { <span>Loading map…</span> } @if (mapError()) { <span>{{ mapError() }}</span> <button (click)="loadMap()">Retry map</button> } @if (!mapLoading() && !mapError() && !displayedMap().sectors.length) { <span>No known sectors in this view. Use Center to find your ship.</span> }</div>
            </section>

                  }
                  @case ('trade') {
          @if (game.canTrade) {
            <section class="panel trading-panel" id="planetary-exchange">
              <div class="panel-title"><div><span class="eyebrow">PLANETARY EXCHANGE</span><h2>Trade with {{ game.sector.planet?.name }}</h2></div><span class="badge">SHIP LANDED</span></div>
              <div class="trade-layout"><div class="market-list">
                <p class="market-help">Each planet trades its own selection of products. Only the items listed here are available. One unit uses one cargo hold.</p>
                <div class="market-filters"><label>Find product<input #marketSearch type="search" placeholder="Name or activity" [value]="marketSearchText()" (input)="marketSearchText.set(marketSearch.value)"></label><label>Trade direction<select #marketDirection (change)="marketSide.set(marketDirection.value)"><option value="all">All products</option><option value="buy">Buy from planet</option><option value="sell">Sell to planet</option></select></label></div>
                <div class="market-scroll" tabindex="0" role="region" aria-label="Planetary exchange prices"><table><caption class="sr-only">Available products, planet trade direction, prices, stock, and your cargo</caption><thead><tr><th>Commodity</th><th>Planet</th><th>Next unit</th><th>Available</th><th>Your cargo</th><th>Planetary activity</th></tr></thead><tbody>
                  @for (market of filteredMarkets(); track market.commodity) {
                    <tr class="market-row" [class.market-row-disabled]="busy() || !!pendingTrade()" [class.selected-market]="selectedCommodity() === market.commodity" (click)="selectMarket(market.commodity)"><td><button class="commodity-select" [attr.data-commodity]="market.commodity" [attr.aria-pressed]="selectedCommodity() === market.commodity" [disabled]="busy() || !!pendingTrade()">{{ commodityName(market.commodity) }}</button></td><td [class.export]="market.side === 'buy'">{{ market.side === 'buy' ? 'Sells to you' : 'Buys from you' }}</td><td>{{ format(market.unitPrice) }} CR</td><td>{{ market.stock }} / {{ market.capacity ?? 200 }} {{ market.side === 'buy' ? 'in stock' : 'demand' }}</td><td>{{ owned(market.commodity) }}</td><td class="market-activity">{{ market.activity ?? "Local exchange" }}<small>{{ market.side === "buy" ? "Up to " + (market.rate ?? 1) + " / min" : "Demand follows local use" }}</small></td></tr>
                  }
                  @empty { <tr><td colspan="6">No products match this filter.</td></tr> }
                </tbody></table></div>
                <p class="market-help">{{ game.productionEconomy ? 'Repeated purchases raise prices; repeated sales lower offers. Local use restores demand over time, and slow background deliveries help factories recover even without other pilots. Delivering inputs speeds production.' : 'Prices adjust with supply and demand. This classic exchange recovers one unit per minute.' }}</p>
                @if (localMarketNews().length) { <aside class="market-bulletin" aria-label="Local market bulletin"><h3>Local market bulletin</h3><ul>@for (news of localMarketNews(); track news) { <li>{{ news }}</li> }</ul></aside> }
                <button class="quiet" (click)="recordMarketNotes()" [disabled]="busy() || !!tradeQuote()">Record prices in notebook</button>
                <details class="commodity-reference"><summary>Commodities and supply chains</summary><div class="commodity-catalog">@for (item of game.commodities ?? []; track item.id) { <article><h3>{{ item.name }}</h3><p>{{ item.description }}</p><small>{{ recipeText(item.id) }}</small></article> }</div></details>
              </div><div class="offer-panel">
                @if (!tradeQuote()) { <form (submit)="requestQuote($event)"><label>Commodity<select #commodity (change)="selectMarket(commodity.value)" [disabled]="busy()">@for (market of game.markets; track market.commodity) { <option [value]="market.commodity" [selected]="market.commodity === selectedCommodity()">{{ commodityName(market.commodity) }} - {{ market.side === 'buy' ? 'Buy' : 'Sell' }}</option> }</select></label>
                  <div class="quantity-controls">
                    <label for="trade-quantity">Quantity</label>
                    <div class="quantity-stepper">
                      <button type="button" (click)="adjustQuantity(-5)" [disabled]="busy() || maximumTradeQuantity() < 1 || quantity() <= 1" aria-label="Decrease trade quantity by five">−5</button>
                      <input #tradeQuantity id="trade-quantity" type="number" min="1" step="1" [max]="maximumTradeQuantity()" [value]="quantity()" (input)="setQuantity(tradeQuantity.value)" [disabled]="busy()">
                      <button type="button" (click)="adjustQuantity(5)" [disabled]="busy() || maximumTradeQuantity() < 1 || quantity() >= maximumTradeQuantity()" aria-label="Increase trade quantity by five">+5</button>
                    </div>
                    <div class="quantity-presets" role="group" aria-label="Quick trade quantities">
                      @for (amount of [5, 10, 15]; track amount) { <button type="button" (click)="chooseQuantity(amount)" [disabled]="busy() || amount > maximumTradeQuantity()" [attr.aria-pressed]="quantity() === amount" [attr.aria-label]="'Set trade quantity to ' + amount">{{ amount }}</button> }
                      <button type="button" (click)="chooseQuantity(maximumTradeQuantity())" [disabled]="busy() || maximumTradeQuantity() < 1" aria-label="Set trade quantity to the maximum available">Max</button>
                    </div>
                  </div>
                  <p class="market-help">You can {{ selectedMarket()?.side }} up to {{ selectedMarket()?.maximumQuantity ?? 0 }} units.</p>
                  <button class="flight-button" type="submit" [disabled]="busy() || quantity() < 1 || quantity() > (selectedMarket()?.maximumQuantity ?? 0)">Request offer</button>
                </form>
                }
                @if (tradeQuote(); as quote) {
                  <div class="trade-offer"><span class="eyebrow">PLANET'S OFFER</span><p>{{ quote.side === 'buy' ? 'Buy' : 'Sell' }} {{ quote.quantity }} {{ commodityName(quote.commodity) }}</p><strong>{{ format(quote.total) }} <small>CR {{ quote.side === 'buy' ? 'TO PAY' : 'TO RECEIVE' }}</small></strong>
                    @if (quote.negotiationMessage) { <p class="negotiation-response" role="status">{{ quote.negotiationMessage }}</p> }
                    @if (quote.roundsRemaining > 0 && !pendingTrade()) {
                      <form class="counteroffer-form" (submit)="counteroffer($event)"><label for="counteroffer">Your proposed total (CR)<input #counter id="counteroffer" type="number" min="1" step="1" [value]="proposedTotal()" (input)="setProposedTotal(counter.value)" [disabled]="busy()"></label>
                        <p class="market-help">{{ quote.side === 'buy' ? 'Offer less for the whole purchase.' : 'Ask for more for the whole sale.' }} Each planet bargains differently. {{ quote.roundsRemaining }} counteroffers remaining.</p>
                        <button class="counteroffer-button" type="submit" [disabled]="busy() || proposedTotal() < 1">Make counteroffer</button>
                      </form>
                    } @else if (quote.bargainingPausedUntil) { <p class="market-help">Bargaining resumes at {{ time(quote.bargainingPausedUntil) }}. You can accept this quoted price, request a fresh price, or trade another product.</p> }
                    @else if (quote.roundsRemaining === 0) { <p class="market-help">Final offer. Accept this total or walk away.</p> }
                    <p class="market-help">Offers expire after 5 minutes or when the market changes. No trade completes until you confirm.</p>
                    <button class="accept-offer" (click)="acceptTrade()" [disabled]="busy()">{{ pendingTrade() ? 'Retry same trade' : 'Accept offer' }}</button>
                    <button class="walk-away" (click)="walkAway()" [disabled]="busy() || !!pendingTrade()">Walk away</button>
                  </div>
                }
              </div></div>
            </section>
          }

                  }
                  @case ('shipyard') {
          @if (game.shipyard.available) {
            <section class="panel shipyard-panel" id="shipyard">
              <div class="panel-title"><div><span class="eyebrow">TERRA / SECTOR 1</span><h2>Shipyard</h2></div><span class="badge">{{ game.ship.name }}</span></div>
              <p class="muted">Ships replace your current hull at full price. There is no trade-in credit. All cargo, installed additional holds, fighters, marines, equipment, and your registered name transfer. Orders that cannot fit everything are refused without removing supplies.</p>
              <div class="shipyard-hulls">
                @for (hull of game.shipyard.hulls; track hull.id) {
                  <article class="shipyard-hull" [class.current-hull]="hull.id === game.ship.hullId">
                    <img class="hull-art" [src]="'ships/' + hull.id + '.svg'" [alt]="hull.name + ' spacecraft'" width="480" height="260" loading="lazy">
                    <span class="eyebrow">{{ hull.role }}</span><h3>{{ hull.name }}</h3><p class="hull-description">{{ hull.description }}</p>
                    <dl class="hull-specs"><div><dt>Cargo holds</dt><dd>{{ hull.startingHolds }} / {{ hull.maximumHolds }} max</dd></div><div><dt>Travel</dt><dd>{{ hull.jumpEnergy }} energy / jump</dd></div><div><dt>Recovery</dt><dd>+1 / {{ hull.recoveryMinutes }} min</dd></div><div><dt>Extra hold</dt><dd>{{ format(hull.holdPrice) }} CR</dd></div><div><dt>Fighters / marines</dt><dd>{{ hull.fighterCapacity }} / {{ hull.marineCapacity }}</dd></div><div><dt>Equipment slots<app-help-tip label="equipment slots" text="Each level of shields, armor, sensors, or cloak uses one slot. Fighters and marines have their own separate capacities." /></dt><dd>{{ hull.equipmentSlots }}</dd></div><div><dt>Detection signature</dt><dd>{{ hull.signature }}</dd></div></dl><strong>{{ format(hull.price) }} CR</strong>
                    <button class="flight-button" (click)="previewShipyard('purchase', hull.id, 1)" [disabled]="busy() || !!pendingShipyard() || hull.id === game.ship.hullId || hull.price > game.credits || !hullFits(hull)">{{ hull.id === game.ship.hullId ? 'Current ship' : !hullFits(hull) ? 'Supplies exceed capacity' : 'Preview purchase' }}</button>
                  </article>
                }
              </div>
              <form class="hold-upgrade" (submit)="previewUpgrade($event)"><label>Additional cargo holds<input #holds type="number" min="1" step="1" [max]="game.ship.maximumHolds - game.capacity" [value]="upgradeQuantity()" (input)="setUpgradeQuantity(holds.value)" [disabled]="busy() || !!pendingShipyard()"></label>
                <p class="muted">{{ format(currentHull()?.holdPrice ?? 0) }} CR per hold; current capacity {{ game.capacity }} / {{ game.ship.maximumHolds }}.</p>
                <button class="flight-button" type="submit" [disabled]="busy() || !!pendingShipyard() || upgradeQuantity() < 1 || upgradeQuantity() > game.ship.maximumHolds - game.capacity">Preview cargo upgrade</button>
              </form>
              @if (shipyardQuote(); as quote) {
                <div class="trade-offer" aria-live="polite"><span class="eyebrow">SHIPYARD ORDER</span><p>{{ quote.action === 'purchase' ? 'Replace ship with ' + hullName(quote.hullId) : 'Add ' + quote.quantity + ' cargo holds' }}</p><p>Capacity: {{ quote.expectedCapacity }} to {{ quote.resultingCapacity }} holds. All {{ game.usedHolds }} occupied holds and all compatible supplies transfer. Your registered name stays the same.</p><strong>{{ format(quote.expectedTotal) }} CR TO PAY</strong>
                  <button class="accept-offer" (click)="confirmShipyard()" [disabled]="busy()">{{ pendingShipyard() ? 'Retry same purchase' : 'Confirm purchase' }}</button>
                  <button class="walk-away" (click)="shipyardQuote.set(null)" [disabled]="busy() || !!pendingShipyard()">Cancel</button>
                </div>
              }
            </section>
          }

                  }
                  @case ('cargo') {
              <section class="panel cargo-panel"><span class="eyebrow">CARGO MANIFEST</span><h2>{{ game.usedHolds }} / {{ game.capacity }} holds occupied</h2><div class="cargo-meter"><b [style.width.%]="game.usedHolds * 100 / game.capacity"></b></div>
                @for (item of game.cargo; track item.commodity) { <div class="cargo-row"><span>{{ commodityName(item.commodity) }}</span><strong>{{ item.quantity }} units</strong></div> }
                @if (!game.cargo.length) { <p class="muted">Cargo holds are empty.</p> }
              </section>

                  }
                  @case ('log') {
                    <section class="panel log-panel"><div class="panel-title"><div><span class="eyebrow">SHIP SYSTEMS</span><h2>Captain's log</h2></div><button class="quiet" (click)="loadHistory()" [disabled]="historyLoading()">Latest events</button></div>
                      <p class="muted">Newest first. History is retained from this update onward; previously retained events are included.</p>
                      <div class="event-list" aria-live="polite">@for (event of history(); track event.sequence) { <div><time>{{ eventDate(event.at) }}</time><span>{{ event.message }}</span></div> }</div>
                      @if (historyLoading()) { <p class="muted" role="status">Loading history...</p> }
                      @else if (!history().length) { <p class="muted">No events to show yet.</p> }
                      @if (nextEventBefore() !== null) { <button class="history-more" (click)="loadHistory(true)" [disabled]="historyLoading()">Load older events</button> }
                    </section>
                  }
                  @case ('guide') {
                    <section class="panel guide-panel"><div class="panel-title"><div><span class="eyebrow">FIRST TRADE ROUTE</span><h2>{{ game.tutorial.complete ? 'Training complete' : 'Captain’s guide' }}</h2></div><span class="badge">{{ completedSteps() }} / {{ game.tutorial.steps.length }}</span></div>
                      <p class="guide-instruction" role="status">{{ game.tutorial.instruction }}</p>
                      @if (game.tutorial.trade; as trade) {
                        <div class="guide-trade"><p>{{ trade.side === 'buy' ? 'Buy' : 'Sell' }} {{ trade.quantity }} {{ commodityName(trade.commodity) }} &middot; estimated {{ format(trade.estimatedTotal) }} CR total</p><p class="market-help">Based on the current planet’s market. Request a fresh offer before accepting; prices can change.</p><button class="flight-button" (click)="prepareGuideTrade()" [disabled]="busy() || !!pendingTrade() || !!pendingShipyard()">Prepare trade offer</button></div>
                      }
                      <ol class="guide-steps">@for (step of game.tutorial.steps; track $index) { <li [class.complete]="step.complete"><span aria-hidden="true">{{ step.complete ? '✓' : $index + 1 }}</span>{{ step.title }}<small>{{ step.complete ? 'Complete' : 'Pending' }}</small></li> }</ol>
                      <p class="muted">Explore freely. The guide has no time limit and never performs or accepts a trade for you. Each trading milestone requires at least one unit in the listed location.</p>
                      <button class="quiet guide-preference" (click)="setGuideReminder(!game.tutorial.dismissed)" [disabled]="busy()">{{ game.tutorial.dismissed ? 'Show guide reminder' : 'Hide guide reminder' }}</button>
                    </section>
                  }
                  @case ('notebook') {
                    <section class="panel notebook-panel"><div class="panel-title"><div><span class="eyebrow">YOUR MARKET RECORDS</span><h2>Market notebook</h2></div></div>
                      <p class="muted">Prices recorded when you land or trade, and when you choose Record prices. These are dated observations, not live prices elsewhere. Bulk offers and bargaining can change your actual total.</p>
                      <div class="notebook-controls"><label>Product<select #notebookProduct (change)="chooseNotebookCommodity(notebookProduct.value)">@for (item of game.commodities ?? []; track item.id) { <option [value]="item.id" [selected]="item.id === notebookCommodity()">{{ item.name }}</option> }</select></label><button class="quiet" (click)="loadMarketNotes()" [disabled]="notebookLoading()">Refresh records</button></div>
                      <div class="market-scroll" tabindex="0" role="region" aria-label="Recorded market prices"><table><thead><tr><th>Sector / planet</th><th>Your trade</th><th>Recorded next unit</th><th>Recorded availability</th><th>Recorded</th></tr></thead><tbody>
                        @for (note of notebook()?.notes ?? []; track note.sector) { <tr><td>#{{ note.sector }} / {{ note.planet }}</td><td>{{ note.side === 'buy' ? 'Buy' : 'Sell' }} {{ commodityName(note.commodity) }}</td><td>{{ format(note.unitPrice) }} CR</td><td>{{ note.stock }} / {{ note.capacity }}</td><td>{{ eventDate(note.recordedAt) }}</td></tr> }
                        @empty { @if (!notebookLoading()) { <tr><td colspan="5">No prices recorded for this product yet. Land on planets to find trading opportunities.</td></tr> } }
                      </tbody></table></div>
                      @if (notebookLoading()) { <p class="muted" role="status">Loading market records...</p> }
                      @if (notebook()?.nextAfterSector !== null && notebook()?.nextAfterSector !== undefined) { <button class="history-more" (click)="loadMarketNotes(true)" [disabled]="notebookLoading()">Load more market records</button> }
                    </section>
                  }
                  @case ('standings') {
                    <section class="panel standings-panel"><div class="panel-title"><div><span class="eyebrow">CURRENT UNIVERSE</span><h2>Net-worth standings</h2></div><button class="quiet" (click)="loadStandings()" [disabled]="standingsLoading()">Refresh standings</button></div>
                      <p class="muted">Ranked by asset value across pilots in this universe. Your private flight history and discoveries stay with your account.</p>
                      @if (standings(); as board) {
                        <div class="standings-table" tabindex="0" role="region" aria-label="Pilot standings"><table><caption class="sr-only">Pilots ranked by net worth</caption><thead><tr><th>Rank</th><th>Pilot</th><th>Net worth</th></tr></thead><tbody>@for (pilot of board.entries; track pilot.rank) { <tr><td>#{{ pilot.rank }}</td><td>{{ pilot.pilot }}</td><td class="net-worth">{{ format(pilot.netWorth) }} CR</td></tr> }</tbody></table>
                          @for (pilot of board.entries; track pilot.rank) { <dl class="valuation"><div><dt>Credits</dt><dd>{{ format(pilot.credits) }} CR</dd></div><div><dt>Bank deposits</dt><dd>{{ format(pilot.bank ?? 0) }} CR</dd></div><div><dt>Military equipment</dt><dd>{{ format(pilot.militaryValue ?? 0) }} CR</dd></div><div><dt>Cargo book value</dt><dd>{{ format(pilot.cargoValue) }} CR</dd></div><div><dt>Hull book value</dt><dd>{{ format(pilot.hullValue) }} CR</dd></div><div><dt>Installed holds</dt><dd>{{ format(pilot.upgradeValue) }} CR</dd></div></dl> }
                        </div>
                        <p class="muted">Valued {{ eventDate(board.valuedAt) }}. Final standings are archived when an administrator resets the universe.</p>
                      }
                      @if (standingsLoading()) { <p class="muted" role="status">Loading standings...</p> }
                      <p class="muted">Book values use fixed commodity catalog prices, plus bank deposits, military equipment, hulls, and installed holds at catalog cost. These values measure assets and do not provide a resale or trade-in option.</p>
                    </section>
                  }
                  @case ('fleet') {
                    <section class="panel fleet-panel"><div class="panel-title"><div><span class="eyebrow">CAPTAIN'S SECURITY</span><h2>Fleet &amp; Bank</h2></div><button (click)="loadFleet()" [disabled]="busy()">Refresh contacts</button></div>
                      @if (fleet(); as vessel) {
                        <div class="fleet-body">
                          <dl class="ship-details"><div><dt>Hull integrity<app-help-tip label="hull integrity" text="The remaining structural condition of your ship. 100% is undamaged; 0% means destruction unless your standing order successfully preserves the ship. Repair at Terra." /></dt><dd>{{ vessel.integrity }}%</dd></div><div><dt>Bank at Terra<app-help-tip label="bank at terra" text="Credits deposited at Terra are protected from combat and ship destruction. Withdraw them at Terra before spending them." /></dt><dd>{{ format(vessel.bank) }} CR</dd></div><div><dt>Fighters<app-help-tip label="fighters" text="Fighters attack other ships and defend yours automatically, even while you are offline. Lost fighters must be replaced at Terra." /></dt><dd>{{ vessel.fighters }} / {{ vessel.fighterCapacity }}</dd></div><div><dt>Marines<app-help-tip label="marines" text="Marines resist boarding and help capture cargo. Boarding succeeds when surviving attackers have more marines than the defenders." /></dt><dd>{{ vessel.marines }} / {{ vessel.marineCapacity }}</dd></div><div><dt>Equipment slots</dt><dd>{{ vessel.slots }} / {{ vessel.maximumSlots }}</dd></div><div><dt>Shields / armor<app-help-tip label="shields / armor" text="Both reduce hull damage during combat. The displayed numbers are installed device levels, each with a maximum of three." /></dt><dd>{{ vessel.shields }} / {{ vessel.armor }}</dd></div><div><dt>Sensors / cloak<app-help-tip label="sensors / cloak" text="Sensors improve detection of hidden ships. Cloaking reduces detection but needs power; larger hulls are easier to find. Each device has up to three levels." /></dt><dd>{{ vessel.sensors }} / {{ vessel.cloak }}</dd></div><div><dt>Cloak reserve<app-help-tip label="cloak reserve" text="Each power cell supplies 15 minutes of concealment, including time offline. Jumping, landing, or attacking breaks concealment. Refill at Terra." /></dt><dd>{{ vessel.charge }} cells {{ vessel.cloaked ? '(active)' : '(inactive)' }}</dd></div></dl>
                          @if (vessel.protectionUntil) { <p class="market-help">Beginner protection until {{ eventDate(vessel.protectionUntil) }}. Initiating combat ends your protection.</p> }
                          @if (vessel.recoveryUntil) { <p class="market-help">Recovery protection until {{ eventDate(vessel.recoveryUntil) }}. Initiating combat ends it.</p> }
                          @if (vessel.dockedUntil) { <p class="market-help">Safe docking until {{ eventDate(vessel.dockedUntil) }}. Launching ends your reservation.</p> }
                          @if (vessel.destroyed) {
                            <h3>Commission a replacement</h3><p>Your ship and onboard supplies were lost. A replacement Courier costs 2,500 CR from bank reserves. If your reserves cannot cover it, emergency recovery provides a Courier and 1,000 CR. Discoveries remain; choose a permanent name for the new ship.</p>
                            <button class="flight-button" (click)="prepareFleet('replace')" [disabled]="fleetBlocked()">Review replacement</button>
                            <app-fleet-review [id]="fleetAnchor('replace', '')" tabindex="-1" [summary]="fleetReview('replace', '')" [feedback]="fleetFeedbackFor('replace', '')" [failed]="fleetFeedbackError('replace', '')" [busy]="busy()" [pending]="!!pendingFleet()" (confirmOrder)="confirmFleet()" (cancelOrder)="cancelFleet()" />
                          } @else {
                            <h3>Standing orders</h3><p class="market-help">Defenses operate even at zero energy and while you are offline. Choose one response below. Retreat attempts an escape, surrender preserves the hull while risking supplies, and holding position commits your ship to the fight.</p>
                            <div class="fleet-table-scroll" role="region" aria-label="Defensive orders" tabindex="0"><table class="fleet-table defense-table"><caption>Choose how your ship responds to an attack</caption><thead><tr><th scope="col">Order</th><th scope="col">Response</th><th scope="col">Saved setting</th></tr></thead><tbody>
                              @for (order of defenseOrders; track order.id) {
                                <tr [class.selected-defense]="defenseDraft() === order.id" (click)="selectDefense(order.id)"><th scope="row"><label class="defense-choice"><input type="radio" name="defensive-order" [value]="order.id" [checked]="defenseDraft() === order.id" [attr.aria-label]="order.name" (change)="selectDefense(order.id)" [disabled]="fleetBlocked()">{{ order.name }}</label><app-help-tip [label]="order.name" [text]="order.description" /></th><td>{{ order.description }}</td><td><span class="saved-order">{{ vessel.order === order.id ? 'Active' : '' }}</span></td></tr>
                              }
                            </tbody></table></div>
                            <div class="fleet-controls">@if (defenseDraft() === 'retreat') { <div class="retreat-setting"><div class="fleet-field-title"><label for="retreat-threshold">Attempt escape at hull integrity</label><app-help-tip label="retreat threshold" text="This is the hull condition remaining after an attack. At 30%, your ship attempts escape when 30% or less of its hull remains. Higher values attempt escape sooner. Escape needs enough energy for one jump." /></div><div class="retreat-percentage"><input id="retreat-threshold" type="number" min="10" max="90" step="1" [value]="retreatDraft()" (input)="retreatDraft.set(+$any($event.target).value); invalidateFleetProposal('orders')" [disabled]="fleetBlocked()"><span>% remaining</span></div><p class="market-help">30% means 30% of your hull remains. Higher values attempt escape sooner; one jump of energy is required.</p></div> }<button (click)="prepareFleet('orders', '', 0, '', defenseDraft(), defenseDraft() === 'retreat' ? retreatDraft() : vessel.retreatAt)" [disabled]="fleetBlocked() || defenseDraft() === 'retreat' && !validRetreat()">Review orders</button></div>
                            <app-fleet-review [id]="fleetAnchor('orders', '')" tabindex="-1" [summary]="fleetReview('orders', '')" [feedback]="fleetFeedbackFor('orders', '')" [failed]="fleetFeedbackError('orders', '')" [busy]="busy()" [pending]="!!pendingFleet()" (confirmOrder)="confirmFleet()" (cancelOrder)="cancelFleet()" />
                            @if (vessel.atTerra) {
                              <h3>Terra bank</h3><p class="market-help">Deposits are protected from combat. Only onboard credits can be spent away from the bank.</p>
                              <div class="bank-balances"><div><span>Onboard credits</span><strong>{{ format(vessel.credits) }} CR</strong></div><div><span>Protected deposits</span><strong>{{ format(vessel.bank) }} CR</strong></div></div>
                              <div class="fleet-controls"><label>Bank amount<input #bankAmount type="number" min="1" step="1" value="1000" (input)="invalidateFleetProposal('bank')" [disabled]="fleetBlocked()"></label><button (click)="prepareFleet('deposit', '', +bankAmount.value)" [disabled]="fleetBlocked()">Review deposit</button><button (click)="prepareFleet('withdraw', '', +bankAmount.value)" [disabled]="fleetBlocked()">Review withdrawal</button></div>
                              <app-fleet-review [id]="fleetAnchor('bank', '')" tabindex="-1" [summary]="fleetReview('bank', '')" [feedback]="fleetFeedbackFor('bank', '')" [failed]="fleetFeedbackError('bank', '')" [busy]="busy()" [pending]="!!pendingFleet()" (confirmOrder)="confirmFleet()" (cancelOrder)="cancelFleet()" />
                              <h3>Terra military outfitter</h3><p class="market-help">All military purchases, repairs, and replenishment take place here. Device levels use equipment slots; fighters and marines have separate limits.</p>
                              <div class="fleet-table-scroll" role="region" aria-label="Military outfitter" tabindex="0"><table class="fleet-table outfitter-table"><caption>Military supplies and repairs</caption><thead><tr><th scope="col">Supply</th><th scope="col">Owned / limit</th><th scope="col">Unit price</th><th scope="col">Quantity</th><th scope="col">Total</th><th scope="col">Order</th></tr></thead><tbody>
                                @for (item of vessel.items; track item.id) {
                                  <tr><th scope="row"><strong>{{ item.name }}</strong><app-help-tip [label]="item.name" [text]="supplyHelp(item)" /><p>{{ item.description }}</p></th><td>{{ supplyOwned(item.id) }}</td><td class="fleet-price">{{ format(item.price) }} CR</td><td><input class="supply-quantity" type="number" min="1" step="1" [max]="supplyMaximum(item)" [value]="supplyQuantity(item)" [attr.aria-label]="item.name + ' quantity'" (input)="setSupplyQuantity(item.id, $any($event.target).value)" [disabled]="fleetBlocked() || supplyMaximum(item) === 0"><small>{{ supplyMaximum(item) ? 'Up to ' + supplyMaximum(item) : supplyUnavailable(item) }}</small></td><td class="fleet-price">{{ format(item.price * supplyQuantity(item)) }} CR</td><td><button (click)="prepareFleet('buy', item.id, supplyQuantity(item))" [attr.aria-label]="'Review ' + item.name + ' purchase'" [disabled]="fleetBlocked() || !validSupplyQuantity(item)">Review purchase</button></td></tr>
                                  @if (fleetReview('outfitter', item.id) || fleetFeedbackFor('outfitter', item.id)) { <tr class="fleet-review-row"><td colspan="6"><app-fleet-review [id]="fleetAnchor('outfitter', item.id)" tabindex="-1" [summary]="fleetReview('outfitter', item.id)" [feedback]="fleetFeedbackFor('outfitter', item.id)" [failed]="fleetFeedbackError('outfitter', item.id)" [busy]="busy()" [pending]="!!pendingFleet()" (confirmOrder)="confirmFleet()" (cancelOrder)="cancelFleet()" /></td></tr> }
                                }
                              </tbody></table></div>
                              <h3>Safe docking<app-help-tip label="safe docking" text="A paid reservation protects a parked ship at Terra until it expires. Launching ends the reservation immediately. Simply landing does not purchase safe docking." /></h3><p class="market-help">{{ format(dockPrice()) }} CR per day. Protected while the reservation lasts; launching ends it.</p><button (click)="prepareFleet('dock', '', 1)" [disabled]="fleetBlocked() || !!vessel.dockedUntil">Review one day of safe docking</button>
                              <app-fleet-review [id]="fleetAnchor('dock', '')" tabindex="-1" [summary]="fleetReview('dock', '')" [feedback]="fleetFeedbackFor('dock', '')" [failed]="fleetFeedbackError('dock', '')" [busy]="busy()" [pending]="!!pendingFleet()" (confirmOrder)="confirmFleet()" (cancelOrder)="cancelFleet()" />
                            } @else { <p class="market-help">Return and land on Terra for banking, military supplies, repairs, and safe docking.</p> }
                            @if (!game.landed) {
                              <h3>Concealment &amp; sensors</h3><p class="market-help">Cloaks consume one power cell every 15 minutes, including offline. Larger ships are easier to detect. Moving, landing, and attacking break concealment. An active scan costs 2 energy; repeated sweeps retain the same result for five minutes.</p>
                              <div class="fleet-controls"><button (click)="prepareFleet(vessel.cloaked ? 'decloak' : 'cloak')" [disabled]="fleetBlocked()">{{ vessel.cloaked ? 'Review decloak' : 'Review cloak activation' }}</button><button (click)="prepareFleet('scan')" [disabled]="fleetBlocked()">Review active scan</button></div>
                              <app-fleet-review [id]="fleetAnchor('sensors', '')" tabindex="-1" [summary]="fleetReview('sensors', '')" [feedback]="fleetFeedbackFor('sensors', '')" [failed]="fleetFeedbackError('sensors', '')" [busy]="busy()" [pending]="!!pendingFleet()" (confirmOrder)="confirmFleet()" (cancelOrder)="cancelFleet()" />
                            }
                            <h3>Detected ships in this sector</h3><p class="market-help">Threat assessments are approximate. An attack costs 5 energy, ends your protection, and may destroy either ship. Paid safe docking protects your ship at Terra.</p>
                            <div class="detected-ships">@for (contact of vessel.contacts; track contact.id) { <article><h4>{{ contact.name }}</h4><p>{{ contact.hull }} · {{ contact.npc ? 'Independent vessel' : 'Captain' }} · {{ contact.threat }}</p><button (click)="prepareFleet('attack', contact.vesselId, 0, contact.id)" [disabled]="fleetBlocked() || game.landed || contact.protected">{{ contact.protected ? 'Protected' : 'Review attack' }}</button><app-fleet-review [id]="fleetAnchor('combat', contact.id)" tabindex="-1" [summary]="fleetReview('combat', contact.id)" [feedback]="fleetFeedbackFor('combat', contact.id)" [failed]="fleetFeedbackError('combat', contact.id)" [busy]="busy()" [pending]="!!pendingFleet()" (confirmOrder)="confirmFleet()" (cancelOrder)="cancelFleet()" /></article> } @empty { <p>No ships detected. Cloaked ships may remain unseen.</p> }</div>
                          }
                        </div>
                      } @else { <p class="muted">Loading ship systems and local contacts…</p> }
                    </section>
                  }
                  @case ('ship') {
                    <section class="panel ship-settings-panel">
                      <div class="panel-title"><div><span class="eyebrow">MY SHIP</span><h2 id="settings-heading-ship">{{ game.ship.customName || game.ship.name }}</h2></div><span class="badge">{{ game.ship.name }}</span></div>
                      <div class="ship-settings-body"><img class="owned-hull-art" [src]="'ships/' + game.ship.hullId + '.svg'" [alt]="game.ship.name + ' spacecraft'" width="480" height="260">
                        <dl class="ship-details">
                          <div><dt>Hull</dt><dd>{{ game.ship.name }}</dd></div>
                          <div><dt>Cargo</dt><dd>{{ game.usedHolds }} / {{ game.capacity }} holds</dd></div>
                          <div><dt>Hull cargo limit</dt><dd>{{ game.ship.maximumHolds }} holds</dd></div>
                          <div><dt>Energy</dt><dd>{{ game.energy }} / 100</dd></div>
                          <div><dt>Jump cost</dt><dd>{{ game.ship.jumpEnergy }} energy</dd></div>
                          <div><dt>Recovery</dt><dd>1 energy / {{ game.ship.recoveryMinutes }} min</dd></div>
                        </dl>
                        <form class="ship-settings-form" (submit)="saveShipSettings($event)">
                          <label for="ship-name">Ship name<input id="ship-name" name="shipName" required minlength="1" maxlength="32" [readOnly]="game.ship.nameAssigned === true" autocomplete="off" [value]="shipNameDraft()" (input)="shipNameDraft.set($any($event.target).value)" [disabled]="busy() || autoTravelling()" aria-describedby="ship-name-help"></label>
                          <p id="ship-name-help" class="market-help">{{ game.ship.nameAssigned ? 'This name is permanent for this vessel, including hull purchases and upgrades.' : 'Choose 1–32 characters. Once saved, the name stays with this vessel. A replacement after destruction or a new universe permits a new name.' }}</p>
                          <label class="setting-checkbox"><input type="checkbox" [checked]="centerMapDraft()" (change)="centerMapDraft.set($any($event.target).checked)" [disabled]="busy() || autoTravelling()">Center the map on my ship after arrival</label>
                          <p class="market-help">Keeps your current zoom level. Your navigation preference follows your pilot across sessions and universe resets.</p>
                          <button class="flight-button" type="submit" [disabled]="busy() || autoTravelling()">{{ game.ship.nameAssigned ? 'Save navigation settings' : 'Name ship and save' }}</button>
                        </form>
                        <p class="muted">Visit the Shipyard on Terra to buy a hull or add cargo holds.</p>
                      </div>
                    </section>
                  }
                  @case ('account') {
                    <section class="panel account-panel"><div class="panel-title"><div><span class="eyebrow">PILOT ACCOUNT</span><h2 id="settings-heading-account">{{ account()?.username }}</h2></div><span class="badge">{{ account()?.isAdmin ? 'ADMINISTRATOR' : 'PILOT' }}</span></div>
                      <p class="muted">Change your password below. Other sessions will be signed out. Invitations and account recovery are managed through the administrator CLI.</p>
                      <form class="password-form" (submit)="changePassword($event, currentPassword, nextPassword)"><label>Current password<input #currentPassword type="password" autocomplete="current-password" required maxlength="128" [disabled]="busy()"></label><label>New password<input #nextPassword type="password" autocomplete="new-password" required minlength="12" maxlength="128" [disabled]="busy()"></label><button class="flight-button" type="submit" [disabled]="busy()">Change password</button></form>
                    </section>
                  }
                }
              </div>
            </div>
          </div>
          <form class="command-line" (submit)="submitCommand($event, command)"><label for="command">CAPTAIN &gt;</label><input #command id="command" aria-label="Captain command" autocomplete="off" spellcheck="false" placeholder="Commands: jump 72, land, launch, planet, trade, help" [disabled]="busy() && !autoTravelling()"><button type="submit" [disabled]="busy() && !autoTravelling()">EXECUTE ↵</button></form>
        } @else if ((!sessionReady() || account() && !account()?.mustChangePassword) && !error()) { <div class="loading" role="status">Establishing navigation link.</div> }
      </main>
    </div>
  `
})
class App {
  readonly liveStatus = signal('Connecting');
  readonly nearbyPilots = signal<string[]>([]);
  private readonly liveSession = new LiveSession(
    () => new HubConnectionBuilder().withUrl('/hubs/game', { timeout: 15_000 })
      .withAutomaticReconnect([0, 2000, 5000, 10000]).configureLogging(LogLevel.None).build(),
    {
      busy: () => this.busy(),
      validate: async () => { await this.readSession(); return this.account()?.mustChangePassword ? null : this.account()?.id ?? null; },
      refresh: reconnected => this.reconcileLive(reconnected),
      interrupted: () => { this.travelCancelled.set(true); this.routePreview.set(null); },
      status: value => this.liveStatus.set(value),
      presence: value => {
        const game = this.state();
        if (!value || !game) { this.nearbyPilots.set([]); return; }
        this.nearbyPilots.set(value.gameId === game.gameId && value.sector === game.sector.number ? value.pilots : []);
      }
    });
  private readonly liveTimer = setInterval(() => { void this.liveTick(); }, 1000);
  readonly account = signal<PilotAccount | null>(null);
  readonly sessionReady = signal(false);
  readonly bootstrapRequired = signal(false);
  readonly registering = signal(false);
  readonly routePreview = signal<RoutePreview | null>(null);
  readonly autoTravelling = signal(false);
  readonly travelCancelled = signal(false);
  readonly travelJumps = signal(0);
  readonly routeConnections = computed(() => {
    const sectors = this.routePreview()?.sectors ?? [];
    return new Set(sectors.slice(1).map((next, i) => `${Math.min(sectors[i], next)}-${Math.max(sectors[i], next)}`));
  });
  readonly activePanel = signal<Station>('navigation');
  readonly settingsOpen = signal(false);
  readonly shipNameDraft = signal('');
  readonly centerMapDraft = signal(true);
  isSettingsPanel() { return this.activePanel() === 'ship' || this.activePanel() === 'account'; }
  toggleSettings() {
    if (!this.state()) return;
    this.settingsOpen.update(open => !open);
    if (this.settingsOpen()) queueMicrotask(() => document.getElementById('settings-my-ship')?.focus());
  }
  dismissSettings(event: Event) {
    if (!(event.target as Element | null)?.closest?.('.pilot-settings')) this.settingsOpen.set(false);
  }
  closeSettings(event?: Event) {
    if (!this.settingsOpen()) return;
    event?.preventDefault(); this.settingsOpen.set(false);
    document.getElementById('pilot-settings-button')?.focus();
  }
  async saveShipSettings(event?: Event) {
    event?.preventDefault(); const game = this.state();
    if (!game || this.busy() || this.autoTravelling()) return;
    this.beginAction(); this.error.set(''); this.message.set('');
    try {
      this.applyState(await this.api<GameState>('/api/game/ship/settings', { gameId: game.gameId, name: game.ship.nameAssigned ? null : this.shipNameDraft(), centerMapOnArrival: this.centerMapDraft() }), false);
      this.shipNameDraft.set(this.state()?.ship.customName ?? '');
      this.message.set('Ship settings saved.');
    } catch (error) { this.error.set(error instanceof Error ? error.message : 'Could not save ship settings.'); }
    finally { this.busy.set(false); }
  }
  readonly history = signal<HistoryItem[]>([]);
  readonly nextEventBefore = signal<number | null>(null);
  readonly historyLoading = signal(false);
  readonly standings = signal<Standings | null>(null);
  readonly standingsLoading = signal(false);
  readonly completedSteps = computed(() => this.state()?.tutorial.steps.filter(step => step.complete).length ?? 0);
  readonly Math = Math;
  readonly state = signal<GameState | null>(null);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly message = signal('');
  readonly zoom = signal(1);
  readonly mapCamera = signal<MapCamera | null>(null);
  readonly mapPanning = signal(false);
  private readonly viewportMap = signal<MapView | null>(null);
  readonly mapLoading = signal(false);
  readonly mapError = signal('');
  readonly displayedMap = computed<MapView>(() => {
    const game = this.state(), map = this.viewportMap() ?? game?.map;
    if (!game || !map) return { sectors: [], connections: [], truncated: false };
    // Refresh the local jump network immediately on travel, before a new viewport read completes.
    const pinned = new Set([game.sector.number, ...game.sector.neighbors]);
    const local = game.map.sectors.filter(n => pinned.has(n.number));
    const sectors = [...map.sectors.filter(n => !pinned.has(n.number)).slice(0, 200 - local.length), ...local]
      .map(n => ({ ...n, current: n.number === game.sector.number }));
    const visible = new Set(sectors.map(n => n.number));
    const connections = new Map([...map.connections, ...game.sector.neighbors.map(n => ({
      from: Math.min(game.sector.number, n), to: Math.max(game.sector.number, n)
    }))].filter(e => visible.has(e.from) && visible.has(e.to)).map(e => [`${e.from}-${e.to}`, e]));
    return { ...map, sectors, connections: [...connections.values()] };
  });
  private mapTimer: ReturnType<typeof setTimeout> | undefined;
  private mapRequest = 0;
  private mapAbort: AbortController | undefined;
  private mapDrag: { pointerId: number; svg: SVGSVGElement; clientX: number; clientY: number;
    x: number; y: number; a: number; b: number; c: number; d: number } | null = null;
  readonly notebook = signal<MarketNotePage | null>(null);
  readonly notebookCommodity = signal('equipment');
  readonly notebookLoading = signal(false);
  private notebookRequest = 0;
  readonly localMarketNews = computed(() => {
    if (!this.state()?.productionEconomy) return [];
    return (this.state()?.markets ?? []).flatMap(m => {
      const name = this.commodityName(m.commodity);
      if (m.side === 'buy' && m.activity?.startsWith('Waiting')) return [name + ': ' + m.activity + '. Imports can restart production.'];
      if (m.side === 'buy' && m.stock < (m.capacity ?? 200) / 5) return [name + ': local supply is running low.'];
      if (m.side === 'sell' && m.stock > (m.capacity ?? 200) * .85) return [name + ': the planet has strong remaining demand.'];
      return [];
    }).slice(0, 4);
  });
  readonly marketSearchText = signal('');
  readonly marketSide = signal('all');
  readonly filteredMarkets = computed(() => {
    const search = this.marketSearchText().trim().toLowerCase(), side = this.marketSide();
    return (this.state()?.markets ?? []).filter(m => (side === 'all' || m.side === side) &&
      (!search || (this.commodityName(m.commodity) + ' ' + (m.activity ?? '')).toLowerCase().includes(search)));
  });
  readonly selectedCommodity = signal('equipment');
  readonly quantity = signal(1);
  readonly proposedTotal = signal(0);
  readonly tradeQuote = signal<TradeQuote | null>(null);
  readonly pendingTrade = signal<TradeRequest | null>(null);
  readonly upgradeQuantity = signal(5);
  readonly shipyardQuote = signal<ShipyardQuote | null>(null);
  readonly pendingShipyard = signal<ShipyardRequest | null>(null);
  readonly defenseOrders = [
    { id: 'retreat', name: 'Attempt retreat', description: 'After an attack, attempt an adjacent-sector escape at your chosen remaining hull percentage. Enough jump energy is required.' },
    { id: 'hold', name: 'Hold position', description: 'Fight without retreating. Your ship can be destroyed if its defenses are overwhelmed.' },
    { id: 'surrender', name: 'Surrender cargo', description: 'Preserve the hull while risking cargo and other supplies. Automatic defenses still fight; superior enemy marines can board and take cargo.' }
  ];
  readonly defenseDraft = signal('retreat');
  readonly retreatDraft = signal(30);
  readonly supplyQuantities = signal<Record<string, number>>({});
  readonly fleetFeedback = signal<{ section: string; item: string; message: string; failed: boolean } | null>(null);
  private fleetTrigger: HTMLElement | null = null;
  selectDefense(order: string) { if (!this.fleetBlocked()) { this.defenseDraft.set(order); this.invalidateFleetProposal('orders'); } }
  invalidateFleetProposal(section: string, item = '') { if (this.pendingFleet()) return; const p = this.fleetProposal(); if (p && this.fleetSection(p) === section && this.fleetItem(p) === item) this.fleetProposal.set(null); this.fleetFeedback.set(null); }
  validRetreat() { return Number.isInteger(this.retreatDraft()) && this.retreatDraft() >= 10 && this.retreatDraft() <= 90; }
  fleetSection(order: FleetOrder) { return order.action === 'buy' ? 'outfitter' : ['deposit', 'withdraw'].includes(order.action) ? 'bank' : ['scan', 'cloak', 'decloak'].includes(order.action) ? 'sensors' : order.action === 'attack' ? 'combat' : order.action; }
  fleetItem(order: FleetOrder) { return order.action === 'buy' ? order.item : order.action === 'attack' ? order.target : ''; }
  fleetAnchor(section: string, item = '') { return 'fleet-review-' + section + '-' + item; }
  fleetReview(section: string, item = '') { const p = this.fleetProposal(); return p && this.fleetSection(p) === section && this.fleetItem(p) === item ? this.fleetSummary(p) : ''; }
  fleetFeedbackFor(section: string, item = '') { const f = this.fleetFeedback(); return f?.section === section && f.item === item ? f.message : ''; }
  fleetFeedbackError(section: string, item = '') { const f = this.fleetFeedback(); return f?.section === section && f.item === item && f.failed || false; }
  private focusFleetReview(section: string, item = '', preserveNewFocus = false) {
    if (typeof requestAnimationFrame === 'undefined') return;
    requestAnimationFrame(() => requestAnimationFrame(() => {
      const card = document.getElementById(this.fleetAnchor(section, item)), active = document.activeElement;
      if (!card?.textContent?.trim() || preserveNewFocus && active && active !== document.body && !card.contains(active)) return;
      card.scrollIntoView({ block: 'nearest' }); card.focus({ preventScroll: true });
    }));
  }
  cancelFleet() { if (this.busy() || this.pendingFleet()) return; this.fleetProposal.set(null); this.fleetFeedback.set(null); this.fleetTrigger?.focus({ preventScroll: true }); }
  supplyHelp(item: MilitaryItem) {
    const details: Record<string, string> = {
      fighters: 'Use fighters to attack and defend. They have a separate ship capacity and do not use equipment slots.',
      marines: 'Surviving marines determine boarding superiority. Carry enough to resist cargo capture or board weaker crews.',
      shields: 'Shield levels reduce incoming hull damage. Each level uses one equipment slot; maximum level three.',
      armor: 'Armor levels reduce hull damage. Each level uses one equipment slot; maximum level three.',
      sensors: 'Sensor levels improve the chance of detecting cloaked ships. Each level uses one equipment slot; maximum level three.',
      cloak: 'Cloak levels reduce detection while stationary. Power cells are purchased separately. Each level uses one slot; maximum level three.',
      charge: 'One cell provides 15 minutes of cloak power, including offline time. Install a cloak first. Maximum reserve: 96 cells, or 24 hours.',
      repair: 'One repair point restores one percentage point of hull integrity. Repairs require landing at Terra.'
    };
    return details[item.id] ?? item.description;
  }
  supplyMaximum(item: MilitaryItem) {
    const f = this.fleet(); if (!f) return 0;
    const room = item.id === 'fighters' ? f.fighterCapacity - f.fighters : item.id === 'marines' ? f.marineCapacity - f.marines : item.id === 'charge' ? f.cloak ? 96 - f.charge : 0 : item.id === 'repair' ? 100 - f.integrity : Math.min(3 - (f[item.id as 'shields' | 'armor' | 'sensors' | 'cloak'] ?? 0), f.maximumSlots - f.slots);
    return Math.max(0, Math.min(room, Math.floor(f.credits / item.price)));
  }
  supplyOwned(id: string) {
    const f = this.fleet(); if (!f) return '';
    return id === 'fighters' ? f.fighters + ' / ' + f.fighterCapacity : id === 'marines' ? f.marines + ' / ' + f.marineCapacity : id === 'charge' ? f.charge + ' / 96 cells' : id === 'repair' ? f.integrity + '% hull' : f[id as 'shields' | 'armor' | 'sensors' | 'cloak'] + ' / 3 levels';
  }
  supplyUnavailable(item: MilitaryItem) { return item.id === 'charge' && !this.fleet()?.cloak ? 'Install cloak first' : item.id === 'repair' && this.fleet()?.integrity === 100 ? 'Fully repaired' : (this.fleet()?.credits ?? 0) < item.price ? 'Insufficient credits' : 'At ship limit'; }
  supplyQuantity(item: MilitaryItem) { return this.supplyQuantities()[item.id] ?? (this.supplyMaximum(item) ? 1 : 0); }
  setSupplyQuantity(id: string, value: string) { if (this.fleetBlocked()) return; this.invalidateFleetProposal('outfitter', id); const q = Number(value); this.supplyQuantities.update(all => ({ ...all, [id]: Number.isSafeInteger(q) && q >= 0 ? q : 0 })); }
  validSupplyQuantity(item: MilitaryItem) { const q = this.supplyQuantity(item); return Number.isSafeInteger(q) && q >= 1 && q <= this.supplyMaximum(item); }
  readonly fleet = signal<FleetView | null>(null);
  readonly fleetProposal = signal<FleetOrder | null>(null);
  readonly pendingFleet = signal<FleetOrder | null>(null);
  private fleetGeneration = 0;
  fleetBlocked() { return this.busy() || this.autoTravelling() || !!this.pendingTrade() || !!this.pendingShipyard() || !!this.pendingFleet(); }
  hullName(id: string) { return this.state()?.shipyard.hulls.find(h => h.id === id)?.name ?? id; }
  purchaseCapacity(hull: ShipHull) { const g = this.state(); return hull.startingHolds + Math.max(0, (g?.capacity ?? 20) - (this.currentHull()?.startingHolds ?? 20)); }
  hullFits(hull: ShipHull) { const f = this.fleet(), capacity = this.purchaseCapacity(hull); return capacity <= hull.maximumHolds && (this.state()?.usedHolds ?? 0) <= capacity && (!f || f.fighters <= hull.fighterCapacity && f.marines <= hull.marineCapacity && f.slots <= hull.equipmentSlots); }
  dockPrice() { return 100 + (this.currentHull()?.startingHolds ?? 20) * 5; }
  async loadFleet() {
    const game = this.state(); if (!game) return;
    const generation = ++this.fleetGeneration, pilot = this.pilotGeneration;
    try { const fleet = await this.api<FleetView>('/api/game/fleet'); if (generation === this.fleetGeneration && pilot === this.pilotGeneration && fleet.gameId === this.state()?.gameId && fleet.sector === this.state()?.sector.number) { if (!this.fleet() || this.fleet()?.vesselId !== fleet.vesselId) { this.defenseDraft.set(fleet.order); this.retreatDraft.set(fleet.retreatAt); } this.fleet.set(fleet); } }
    catch (error) { if (generation === this.fleetGeneration && pilot === this.pilotGeneration) this.error.set(error instanceof Error ? error.message : 'Could not load ship systems.'); }
  }
  prepareFleet(action: string, item = '', quantity = 0, target = '', order = 'retreat', retreatAt = 30) {
    const f = this.fleet(), game = this.state(); if (!f || !game || this.fleetBlocked()) return;
    const proposal = { gameId: f.gameId, requestId: crypto.randomUUID(), action, sector: f.sector, vesselId: f.vesselId, item, quantity, target, order, retreatAt };
    this.fleetTrigger = typeof HTMLElement !== 'undefined' && document.activeElement instanceof HTMLElement ? document.activeElement : null;
    this.fleetProposal.set(proposal); this.fleetFeedback.set(null);
    this.error.set(''); this.focusFleetReview(this.fleetSection(proposal), this.fleetItem(proposal));
  }
  fleetSummary(order: FleetOrder) {
    const f = this.fleet();
    if (order.action === 'buy') { const item = f?.items.find(i => i.id === order.item); return 'Buy ' + order.quantity + ' ' + item?.name + ' for ' + this.format(order.quantity * (item?.price ?? 0)) + ' CR at Terra.'; }
    if (order.action === 'deposit' || order.action === 'withdraw') return order.action + ' ' + this.format(order.quantity) + ' CR at Terra bank.';
    if (order.action === 'attack') return 'Attack ' + (f?.contacts.find(c => c.id === order.target)?.name ?? 'target') + '? Costs 5 energy and ends your protection. Either ship can lose supplies or be destroyed.';
    if (order.action === 'dock') return 'Reserve one day of safe docking for ' + this.format(this.dockPrice()) + ' CR. Launching ends the reservation.';
    if (order.action === 'orders') {
      if (order.order === 'surrender') return 'Surrender cargo: automatic defenses still operate, but your ship preserves its hull and gives up cargo if the attacker wins boarding superiority. Fighters, marines, equipment, and onboard credits can also be lost.';
      if (order.order === 'hold') return 'Hold position: remain in the sector and defend your ship. The ship can be destroyed if its hull integrity reaches 0%.';
      return 'Attempt retreat: after an attack, try to escape to an adjacent sector when hull integrity is at or below ' + order.retreatAt + '% (' + order.retreatAt + '% of the hull remains). Requires ' + (this.state()?.ship.jumpEnergy ?? 1) + ' travel energy. If energy is insufficient, the ship stays and can be destroyed.';
    }
    if (order.action === 'replace') return 'Commission a basic replacement Courier. Bank-funded cost: 2,500 CR; emergency recovery applies if reserves are insufficient.';
    return order.action === 'scan' ? 'Active scan costs 2 energy and may alert nearby ships.' : order.action === 'cloak' ? 'Activate cloak using your remaining power reserve.' : 'Deactivate your cloak.';
  }
  async confirmFleet() {
    const proposal = this.pendingFleet() ?? this.fleetProposal(); if (!proposal || this.busy()) return;
    const section = this.fleetSection(proposal), item = this.fleetItem(proposal), summary = this.fleetSummary(proposal);
    this.pendingFleet.set(proposal); this.fleetProposal.set(proposal); this.beginAction(); this.error.set(''); this.fleetFeedback.set(null);
    try {
      const updated = await this.api<FleetView>('/api/game/fleet', proposal);
      this.fleet.set(updated); this.defenseDraft.set(updated.order); this.retreatDraft.set(updated.retreatAt);
      this.pendingFleet.set(null); this.fleetProposal.set(null);
      this.fleetFeedback.set({ section, item, message: 'Order completed. ' + summary, failed: false });
      this.message.set('Fleet order completed and saved.');
      try { this.applyState(await this.api<GameState>('/api/game/state')); }
      catch { this.fleetFeedback.set({ section, item, message: 'Order saved. Refresh the cockpit to update the remaining displays.', failed: false }); }
    } catch (error) {
      const message = error instanceof Error ? error.message : 'Fleet result is uncertain. Retry the same fleet order.';
      this.error.set(message); this.fleetFeedback.set({ section, item, message, failed: true });
      if (error instanceof ApiError && error.status >= 400 && error.status < 500) { this.pendingFleet.set(null); this.fleetProposal.set(null); }
    } finally { this.busy.set(false); this.focusFleetReview(section, item, true); }
  }
  readonly currentHull = computed(() => this.state()?.shipyard.hulls.find(h => h.id === this.state()?.ship.hullId));
  readonly selectedMarket = computed(() => this.state()?.markets.find(m => m.commodity === this.selectedCommodity()));
  readonly maximumTradeQuantity = computed(() => this.selectedMarket()?.maximumQuantity ?? 0);
  private token = '';
  private pilotGeneration = 0;
  private actionGeneration = 0;
  private beginAction() { this.actionGeneration++; this.busy.set(true); }
  readonly explored = computed(() => { const s = this.state(); return s ? (s.discoveredCount * 100 / s.sectorCount).toFixed(1) : '0'; });
  readonly edges = computed(() => {
    const s = this.state(); if (!s) return [];
    const map = this.displayedMap();
    const nodes = new Map(map.sectors.map(n => [n.number, n]));
    return map.connections.flatMap(e => {
      const a = nodes.get(e.from), b = nodes.get(e.to);
      return a && b ? [{ key: `${e.from}-${e.to}`, a, b, adjacent: a.current || b.current }] : [];
    });
  });
  readonly viewBox = computed(() => {
    const camera = this.mapCamera();
    if (!camera) return '0 0 1000 1000';
    const width = camera.width / this.zoom(), height = camera.height / this.zoom();
    return `${camera.x - width / 2} ${camera.y - height / 2} ${width} ${height}`;
  });
  private readonly mapSize = signal({ width: 500, height: 500 });
  private mapResizeObserver?: ResizeObserver;
  @ViewChild('mapSvg') set mapElement(element: ElementRef<SVGSVGElement> | undefined) {
    this.mapResizeObserver?.disconnect();
    this.mapResizeObserver = undefined;
    if (!element || typeof ResizeObserver === 'undefined') return;
    this.mapResizeObserver = new ResizeObserver(entries => {
      const size = entries[0]?.contentRect;
      if (size && size.width > 0 && size.height > 0 &&
          (size.width !== this.mapSize().width || size.height !== this.mapSize().height)) {
        this.mapSize.set({ width: size.width, height: size.height });
        this.scheduleMap();
      }
    });
    this.mapResizeObserver.observe(element.nativeElement);
  }
  private readonly mapViewport = computed(() => {
    const camera = this.mapCamera();
    if (!camera) return null;
    const size = this.mapSize();
    const scale = Math.max(camera.width / this.zoom() / size.width, camera.height / this.zoom() / size.height);
    // preserveAspectRatio="xMidYMid meet" exposes space beyond the nominal viewBox.
    return { x: camera.x, y: camera.y, width: size.width * scale, height: size.height * scale, scale };
  });
  readonly neighborMarkers = computed(() => {
    const game = this.state(), camera = this.mapViewport(), nodes = this.displayedMap().sectors;
    if (!game || !camera) return [];
    const ship = nodes.find(n => n.number === game.sector.number);
    const width = camera.width, height = camera.height;
    const left = camera.x - width / 2, right = camera.x + width / 2;
    const top = camera.y - height / 2, bottom = camera.y + height / 2;
    if (!ship) return [];
    const scale = camera.scale;
    const paddingX = Math.min(32 * scale, width / 4), paddingY = Math.min(20 * scale, height / 4);
    const markers: { number: number; visited: boolean; x: number; y: number; scale: number }[] = [];
    for (const number of game.sector.neighbors) {
      const node = nodes.find(n => n.number === number);
      if (!node || node.x >= left && node.x <= right && node.y >= top && node.y <= bottom) continue;
      // Clip the actual ship-to-sector segment, never a ray from a clamped ship
      // or the camera center. This keeps the label on its rendered connection.
      const dx = node.x - ship.x, dy = node.y - ship.y;
      let enter = 0, exit = 1;
      for (const [origin, delta, min, max] of [
        [ship.x, dx, left + paddingX, right - paddingX],
        [ship.y, dy, top + paddingY, bottom - paddingY]
      ]) {
        if (delta === 0) {
          if (origin < min || origin > max) { exit = -1; break; }
        } else {
          const a = (min - origin) / delta, b = (max - origin) / delta;
          enter = Math.max(enter, Math.min(a, b));
          exit = Math.min(exit, Math.max(a, b));
        }
      }
      if (exit < enter) continue; // No portion of this connection is in view.
      let x = ship.x + exit * dx, y = ship.y + exit * dy;
      const step = 28 * scale / Math.hypot(dx, dy);
      // Resolve crowded labels by sliding inward along their own segment.
      for (let t = exit - step; t >= enter && markers.some(other =>
        Math.abs(x - other.x) < 52 * scale && Math.abs(y - other.y) < 28 * scale); t -= step) {
        x = ship.x + t * dx; y = ship.y + t * dy;
      }
      markers.push({ number, visited: !!node.visited, x, y, scale });
    }
    return markers;
  });
  resetMapView() {
    this.endMapPan(); this.zoom.set(1);
    const nodes = this.state()?.map.sectors ?? [];
    if (!nodes.length) { this.mapCamera.set(null); return; }
    const minX = Math.min(...nodes.map(n => n.x)) - 80, maxX = Math.max(...nodes.map(n => n.x)) + 80;
    const minY = Math.min(...nodes.map(n => n.y)) - 80, maxY = Math.max(...nodes.map(n => n.y)) + 80;
    this.mapCamera.set({ x: (minX + maxX) / 2, y: (minY + maxY) / 2, width: maxX - minX, height: maxY - minY });
    this.scheduleMap();
  }
  centerMapOnShip() {
    this.endMapPan();
    const camera = this.mapCamera(), ship = this.state()?.map.sectors.find(node => node.current);
    if (camera && ship) this.mapCamera.set({ ...camera, x: ship.x, y: ship.y });
    this.scheduleMap();
  }
  changeMapZoom(value: number, anchor?: { x: number; y: number }) {
    this.endMapPan();
    const camera = this.mapCamera(), previous = this.zoom();
    const next = Math.max(.5, Math.min(this.state()?.map.truncated ? 20 : 3, value));
    if (camera && anchor) {
      const ratio = previous / next;
      this.mapCamera.set({ ...camera, x: anchor.x + (camera.x - anchor.x) * ratio, y: anchor.y + (camera.y - anchor.y) * ratio });
    }
    this.zoom.set(next);
    this.scheduleMap();
  }
  wheelMap(event: WheelEvent, element: Element) {
    const svg = element as SVGSVGElement;
    const matrix = svg.getScreenCTM()?.inverse();
    if (!matrix || !this.mapCamera() || event.deltaY === 0) return;
    event.preventDefault();
    const delta = event.deltaY * (event.deltaMode === 1 ? 16 : event.deltaMode === 2 ? svg.clientHeight : 1);
    const factor = Math.exp(-Math.max(-600, Math.min(600, delta)) * .0015);
    this.changeMapZoom(this.zoom() * factor, {
      x: matrix.a * event.clientX + matrix.c * event.clientY + matrix.e,
      y: matrix.b * event.clientX + matrix.d * event.clientY + matrix.f
    });
  }
  beginMapPan(event: PointerEvent, element: Element) {
    const svg = element as SVGSVGElement;
    if (event.button !== 0 || !event.isPrimary || this.mapDrag) return;
    const camera = this.mapCamera(), matrix = svg.getScreenCTM()?.inverse();
    if (!camera || !matrix) return;
    event.preventDefault(); svg.focus({ preventScroll: true }); svg.setPointerCapture(event.pointerId);
    this.mapDrag = { pointerId: event.pointerId, svg, clientX: event.clientX, clientY: event.clientY,
      x: camera.x, y: camera.y, a: matrix.a, b: matrix.b, c: matrix.c, d: matrix.d };
    this.mapPanning.set(true);
  }
  moveMapPan(event: PointerEvent) {
    const drag = this.mapDrag, camera = this.mapCamera();
    if (!drag || !camera || drag.pointerId !== event.pointerId) return;
    const dx = event.clientX - drag.clientX, dy = event.clientY - drag.clientY;
    this.mapCamera.set({ ...camera, x: drag.x - drag.a * dx - drag.c * dy, y: drag.y - drag.b * dx - drag.d * dy });
    this.scheduleMap();
  }
  endMapPan(event?: PointerEvent) {
    const drag = this.mapDrag;
    if (event && drag?.pointerId !== event.pointerId) return;
    this.mapDrag = null; this.mapPanning.set(false);
    if (drag?.svg.hasPointerCapture(drag.pointerId)) drag.svg.releasePointerCapture(drag.pointerId);
  }
  mapKey(event: KeyboardEvent) {
    const camera = this.mapCamera(); if (!camera) return;
    const offsets: Record<string, [number, number]> = { ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, -1], ArrowDown: [0, 1] };
    const offset = offsets[event.key];
    if (offset) {
      event.preventDefault(); this.endMapPan();
      this.mapCamera.set({ ...camera, x: camera.x + offset[0] * camera.width / this.zoom() / 10,
        y: camera.y + offset[1] * camera.height / this.zoom() / 10 });
      this.scheduleMap();
    } else if (event.key === '+' || event.key === '=') { event.preventDefault(); this.changeMapZoom(this.zoom() + .25); }
    else if (event.key === '-') { event.preventDefault(); this.changeMapZoom(this.zoom() - .25); }
    else if (event.key === '0') { event.preventDefault(); this.resetMapView(); }
  }
  private cancelMap() {
    clearTimeout(this.mapTimer); this.mapTimer = undefined;
    this.mapRequest++; this.mapAbort?.abort(); this.mapAbort = undefined; this.mapLoading.set(false);
  }
  private scheduleMap() {
    this.cancelMap();
    if (!this.state()?.map.truncated) { this.viewportMap.set(null); this.mapError.set(''); return; }
    this.mapTimer = setTimeout(() => { this.mapTimer = undefined; void this.loadMap(); }, 160);
  }
  async loadMap() {
    this.cancelMap();
    const game = this.state(), camera = this.mapViewport();
    if (!game || !camera || !game.map.truncated) return;
    const request = this.mapRequest, generation = this.pilotGeneration;
    const controller = this.mapAbort = new AbortController();
    const query = new URLSearchParams({ gameId: game.gameId, x: String(camera.x), y: String(camera.y),
      width: String(camera.width), height: String(camera.height) });
    this.mapLoading.set(true); this.mapError.set('');
    const current = () => request === this.mapRequest && generation === this.pilotGeneration && this.state() === game;
    try {
      const result = await this.api<{ gameId: string; map: MapView }>('/api/game/map?' + query,
        undefined, AbortSignal.any([controller.signal, AbortSignal.timeout(15_000)]));
      if (current() && result.gameId === game.gameId) this.viewportMap.set(result.map);
    } catch {
      if (current() && !controller.signal.aborted) this.mapError.set('Map update unavailable.');
    } finally { if (current()) { this.mapLoading.set(false); this.mapAbort = undefined; } }
  }
  private readonly offlineHandler = () => this.liveSession.interrupt();
  private readonly onlineHandler = () => this.liveSession.wake();
  constructor() { window.addEventListener('offline', this.offlineHandler); window.addEventListener('online', this.onlineHandler); void this.refresh(); }
  commodityName(id: string) { return this.state()?.commodities?.find(c => c.id === id)?.name ?? id; }
  recipeText(id: string) {
    const item = this.state()?.commodities?.find(c => c.id === id);
    return item?.inputs.length ? (item.outputPerBatch ?? 1) + ' ' + item.name + ' from ' + item.inputs.map(i => i.quantity + ' ' + this.commodityName(i.commodity)).join(' + ') : 'Extracted locally';
  }
  format(value: number) { return value.toLocaleString('en-US'); }
  time(value: string) { return new Date(value).toLocaleTimeString([], { hour12: false }); }
  eventDate(value: string) { return new Date(value).toLocaleString([], { month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit', second: '2-digit', hour12: false }); }
  knownName(number: number) { return this.state()?.map.sectors.find(n => n.number === number)?.name ?? 'Unexplored space'; }
  private async api<T>(path: string, body?: unknown, signal?: AbortSignal): Promise<T> {
    const pilotAtRequest = this.account()?.id;
    const generationAtRequest = this.pilotGeneration;
    const changedPilot = () => (path.startsWith('/api/game/') || path === '/api/account/password' || path === '/api/account/logout') &&
      (pilotAtRequest !== this.account()?.id || generationAtRequest !== this.pilotGeneration);
    const requestBody = body === undefined ? undefined : JSON.stringify(body);
    const send = () => {
      if (changedPilot()) throw new ApiError('The active pilot changed. Refresh to load the current account.', 409);
      const headers: Record<string, string> = body === undefined ? {} : { 'Content-Type': 'application/json', 'X-CSRF-TOKEN': this.token };
      if (path.startsWith('/api/game/') && this.account()) headers['X-Pilot-ID'] = this.account()!.id;
      return fetch(path, {
        method: body === undefined ? 'GET' : 'POST', credentials: 'same-origin', signal: signal ?? AbortSignal.timeout(15_000),
        headers, body: requestBody
      });
    };
    const response = await (body === undefined ? send() : sessionRequest(send, () => this.readSession()));
    if (changedPilot()) throw new ApiError('The active pilot changed. Refresh to load the current account.', 409);
    if (!response.ok) {
      const error = await response.json().catch(() => ({ message: `Request failed (${response.status}).` }));
      if (changedPilot()) throw new ApiError('The active pilot changed. Refresh to load the current account.', 409);
      if (response.status === 401 || error.code === 'pilot_changed') { this.clearPilot(); this.account.set(null); }
      if (error.code === 'password_change_required') { this.clearPilot(); const pilot = this.account(); if (pilot) this.account.set({ ...pilot, mustChangePassword: true }); }
      throw new ApiError(error.message ?? error.title ?? `Request failed (${response.status}).`, response.status, error.code);
    }
    const result = await response.json() as T;
    if (changedPilot())
      throw new ApiError('The active pilot changed. Refresh to load the current account.', 409);
    return result;
  }
  private clearPilot() {
    this.cancelMap(); this.viewportMap.set(null); this.mapError.set('');
    this.endMapPan(); this.mapCamera.set(null); this.zoom.set(1);
    this.stopLive(); this.marketSearchText.set(''); this.marketSide.set('all');
    this.notebookRequest++; this.notebook.set(null); this.notebookLoading.set(false); this.notebookCommodity.set('equipment');
    this.pilotGeneration++; this.historyLoading.set(false); this.standingsLoading.set(false); this.message.set('');
    this.state.set(null); this.fleetFeedback.set(null); this.supplyQuantities.set({}); this.fleet.set(null); this.fleetProposal.set(null); this.pendingFleet.set(null); this.tradeQuote.set(null); this.pendingTrade.set(null); this.shipyardQuote.set(null); this.pendingShipyard.set(null);
    this.routePreview.set(null); this.travelCancelled.set(true); this.history.set([]); this.nextEventBefore.set(null); this.standings.set(null);
    this.activePanel.set('navigation'); this.settingsOpen.set(false); this.shipNameDraft.set(''); this.centerMapDraft.set(true);
  }
  ngOnDestroy() { this.mapResizeObserver?.disconnect(); this.cancelMap(); clearInterval(this.liveTimer); this.stopLive(); window.removeEventListener('offline', this.offlineHandler); window.removeEventListener('online', this.onlineHandler); }
  private stopLive() { this.liveSession.stop(); }
  private async liveTick() {
    const pilot = this.account(), game = this.state();
    if (pilot && !pilot.mustChangePassword && !game && !this.busy()) { await this.refresh(); return; }
    await this.liveSession.tick(pilot && !pilot.mustChangePassword && game
      ? { pilotId: pilot.id, gameId: game.gameId, sector: game.sector.number } : null);
  }
  private async reconcileLive(reconnected: boolean) {
    const generation = this.actionGeneration, previous = this.state();
    const current = await this.api<GameState>('/api/game/state');
    // Background reads must not disable controls or overwrite a newer command.
    if (this.busy() || generation !== this.actionGeneration || previous !== this.state()) {
      this.liveSession.invalidate(reconnected);
      return;
    }
    this.applyState(current, false);
    if (reconnected) {
      this.routePreview.set(null); this.travelCancelled.set(true);
      if (!this.pendingTrade()) this.tradeQuote.set(null);
      if (!this.pendingShipyard()) this.shipyardQuote.set(null);
    }
    if (this.activePanel() === 'standings') await this.loadStandings();
    if (this.activePanel() === 'log') await this.loadHistory();
  }
  private async readSession() {
    const generation = this.pilotGeneration;
    const session = await this.api<Session>('/api/session');
    if (generation !== this.pilotGeneration) return;
    if (session.account?.id !== this.account()?.id || session.account?.mustChangePassword && this.state() !== null) this.clearPilot();
    this.token = session.token; this.account.set(session.account); this.bootstrapRequired.set(session.bootstrapRequired); this.sessionReady.set(true);
    if (session.account) this.registering.set(false);
  }
  async authenticate(event: Event, username: HTMLInputElement, password: HTMLInputElement, invitation: HTMLInputElement) {
    event.preventDefault(); if (this.busy()) return;
    this.beginAction(); this.error.set(''); this.message.set('');
    try {
      await this.readSession();
      await this.api('/api/account/' + (this.registering() ? 'register' : 'login'), { username: username.value, password: password.value, invitation: invitation.value.trim() });
      await this.readSession();
      if (this.account() && !this.account()?.mustChangePassword) this.applyState(await this.api<GameState>('/api/game/state'));
    } catch (error) { this.error.set(error instanceof Error ? error.message : 'Could not sign in.'); }
    finally { password.value = ''; invitation.value = ''; this.busy.set(false); }
  }
  async logout() {
    if (this.busy()) return; this.beginAction(); this.error.set('');
    try { await this.api('/api/account/logout', {}); this.clearPilot(); this.account.set(null); this.message.set('Logged out. Your progress is saved.'); await this.readSession(); }
    catch (error) { this.error.set(error instanceof Error ? error.message : 'Could not log out. Refresh and try again.'); }
    finally { this.busy.set(false); }
  }
  async changePassword(event: Event, current: HTMLInputElement, replacement: HTMLInputElement) {
    event.preventDefault(); if (this.busy()) return; this.beginAction(); this.error.set('');
    try { await this.api('/api/account/password', { currentPassword: current.value, newPassword: replacement.value }); this.stopLive(); await this.readSession(); this.applyState(await this.api<GameState>('/api/game/state')); this.message.set('Password changed. Other sessions have been invalidated.'); }
    catch (error) { this.error.set(error instanceof Error ? error.message : 'Could not change password.'); }
    finally { current.value = ''; replacement.value = ''; this.busy.set(false); }
  }
  private applyState(state: GameState, clearOffer = true) {
    const previous = this.state();
    const changedLocation = !previous || previous.gameId !== state.gameId || previous.sector.number !== state.sector.number || previous.landed !== state.landed;
    this.state.set(state);
    if (previous?.gameId !== state.gameId || previous?.sector.number !== state.sector.number) { this.fleet.set(null); if (!this.pendingFleet()) this.fleetProposal.set(null); }
    if (previous?.gameId !== state.gameId) { this.fleetFeedback.set(null); this.supplyQuantities.set({}); this.fleetProposal.set(null); this.pendingFleet.set(null); }
    if (this.activePanel() === 'fleet') void this.loadFleet();
    if (previous?.gameId !== state.gameId) this.viewportMap.set(null);
    if (!previous || previous.gameId !== state.gameId || !this.mapCamera()) this.resetMapView();
    else if (previous.sector.number !== state.sector.number && state.ship.centerMapOnArrival !== false) this.centerMapOnShip();
    this.scheduleMap();
    if (changedLocation) { this.nearbyPilots.set([]); this.liveSession.wake(); }
    if (previous?.gameId !== state.gameId) {
      if (previous) this.stopLive();
      this.history.set([]); this.nextEventBefore.set(null); this.standings.set(null);
      this.notebookRequest++; this.notebook.set(null); this.notebookLoading.set(false);
      this.routePreview.set(null); this.travelCancelled.set(true);
    }
    if (changedLocation && !this.autoTravelling()) this.routePreview.set(null);
    if (previous?.ship.hullId !== state.ship.hullId && !this.autoTravelling()) this.routePreview.set(null);
    if (changedLocation) { this.activePanel.set(state.canTrade ? 'trade' : 'navigation'); this.marketSearchText.set(''); this.marketSide.set('all'); }
    if (this.activePanel() === 'shipyard' && !state.shipyard.available) this.activePanel.set('navigation');
    if (changedLocation) document.getElementById('station-content')?.scrollTo({ top: 0 });
    if (clearOffer || changedLocation) { this.shipyardQuote.set(null); this.pendingShipyard.set(null); }
    if (clearOffer || changedLocation) { this.tradeQuote.set(null); this.pendingTrade.set(null); }
    if (changedLocation || !state.markets.some(m => m.commodity === this.selectedCommodity())) {
      this.selectedCommodity.set(state.markets.find(m => m.maximumQuantity > 0)?.commodity ?? state.markets[0]?.commodity ?? 'equipment');
      this.quantity.set(1);
    }
    if ((!previous || previous.gameId !== state.gameId || previous.ship.destroyed && !state.ship.destroyed) && state.ship.nameAssigned === false) this.selectPanel('ship');
  }
  readonly stations: { id: Station; label: string }[] = [
    { id: 'navigation', label: 'Map' }, { id: 'trade', label: 'Trade' }, { id: 'shipyard', label: 'Shipyard' },
    { id: 'cargo', label: 'Cargo' }, { id: 'notebook', label: 'Markets' }, { id: 'log', label: 'Log' }, { id: 'guide', label: 'Guide' },
    { id: 'fleet', label: 'Fleet & Bank' }, { id: 'standings', label: 'Standings' }
  ];
  stationDisabled(panel: Station) {
    return panel === 'trade' && !this.state()?.canTrade || panel === 'shipyard' && !this.state()?.shipyard.available;
  }
  stationKey(event: KeyboardEvent, element: HTMLElement) {
    if (event.altKey || event.ctrlKey || event.metaKey) return;
    const buttons = Array.from(element.querySelectorAll<HTMLButtonElement>('button[role="tab"]:not(:disabled)'));
    const index = buttons.findIndex(button => button === event.target);
    if (index < 0) return;
    let next: number;
    if (event.key === 'ArrowRight') next = (index + 1) % buttons.length;
    else if (event.key === 'ArrowLeft') next = (index + buttons.length - 1) % buttons.length;
    else if (event.key === 'Home') next = 0;
    else if (event.key === 'End') next = buttons.length - 1;
    else return;
    event.preventDefault();
    const button = buttons[next];
    this.selectPanel(button.dataset['station'] as Station);
    button.focus({ preventScroll: true }); button.scrollIntoView({ block: 'nearest', inline: 'nearest' });
  }
  selectPanel(panel: Station) {
    if (this.stationDisabled(panel)) return;
    this.activePanel.set(panel); this.settingsOpen.set(false);
    if (panel === 'ship') {
      this.shipNameDraft.set(this.state()?.ship.customName ?? '');
      this.centerMapDraft.set(this.state()?.ship.centerMapOnArrival !== false);
    }
    if (this.isSettingsPanel()) queueMicrotask(() => document.getElementById('station-content')?.focus({ preventScroll: true }));
    if (panel === 'fleet' || panel === 'shipyard') void this.loadFleet();
    if (panel === 'log') void this.loadHistory();
    if (panel === 'notebook') void this.loadMarketNotes();
    if (panel === 'standings') void this.loadStandings();
    document.getElementById('station-content')?.scrollTo({ top: 0 });
  }
  chooseNotebookCommodity(commodity: string) { this.notebookCommodity.set(commodity); void this.loadMarketNotes(); }
  async loadMarketNotes(older = false) {
    const game = this.state(); if (!game) return;
    const commodity = this.notebookCommodity(), generation = this.pilotGeneration;
    const after = older ? this.notebook()?.nextAfterSector : 0;
    if (older && (after === null || after === undefined)) return;
    const request = ++this.notebookRequest;
    const current = () => generation === this.pilotGeneration && this.state()?.gameId === game.gameId &&
      this.notebookCommodity() === commodity && request === this.notebookRequest;
    this.notebookLoading.set(true);
    if (!older) this.notebook.set(null);
    try {
      const page = await this.api<MarketNotePage>('/api/game/market-notes?' + new URLSearchParams({ gameId: game.gameId, commodity, afterSector: String(after ?? 0) }));
      if (current() && page.gameId === game.gameId && page.commodity === commodity)
        this.notebook.set({ ...page, notes: older ? [...(this.notebook()?.notes ?? []), ...page.notes] : page.notes });
    } catch (error) { if (current()) this.error.set(error instanceof Error ? error.message : 'Could not load market records.'); }
    finally { if (current()) this.notebookLoading.set(false); }
  }
  async recordMarketNotes() {
    const game = this.state(); if (!game?.canTrade || this.busy() || this.tradeQuote()) return;
    this.beginAction(); this.error.set('');
    try { this.applyState(await this.api<GameState>('/api/game/market-notes', { gameId: game.gameId }), false); this.message.set('Prices recorded in your Markets notebook.'); }
    catch (error) { this.error.set(error instanceof Error ? error.message : 'Could not record market prices.'); }
    finally { this.busy.set(false); }
  }
  async previewReturn() {
    const game = this.state();
    if (!game || this.busy() || this.pendingTrade() || this.pendingShipyard()) return;
    if (game.sector.number === 1) { this.message.set('You are already in sector 1. Land on Terra for the exchange and shipyard.'); return; }
    this.beginAction(); this.error.set(''); this.message.set(''); this.routePreview.set(null);
    try {
      const current = await this.api<GameState>('/api/game/state', undefined, AbortSignal.timeout(15_000));
      this.applyState(current, false);
      if (current.sector.number === 1) { this.message.set('You are already in sector 1. Land on Terra for the exchange and shipyard.'); return; }
      const route = await this.api<RoutePreview>('/api/game/routes', { gameId: current.gameId, destination: 1 }, AbortSignal.timeout(15_000));
      this.routePreview.set(route); this.travelJumps.set(0); this.selectPanel('navigation');
    } catch (error) { this.error.set(error instanceof Error ? error.message : 'Could not plan a return route.'); }
    finally { this.busy.set(false); }
  }
  cancelTravel() {
    if (!this.autoTravelling()) return;
    this.travelCancelled.set(true); this.message.set('Stopping auto-navigation after the current command finishes...');
  }
  async startReturn() {
    const route = this.routePreview(); if (!route || this.busy() || this.pendingTrade() || this.pendingShipyard()) return;
    this.autoTravelling.set(true); this.travelCancelled.set(false); this.beginAction(); this.error.set(''); this.message.set('');
    try {
      const result = await travelRoute<GameState>(route, {
        state: () => this.api<GameState>('/api/game/state', undefined, AbortSignal.timeout(15_000)),
        launch: game => this.api<GameState>('/api/game/launch', { gameId: game.gameId, requestId: crypto.randomUUID(), sector: game.sector.number }, AbortSignal.timeout(15_000)),
        jump: (game, destination) => this.api<GameState>('/api/game/route-steps', { gameId: route.gameId, requestId: crypto.randomUUID(), origin: game.sector.number, destination, hullId: route.hullId }, AbortSignal.timeout(15_000)),
        pause: () => new Promise(resolve => setTimeout(resolve, 400))
      }, () => this.travelCancelled(), (game, jumps) => { this.applyState(game); this.travelJumps.set(jumps); });
      this.message.set(result.message);
    } catch (error) {
      this.error.set((error instanceof Error ? error.message : 'Connection lost.') + ' Auto-navigation stopped. Refresh or preview a new route before continuing.');
      try { this.applyState(await this.api<GameState>('/api/game/state', undefined, AbortSignal.timeout(15_000))); } catch { /* Never repeat an uncertain launch/jump automatically. */ }
    } finally { this.autoTravelling.set(false); this.busy.set(false); this.routePreview.set(null); }
  }
  async loadHistory(older = false) {
    const generation = this.pilotGeneration;
    const game = this.state(), before = older ? this.nextEventBefore() : null;
    if (!game || this.historyLoading() || older && before === null) return;
    this.historyLoading.set(true); this.error.set('');
    try {
      const page = await this.api<EventPage>('/api/game/events?gameId=' + game.gameId + '&limit=20' + (before === null ? '' : '&before=' + before));
      if (this.state()?.gameId !== page.gameId) return;
      this.history.set(older ? [...this.history(), ...page.items] : page.items); this.nextEventBefore.set(page.nextBefore);
    } catch (error) { this.error.set(error instanceof Error ? error.message : 'History unavailable.'); }
    finally { if (generation === this.pilotGeneration) this.historyLoading.set(false); }
  }
  async loadStandings() {
    const generation = this.pilotGeneration;
    const game = this.state(); if (!game || this.standingsLoading()) return;
    this.standingsLoading.set(true); this.error.set('');
    try { const board = await this.api<Standings>('/api/game/leaderboard?gameId=' + game.gameId); if (this.state()?.gameId === board.gameId) this.standings.set(board); }
    catch (error) { this.error.set(error instanceof Error ? error.message : 'Standings unavailable.'); }
    finally { if (generation === this.pilotGeneration) this.standingsLoading.set(false); }
  }
  async setGuideReminder(dismissed: boolean) {
    const game = this.state(); if (!game || this.busy()) return;
    this.beginAction(); this.error.set('');
    try { this.applyState(await this.api<GameState>('/api/game/tutorial', { gameId: game.gameId, dismissed }), false); }
    catch (error) { this.error.set(error instanceof Error ? error.message : 'Could not save guide preference.'); }
    finally { this.busy.set(false); }
  }
  prepareGuideTrade() {
    const trade = this.state()?.tutorial.trade; if (!trade || this.busy() || this.pendingTrade() || this.pendingShipyard()) return;
    this.selectPanel('trade'); this.selectMarket(trade.commodity); this.quantity.set(trade.quantity); void this.requestQuote();
  }
  owned(commodity: string) { return this.state()?.cargo.find(c => c.commodity === commodity)?.quantity ?? 0; }
  setUpgradeQuantity(value: string) { const quantity = Number(value); this.upgradeQuantity.set(Number.isInteger(quantity) ? quantity : 0); if (!this.pendingShipyard()) this.shipyardQuote.set(null); }
  previewUpgrade(event: Event) { event.preventDefault(); const game = this.state(); if (game) void this.previewShipyard('upgrade', game.ship.hullId, this.upgradeQuantity()); }
  async previewShipyard(action: 'purchase' | 'upgrade', hullId: string, quantity: number) {
    const game = this.state(); if (!game || this.busy() || this.pendingShipyard()) return;
    this.beginAction(); this.error.set(''); this.shipyardQuote.set(null);
    try { this.shipyardQuote.set(await this.api<ShipyardQuote>('/api/game/shipyard/quotes', { gameId: game.gameId, action, hullId, quantity })); }
    catch (error) { this.error.set(error instanceof Error ? error.message : 'Shipyard preview failed.'); }
    finally { this.busy.set(false); }
  }
  async confirmShipyard() {
    const quote = this.shipyardQuote(); if (!quote || this.busy()) return;
    const request = this.pendingShipyard() ?? { ...quote, requestId: crypto.randomUUID() };
    this.pendingShipyard.set(request); this.beginAction(); this.error.set('');
    try { this.applyState(await this.api<GameState>('/api/game/shipyard/purchases', request)); this.message.set('Shipyard order complete. Ship and cargo saved.'); }
    catch (error) {
      this.error.set(error instanceof Error ? error.message : 'Purchase result is uncertain. Retry the same purchase.');
      if (error instanceof ApiError && error.status >= 400 && error.status < 500) {
        this.pendingShipyard.set(null); this.shipyardQuote.set(null);
      }
      try { this.applyState(await this.api<GameState>('/api/game/state'), false); } catch { /* Retain the request ID for a safe retry. */ }
    } finally { this.busy.set(false); }
  }
  selectMarket(commodity: string) { if (this.busy() || this.pendingTrade()) return; this.selectedCommodity.set(commodity); this.quantity.set(1); this.tradeQuote.set(null); this.pendingTrade.set(null); }
  setQuantity(value: string) { const quantity = Number(value); this.quantity.set(Number.isInteger(quantity) ? quantity : 0); this.tradeQuote.set(null); this.pendingTrade.set(null); }
  chooseQuantity(quantity: number) {
    if (this.busy() || quantity < 1 || quantity > this.maximumTradeQuantity()) return;
    this.setQuantity(String(quantity));
  }
  adjustQuantity(change: number) {
    if (this.busy() || this.maximumTradeQuantity() < 1) return;
    this.chooseQuantity(Math.max(1, Math.min(this.maximumTradeQuantity(), this.quantity() + change)));
  }
  async requestQuote(event?: Event) {
    event?.preventDefault(); const game = this.state(), market = this.selectedMarket();
    if (!game || !market || this.busy()) return;
    this.beginAction(); this.error.set(''); this.message.set(''); this.tradeQuote.set(null); this.pendingTrade.set(null);
    try {
      this.showOffer(await this.api<TradeQuote>('/api/game/trade-quotes', { gameId: game.gameId, sector: game.sector.number, commodity: market.commodity, side: market.side, quantity: this.quantity() }));
    } catch (error) { this.error.set(error instanceof Error ? error.message : 'Could not request an offer.'); }
    finally { this.busy.set(false); }
  }
  private showOffer(quote: TradeQuote) {
    this.tradeQuote.set(quote); this.pendingTrade.set(null);
    const concession = Math.max(1, Math.round(quote.total * .03));
    this.proposedTotal.set(quote.side === 'buy' ? Math.max(1, quote.total - concession) : quote.total + concession);
  }
  setProposedTotal(value: string) { const total = Number(value); this.proposedTotal.set(Number.isSafeInteger(total) && total > 0 ? total : 0); }
  async counteroffer(event?: Event) {
    event?.preventDefault(); const quote = this.tradeQuote();
    if (!quote || quote.roundsRemaining === 0 || this.busy() || this.pendingTrade()) return;
    this.beginAction(); this.error.set(''); this.message.set('');
    try {
      this.showOffer(await this.api<TradeQuote>('/api/game/counteroffers', { gameId: quote.gameId, sector: quote.sector, offerToken: quote.offerToken, proposedTotal: this.proposedTotal() }));
    } catch (error) {
      this.error.set(error instanceof Error ? error.message : 'The planet could not respond. Retry your counteroffer.');
      if (error instanceof ApiError && ['quote_changed', 'offer_expired', 'invalid_offer', 'location_changed', 'game_changed'].includes(error.code ?? '')) {
        this.tradeQuote.set(null);
        try { this.applyState(await this.api<GameState>('/api/game/state'), false); } catch { /* A fresh offer remains available. */ }
      } else if (error instanceof ApiError && ['bargaining_paused', 'final_offer'].includes(error.code ?? '')) {
        this.tradeQuote.update(current => current ? { ...current, roundsRemaining: 0 } : null);
      }
    }
    finally { this.busy.set(false); }
  }
  walkAway() {
    if (this.busy() || this.pendingTrade()) return;
    this.tradeQuote.set(null); this.message.set('Negotiation ended without completing a trade.'); this.error.set('');
  }
  async acceptTrade() {
    const quote = this.tradeQuote(); if (!quote || this.busy()) return;
    const request = this.pendingTrade() ?? { gameId: quote.gameId, requestId: crypto.randomUUID(), sector: quote.sector, commodity: quote.commodity, side: quote.side, quantity: quote.quantity, expectedTotal: quote.total, expectedRevision: quote.revision, offerToken: quote.offerToken };
    this.pendingTrade.set(request); this.beginAction(); this.error.set('');
    try {
      this.applyState(await this.api<GameState>('/api/game/trades', request));
      this.message.set('Trade complete. Your credits and cargo have been updated.');
    } catch (error) {
      this.error.set(error instanceof Error ? error.message : 'Trade result is uncertain. Refresh telemetry or retry the same trade.');
      if (error instanceof ApiError && error.status >= 400 && error.status < 500) {
        // An explicit rejection is safe to replace with a fresh offer. Network/5xx outcomes
        // retain the exact original request so an uncertain settlement can only replay once.
        this.pendingTrade.set(null); this.tradeQuote.set(null);
      }
      try { this.applyState(await this.api<GameState>('/api/game/state'), false); } catch { /* Keep the original request ID for a safe retry. */ }
    } finally { this.busy.set(false); }
  }
  async refresh() {
    if (this.busy()) return;
    this.beginAction(); this.error.set('');
    try {
      await this.readSession();
      if (this.account() && !this.account()?.mustChangePassword) this.applyState(await this.api<GameState>('/api/game/state'), false);
    } catch (error) { this.error.set(error instanceof Error ? error.message : 'Navigation link unavailable.'); }
    finally { this.busy.set(false); }
  }
  async jump(destination: number) {
    const game = this.state(); if (!game || this.busy()) return;
    this.beginAction(); this.error.set(''); this.message.set('');
    try {
      this.applyState(await this.api<GameState>('/api/game/jumps', { gameId: game.gameId, requestId: crypto.randomUUID(), destination }));
    } catch (error) {
      this.error.set(error instanceof Error ? error.message : 'Jump failed.');
      // Do not retry mutations with a new ID after an ambiguous network result.
      try { this.applyState(await this.api<GameState>('/api/game/state')); } catch { /* Retry remains available. */ }
    } finally { this.busy.set(false); }
  }
  async flight(action: 'land' | 'launch') {
    const game = this.state(); if (!game || this.busy()) return;
    this.beginAction(); this.error.set(''); this.message.set('');
    try {
      this.applyState(await this.api<GameState>('/api/game/' + action, { gameId: game.gameId, requestId: crypto.randomUUID(), sector: game.sector.number }));
    } catch (error) {
      this.error.set(error instanceof Error ? error.message : 'Flight command failed.');
      try { this.applyState(await this.api<GameState>('/api/game/state')); } catch { /* Refresh is available. */ }
    } finally { this.busy.set(false); }
  }
  submitCommand(event: Event, input: HTMLInputElement) {
    event.preventDefault();
    if (this.busy() && !this.autoTravelling()) return;
    const text = input.value.trim().toLowerCase();
    if (!text) return;
    input.value = '';
    if (this.autoTravelling() && text !== 'cancel') { this.message.set('Auto-navigation is active. Use cancel to stop before issuing another command.'); return; }
    const match = /^(?:jump\s+)?(\d{1,5})$/.exec(text);
    if (text === 'home' || text === 'return' || text === 'terra') { void this.previewReturn(); return; }
    if (text === 'cancel' && this.autoTravelling()) { this.cancelTravel(); return; }
    if (text === 'cancel' && this.routePreview()) { this.routePreview.set(null); this.message.set('Return route preview dismissed.'); return; }
    if (match) { void this.jump(Number(match[1])); return; }
    if (text === 'land' || text === 'launch') { void this.flight(text); return; }
    if (text === 'shipyard') {
      if (!this.state()?.shipyard.available) { this.error.set('Land on Terra in sector 1 to visit the shipyard.'); return; }
      this.selectPanel('shipyard'); this.message.set('Preview a ship or cargo upgrade, then confirm the shipyard order.'); return;
    }
    if (text === 'trade') {
      const game = this.state(); if (!game) return;
      if (!game.canTrade) { this.error.set('Land on the planet before beginning trade negotiations.'); return; }
      this.error.set(''); this.message.set('Select a commodity and quantity, request an offer, then accept it to trade.'); this.selectPanel('trade'); return;
    }
    const counterCommand = /^(?:offer|counter)\s+(\d{1,9})$/.exec(text);
    if (counterCommand) { this.setProposedTotal(counterCommand[1]); void this.counteroffer(); return; }
    if (text === 'accept') { void this.acceptTrade(); return; }
    if (text === 'cancel') { this.walkAway(); return; }
    const tradeCommand = /^(buy|sell)\s+(ore|provisions|food|equipment|machinery|water|metals|fuel|chemicals|electronics|medicine|luxuries|luxury goods)\s+(\d{1,4})$/.exec(text);
    if (tradeCommand) {
      if (!this.state()?.canTrade) { this.error.set('Land on the planet before beginning trade negotiations.'); return; }
      this.selectMarket(({ food: 'provisions', machinery: 'equipment', 'luxury goods': 'luxuries' } as Record<string, string>)[tradeCommand[2]] ?? tradeCommand[2]); this.quantity.set(Number(tradeCommand[3]));
      if (this.selectedMarket()?.side !== tradeCommand[1]) { this.error.set('This planet does not trade that commodity in that direction.'); return; }
      void this.requestQuote(); this.selectPanel('trade'); return;
    }
    if (text === 'cargo') { this.selectPanel('cargo'); const game = this.state(); if (game) this.message.set('Cargo ' + game.usedHolds + '/' + game.capacity + ' holds: ' + (game.cargo.map(c => c.quantity + ' ' + this.commodityName(c.commodity)).join(', ') || 'empty')); return; }
    if (['fleet', 'bank', 'outfitter', 'combat'].includes(text)) { this.selectPanel('fleet'); return; }
    if (text === 'ship' || text === 'my ship') { this.selectPanel('ship'); return; }
    if (text === 'account' || text === 'settings') { this.selectPanel('account'); return; }
    if (text === 'map') { this.selectPanel('navigation'); return; }
    if (text === 'markets' || text === 'notebook') { this.selectPanel('notebook'); return; }
    if (text === 'log') { this.selectPanel('log'); return; }
    if (text === 'guide' || text === 'tutorial') { this.selectPanel('guide'); return; }
    if (text === 'standings' || text === 'leaderboard') { this.selectPanel('standings'); return; }
    if (['status', 'planet', 'port'].includes(text)) {
      const s = this.state(); if (s) this.message.set('Sector ' + s.sector.number + ' | ' + s.credits.toLocaleString() + ' CR | ' + s.energy + ' energy | ' + (s.landed ? 'Landed on ' : 'In space - ') + (s.sector.planet?.name ?? 'No planet'));
    } else this.message.set('Commands: jump <sector>, land, launch, planet, shipyard, trade, buy <commodity> <quantity>, sell <commodity> <quantity>, cargo, status, map, markets (price notebook), log, guide, standings, home (preview return to Terra), or help. Buy/sell requests an offer. Bargain with offer <total>, then accept or cancel.');
  }
}
bootstrapApplication(App, { providers: [provideZonelessChangeDetection()] }).catch(error => console.error(error));
