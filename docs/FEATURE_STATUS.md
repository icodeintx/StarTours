# Star Tours — Feature Status

Updated: December 6, 2026

The current build supports invitation-only accounts and independent pilots sharing a universe and planetary markets. Hosting remains Development/loopback-only. SignalR browser/server updates, local presence, and HTTP reconciliation are implemented and verified by the passing core browser journey; public release checks remain pending. The [backlog](BACKLOG.md) tracks remaining work; the [implementation plan](VERSION_1_IMPLEMENTATION_PLAN.md) defines the full version 1 target.

The fleet increment adds [Terra banking, military outfitting, eight illustrated hulls, cloaking, and combat](FLEET_AND_COMBAT.md). Combat balance is entering playtesting.

## Implemented features

| Area | Available now |
|---|---|
| Universe | Seeded, connected graphs; 250 sectors by default; CLI supports 1,000 and 10,000 for development |
| Navigation | Adjacent-sector jumps, travel energy and recovery, saved discoveries |
| Return to Terra | Free shortest-known-route preview, energy estimate, explicit launch/travel confirmation, route highlighting, cancellable per-jump execution; manual landing on arrival |
| Map | Sector nodes/connections without planet markers; mouse-wheel zoom at cursor, drag/touch/keyboard panning, Center/Reset controls; camera/zoom preserved through travel; initial neighborhood of up to 80 nodes plus viewport loading capped at 200 nodes, personal discovery filtering, debounce/cancellation, map-only retry, and up to 20x zoom for large maps |
| Planets | Optional named planets without fixed economy types; generated per-planet product configurations |
| Flight | Land to trade, launch before jumping; landed state persists |
| Trading | Ten commodities: Food, Water, Ore, Metals, Fuel, Chemicals, Electronics, Machinery, Medicine, Luxury goods; validated quantities, holds, funds, stock, demand, and valuation |
| Quantity controls | 5/10/15/Max presets and −5/+5 controls, bounded by the selected market's allowed quantity; manual entry stays available |
| Accounts | Invitation-only registration, login/logout, password changes, cookie sessions, rate limiting, persistent login lockout |
| Pilot ownership | State, ship/cargo, discoveries, guide, private events, ledger, and command receipts scoped by game and signed-in pilot; protected offers bound to that pilot |
| Live multiplayer | Authenticated SignalR hints, sector-local presence, reconnect resubscription/state reconciliation, and HTTP fallback |
| Shared economy | Persistent inventories shared across pilots; production and trades use immediate SQLite transactions, with stale-quote and duplicate-settlement protection |
| Account administration | CLI bootstrap adopts local progress; hashed single-use expiring invites; revoke, suspend/restore, recover; generated initial passwords require changing |
| Markets | Random output activities, recipe inputs, and consumer needs; no fixed planet types; every commodity has a producer/importer; the starter route remains viable |
| Prices | Prices respond to supply/demand; exact total accounts for every unit in the quantity |
| Production | Input-limited manufacturing batches, raw extraction, resident/industry consumption, varied rates/storage/anchors, whole-minute catch-up and cycle skipping; classic recovery retained for old worlds |
| Bargaining | Three counteroffers; propose a lower buying total or higher selling total; planet acceptance, counters, and final offers |
| Offer integrity | Five-minute lifetime, server verification, invalidation when the market changes |
| Settlement | Explicit acceptance; credits, cargo, market, event, ledger, and retry receipt commit together |
| Retry protection | Same committed request cannot charge twice; changed payloads cannot reuse its ID |
| Ships | Courier, Pathfinder, Hauler, Voyager, Merchant, Argosy, Leviathan, Atlas; hull-specific cargo, travel, and military capacities |
| Shipyard | Land on Terra in sector 1; preview and confirm cargo upgrades or hull replacement; cargo transfers safely |
| Guide | Six saved milestones from landing on Terra through a trading round trip and shipyard purchase; optional reminder; current-market offer preparation |
| History | Append-only saved event history, newest-first cursor pagination; recent state log stays bounded |
| Standings | Shared pilot rankings with fixed aggregate asset values; final standings for every participating pilot archived on reset |
| Persistence | SQLite schema 7, WAL, transactional migrations, verified pre-upgrade snapshots |
| Administration | Separate StarTours.Admin CLI: status, init, reset preview, confirmed reset |
| Reset safety | Game-ID confirmation, exclusive server/admin lease, backup, new connections/seed, fresh progression |
| Interface | Compact flight panel beside Map/Trade/Shipyard/Cargo/Log/Guide/Standings stations; desktop telemetry and command entry stay outside scrolling content; landing opens Trade, launch/jump opens Map |

Counteroffers are totals for the entire quantity, not unit prices. Each planet has a stable bargaining temperament, and each new offer has a fresh hidden concession tolerance, capped at 5% of the opening market total. Counteroffer pacing also varies by planet; the same protected offer keeps its terms throughout negotiation. Agreeing during negotiation does not complete a trade; the player must still accept the offer.

## Player commands

| Command | Behavior |
|---|---|
| `72` or `jump 72` | Attempt an adjacent-sector jump |
| `home`, `return`, or `terra` | Preview a discovered-sector route to Terra in sector 1; confirm in the flight panel |
| `cancel` during auto-navigation | Stop after any in-flight command completes; when previewing, dismiss the route |
| `land`, `launch` | Land on the current planet or return to space |
| `planet` | Inspect current state and planet information |
| `trade` | Bring the exchange into view when landed |
| `shipyard` | Bring Terra's shipyard into view when landed in sector 1 |
| `buy equipment 20` | Request an offer for a purchase |
| `sell ore 20` | Request an offer for a sale |
| `offer 365` or `counter 365` | Propose a total against the current offer |
| `accept`, `cancel` | Complete the offered trade or walk away |
| `cargo` | Open the cargo station and show occupied holds/quantities |
| `map`, `log` | Open the map or captain's log station |
| `guide` or `tutorial` | Open the first-trade guide; optional reminder can be hidden/restored |
| `standings` or `leaderboard` | Open current-universe net worth and its asset breakdown |
| `status`, `help` | Inspect state or command help |

`port` remains an inspection alias for compatibility. There is no player reset command.

## Separate admin CLI

For initial account setup and invitation examples, see [README](../README.md#first-account-and-invitations). Stop the host for account/invite commands. Bootstrap creates one administrator owning the old local pilot; it never overwrites accounts. Login sessions use HttpOnly/SameSite=Strict cookies with eight-hour sliding tickets, validated against the current security stamp on every request. Five failed passwords lock login for 15 minutes; account endpoints also have a 10-requests/minute per-IP limit.

Game endpoints require authentication, an `X-Pilot-ID` header matching the authenticated pilot, and an identity-bound CSRF token for mutations. The client renews CSRF context after login/logout/password changes and clears pilot-specific caches on account changes. Mandatory initial-password changes gate game access. No pilot ID supplied in a command body can select another pilot's state. Aggregate asset values in standings are shared; location, discoveries, cargo quantities, and private history are not.

All players begin fresh progression when entering a new game after reset; account identities, unused invitations, roles, and suspensions survive. Suspension, recovery, and password changes invalidate existing session stamps. The host still rejects non-loopback hosts/connections and forwarded requests; public deployment remains future work; presence and live notifications are implemented.

Run from the repository root:

```powershell
dotnet run --project src/StarTours.Admin -- status
dotnet run --project src/StarTours.Admin -- reset --sectors 1000
```

Unconfirmed reset is a **read-only preview**. Stop the server, repeat the command, and append the exact `--confirm GAME_ID` printed by the preview to execute it. Omitting `--sectors` retains the current size.

`init` creates a new database and refuses existing files. `--database` selects a database explicitly. Otherwise the CLI uses `Game__SavePath`, then the same local-application-data default as the web host. Status/preview work while the host runs; init/confirmed reset require exclusive access.

The game has no developer panel or reset HTTP endpoint. CLI administration runs on the database host using filesystem permissions; it is not a remote admin website.

## Remaining work

| Phase | Still planned |
|---|---|
| M4 status | Core two-pilot browser journey passed, including presence, shared markets, reconnect, expiry/login, and reset recovery |
| M5 | UI polish, broader keyboard/accessibility checks, tuning, and broader browser/device coverage; route preview/auto-travel are implemented |
| M6 | Production containers/TLS, off-host encrypted backups, restore automation, load measurements, naming, hosting |
| Next playtest cycle | Progression rebalance, Terra casino, and replacement ship artwork; see the current implementation plan |
| Later | Corporations, colonies, territory, ground combat, scheduled seasons |

New pilots start with a Courier and 20 holds. Accounts, independent progression, shared markets, and shared standings are implemented. Browser live presence/notifications, server groups/expiry, and post-commit hints are implemented. A compact cockpit pass reduces scrolling during travel and trade; broader visual/accessibility verification and polish remain pending.

## Guide, history, and valuation rules

The guide records accepted trades in order: land on Terra, buy equipment there, sell equipment in sector 1's lowest-numbered neighbor, buy ore there, return to Terra and sell ore, then purchase holds or a replacement ship. Any positive trade quantity counts. Previewing, bargaining, failed commands, and duplicate retries do not advance extra steps. Suggested trades use up to five units within the current planet's stock, funds, and holds/cargo limits. Unvisited planet details and remote prices remain hidden. Hiding the reminder preserves progress; a reset starts it fresh.

History stores future events without the old 100-event truncation. Migration preserves previously retained events; events discarded by older builds cannot be recovered. `GET /api/game/events?gameId=GAME_ID&limit=20` returns newest-first entries and `nextBefore`; pass that cursor as `before` for the next page. Limits are 1–100. A reset rejects old-game history requests; new history starts with its welcome event.

Net worth includes onboard credits, protected bank deposits, cargo book value, the operational hull, installed additional holds, and military equipment. Cargo uses fixed catalog export prices across all ten commodities. Hold value is capacity above the hull's starting holds, multiplied by its per-hold cost. This is asset valuation, not a resale option. Buying holds transfers credits into upgrade value without creating wealth. Location, live markets, and energy recovery do not change valuation.

`GET /api/game/leaderboard` returns standings for pilots who entered the current universe. After a reset, `GET /api/game/leaderboard?gameId=OLD_GAME_ID` returns the frozen final snapshot, archived in the same transaction that activates the new universe. Older snapshots are retained; schema 6 resets archive every participating pilot. Names, ranks, and aggregate asset values are shared; cargo quantities, private logs, discoveries, and location stay pilot-scoped.

## Ship progression

| Hull | Purchase price | Starting / maximum holds | CR per added hold | Energy per jump | Recovery |
|---|---:|---:|---:|---:|---|
| Courier | 2,500 | 20 / 40 | 250 | 1 | +1 every 5 minutes |
| Hauler | 20,000 | 60 / 120 | 300 | 2 | +1 every 5 minutes |
| Pathfinder | 15,000 | 30 / 60 | 400 | 1 | +1 every 3 minutes |
| Voyager | 35,000 | 45 / 90 | 500 | 1 | +1 every 2 minutes |
| Merchant | 55,000 | 90 / 180 | 350 | 2 | +1 every 4 minutes |
| Argosy | 110,000 | 140 / 280 | 400 | 3 | +1 every 4 minutes |
| Leviathan | 250,000 | 240 / 480 | 450 | 4 | +1 every 5 minutes |
| Atlas | 600,000 | 400 / 800 | 550 | 5 | +1 every 6 minutes |

These are initial playtesting values. All ships share a 100-energy cap. Sensors and cloaking are implemented. A hull purchase currently charges full price with no trade-in credit. Cargo, additional purchased holds, military supplies, devices, and vessel identity transfer; incompatible refits are refused. The current implementation plan proposes a 70% hull trade-in allowance, which is not yet implemented. Previewing an order is free; confirmation validates location, hull, capacity, price, funds, and cargo again. Duplicate requests cannot charge twice. Energy recovery is settled at the old hull's rate before a replacement starts its new recovery interval.

Generation is tested at all three sizes; larger-universe usability and public-server capacity still need benchmarks.

## Known-route travel

`POST /api/game/routes` previews the shortest discovered-sector path for the current game/destination. It uses the full discovery graph, independently of the map's 80-node cap, and reveals no unknown planets or shortcuts. Already being in sector 1 produces zero jumps and never requires launching.

Return confirmation includes launching only when needed. `POST /api/game/route-steps` validates game ID, expected origin/hull, discovered destination, adjacency, landing status, and energy on each jump. Fingerprinted receipts make repeated steps safe. The browser sends one command at a time with a brief pause between jumps, shows progress, and can cancel. No energy is charged upfront.

Insufficient energy, stale ship/location, another tab landing/moving, reset, rejected commands, and connection failure stop travel. Requests have a 15-second timeout; an uncertain mutation is never retried automatically. Cancellation waits for an in-flight command to resolve. Closing/reloading does not resume a route. Re-preview from the current state to continue. Arrival is in space; landing is manual. The UI currently targets Terra; a generic destination selector remains future work. Return travel adds no migration; current storage is schema 7.

## Verification

The following notes include historical milestone snapshots. The most recent completed Fleet & Bank UI pass recorded passing builds, 230 backend cases, 65 client tests, and the GitHub browser journey. Check repository CI for the current commit.

Latest recorded checks: both builds pass; **188 .NET cases pass** through the direct runner and **54 client tests pass** through Node. Return-travel coverage includes shortest known paths, previews beyond map limits, per-step energy, stale requests, cancellation, another tab changing state, and uncertain network outcomes. Other coverage includes the full guided route, saved preferences, history pagination/restart/rollback, net worth, reset archives, trading, bargaining, shipyard purchases/upgrades, safe cargo transfer, hull energy rules, migrations from schema 1/2/3/4/5/6, generation, concurrency, backups, and CLI safeguards. The actual CLI executable was also exercised against an isolated temporary database in the prior milestone.

The user reported a successful full browser/HTTP journey: 1 passed, 0 failed, about 28 seconds, including every diagnostic phase. CI is configured but has not been verified on GitHub. Broader visual/accessibility checks remain pending. No public deployment has been made.

## Live updates and recovery

The authenticated SignalR server derives pilot/sector groups from persisted state. Watch revalidates account stamps and rejects mismatched pilot/game IDs and initial-password sessions. A 45-second transient heartbeat lifetime and 15-second expiry sweep remove abandoned or revoked connections. Presence deduplicates tabs and shares names only within a sector. Private pilot hints and local market hints contain only game ID and kind, never balances, cargo, discoveries, or history. Hints follow successful commits; duplicate receipts and rollbacks emit none, and delivery failure does not fail a committed command.

The cockpit uses the official SignalR 10.0.0 browser client for pilot/market invalidation hints and sector-local presence names. It validates its HTTP session and renews Watch every 15 seconds, including while commands run. Reconnects stop queued travel, resubscribe, and request authoritative state as soon as in-flight commands finish. Hints coalesce behind commands; no mutation is replayed. Failed starts/exhausted reconnects retry with backoff. Late callbacks and presence responses from retired pilots/games/locations are ignored. A 15-second HTTP fallback reconciles missed hints and replenishment and refreshes the open history/standings station. Uncertain purchase IDs survive same-location recovery for explicit retries. These changes require no database reset or migration. Client lifecycle tests cover start, failed connection, hints, heartbeat expiry, pilot switches, resets, reconnects during commands, location changes, and logout during connection startup; the core browser journey has passed; broader coverage remains pending.

Login token recovery is implemented and tested: fresh context before login, one bounded retry only for explicit pre-processing antiforgery rejection, and no retries for incorrect passwords or uncertain outcomes. Actual account endpoint delegates are exercised in-process for stale-token login and initial-password replacement; the core browser journey passed; broader device/visual coverage remains pending.

Startup regression coverage instantiates the actual cockpit component with real Angular signals and simulated HTTP responses. It verifies the signed-out login state, restored initial-password sessions, and login token renewal through initial-password setup. These tests reproduced and now prevent a null-presence callback crash during pilot/session cleanup. Broader manual visual review remains pending.

Map interaction tests exercise the actual cockpit component: camera/zoom persistence through manual and automatic travel, coordinate-correct pointer dragging/capture, cursor-anchored wheel zoom and limits, Center/Reset, keyboard panning, and new-game/pilot cleanup. The browser journey also includes wheel/drag/sector-only checks and passed in the user’s normal PowerShell environment.

Random market configurations use generation version 3 and persist before discovery. Schema 7 converts existing planet types to explicit product directions and preserves any saved market overrides; existing worlds are not rerolled. Tests verify deterministic variety at 250/1,000/10,000 sectors, persistence for unvisited planets and across pilots, supported/unsupported trades, and migration of stock/prices/revisions, account identity, and progress. New random layouts require a newly created universe; an existing game is never reset automatically.

Incremental map delivery uses `GET /api/game/map?gameId=...&x=...&y=...&width=...&height=...` with a center and dimensions in map coordinates. It returns only personal discoveries and their adjacent frontier, no planet metadata, at most 200 nodes, and edges between returned nodes that a visited sector reveals. Dense windows select the nearest nodes and suggest zooming in. Reads still use the existing full-universe store snapshot; a spatial database index and aggregate overview remain possible later optimizations. Backend tests cover all supported universe sizes, distant windows, privacy, invalid bounds, and reset rejection. Client tests cover viewport replacement, coalesced gestures, late responses after pan/travel/pilot changes, and map retry without blocking commands. The expanded browser journey passed in the user's normal PowerShell environment (1 passed, 0 failed; 29,679.1191 ms total), including viewport privacy and stale-universe refusal.

Cockpit accessibility polish adds semantic station tabs with roving keyboard focus, arrow/Home/End navigation, disabled-station skipping, skip links, labeled tab panels and scrollable tables, table captions, and selected commodity announcements. The interface includes larger touch targets, stronger input/map-edge contrast, focus outlines, narrow header wrapping, room for mobile map controls, and reserved map status/empty/error feedback. Client regressions pass. The browser journey now additionally checks station/panel focus, skip-link focus, and a 320-pixel map layout; that latest expansion passed in the user's normal PowerShell environment (1 passed, 0 failed; about 30 seconds). Full screen-reader, forced-color, touch-device, and browser-zoom review remain open, so ST-025/ST-026 remain in progress.

Economy baseline: `tools/StarTours.Economy` runs the real domain rules without opening saves. It covers route margins, cargo/hull scaling, recovery, nine seeds per universe size, and 1/5/20-pilot shared-market queue pressure. Prices and ship costs remain unchanged pending timed playtests. Guide sale suggestions now use actual cargo and available demand; partial sales retain the sale step across reloads until all relevant cargo is sold. See ECONOMY_TUNING.md for conclusions and limits. The browser partial-sale assertions passed in the latest normal-terminal run (1 passed, 0 failed; 29,679.1191 ms total).

Current work follows user playtesting feedback: bug fixes, balance adjustments, and UI enhancements. Release-preparation work is paused while the user plays for a few days.

Playtest fix: viewport filtering now reserves node-budget slots for the current sector and all directly connected sectors, including their links, even outside the requested rectangle. The client also pins the latest local jump network during viewport refresh/travel, and shows numbered indicators for offscreen neighbors when the ship is in view. Unknown neighbor details remain hidden. Regression coverage checks very tight/distant windows in 250/10,000-sector worlds, dense rendering limits, offscreen markers, and immediate link replacement on travel. The expanded browser script checks links in a tiny viewport; that newest addition awaits a normal-terminal run.

Playtest naming/reset improvements: generation 4 uses a 17,803-name planet catalog (400 hand-authored names first), without numeric sector suffixes or per-universe duplicate planet names. Terra and existing saved names are preserved. Naming has a separate seeded random stream. `reset-universe 1000` is now a PowerShell session shortcut, loaded by dev.ps1 or scripts/commands.ps1, backed by the equivalent immediate admin CLI command. It uses the existing exclusive lease, stale-game check, verified backup, standings archive, account preservation, and atomic activation. The actual shortcut was exercised against an isolated database path containing spaces. Tests cover catalog quality, seeded uniqueness at all supported sizes, old-name persistence, each reset size, invalid/missing arguments, active-host refusal, database overrides, and backup restoration. No real user universe was reset during implementation.

Latest naming/reset verification: solution build passes with zero warnings/errors; 188 .NET cases pass. The standalone PowerShell shortcut also reset an isolated 250-sector fixture to 1,000 sectors and produced a verified pre-reset backup. See PLANET_NAMES.md for the curated list.

Bargaining personality regression coverage includes stable planetary traits, fresh quote tolerances, borderline acceptance versus countering, guaranteed modest proposals, extreme bids, both buy/sell directions, conservative whole-credit rounding, three-round finality, private settlement bounds, encrypted-term response privacy, store reopening, and deterministic counteroffer replay. Both builds, 188 backend cases, and 54 client tests pass. The expanded browser script now exercises an aggressive bid followed by an accepted modest bid; this newest phase awaits a normal-terminal run.

Current generation: **5**. Current schema: **10**. The complete ten-commodity production model is enabled for new/reset worlds; older worlds retain their saved classic profiles. Commodity IDs for Food/Machinery remain compatible with previous cargo/receipts. The Markets notebook is private, paginated, saved across restarts, and cleared by universe context. Local bulletins reveal only the current landed exchange. See TEN_COMMODITY_ECONOMY.md for the model and playtest startup. Both builds and 188 backend / 54 client tests pass; the latest expanded browser journey awaits a normal-terminal run. Release preparation remains paused for user playtesting.

Live HTTP verification for the new economy passed: authenticated account/password flow, all ten commodity definitions, new-commodity settlement and duplicate protection, private market records, host restart, travel observations, 1,000-sector quick reset, and stale notebook rejection. The rendered browser attempt stopped at Edge launch (named-pipe failure) before reaching the app; the new UI journey is not recorded as passed.

## Dealer refusal and bargaining pauses

Implemented three-counteroffer negotiations, final-price refusals, one further negotiation, and a five-minute pause after a second refusal. Pauses are persisted per pilot/planet/product and preserve ordinary quoted-price trading. Market changes are explicitly separate from refusals. See [dealer bargaining](BARGAINING.md). Current checks: both builds, 201 backend cases, 60 client tests, and authenticated HTTP restart/settlement smoke pass. Full rendered journey verification remains deferred to the normal browser runner.

## Ship identity and header settings

The pilot-name gear opens My Ship and Account; Account is removed from station navigation. Initial ship setup registers a permanent per-game name, with server enforcement, read-only presentation, hull-change retention, and fresh naming after reset. Ship details and an editable arrival-centering preference are included. See [ship settings](SHIP_SETTINGS.md).

## Planned next development cycle

The [current implementation plan](IMPLEMENTATION_PLAN.md) covers faster trading/ship progression, a Terra casino, and replacement artwork for all eight ships. These are planned changes; the starting balance is still 10,000 CR, hulls still have no trade-in allowance, and the casino is not implemented. The current SVG illustrations will be replaced rather than counted as the new realistic artwork.
