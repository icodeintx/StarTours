# Star Tours — Version 1 Implementation Plan (Historical)

> Superseded for current development priorities by the [Progression, Casino, and Ship Artwork Implementation Plan](IMPLEMENTATION_PLAN.md), dated December 6, 2026. The original scope and counts below describe an earlier build; combat, eight ships, and Terra fleet services have since been implemented. See [feature status](FEATURE_STATUS.md) for current behavior.

Status: navigation, trading/bargaining, admin CLI, and M3 progression implemented with invitation-only accounts and shared markets; M4 SignalR updates, presence, and reconnect reconciliation implemented; core browser journey passed; incremental map delivery implemented; M5 polish and economy tuning next
Date: December 3, 2026
Working title: Star Tours; choose the public release name before launch.

Database decision: SQLite for version 1, with one application instance and a local persistent data directory outside OneDrive. PostgreSQL remains a future migration option if measured contention or multiple server instances justify it. The navigation adapter uses parameterized SQLite commands; EF Core integration remains pending. See README and BACKLOG for actual progress.

This plan describes the full version 1 target, including work not yet implemented. [Feature status](FEATURE_STATUS.md) distinguishes the current loopback-only authenticated multiplayer build from that target. Latest recorded validation: both builds and 118 direct-run .NET tests and 41 client tests pass. Independent pilots and shared-market multiplayer are implemented; live notifications/presence and reconnect reconciliation are implemented; the core browser journey has passed; broader browser/device coverage and public deployment remain pending. A compact cockpit pass is implemented; further polish and browser verification remain pending.

## 1. Product goal

Build an original browser-based space trading game inspired by the exploration, sector navigation, and cargo trading of TradeWars. Players jump between numbered sectors, discover planets, buy and sell commodities, and reinvest profits in their ships.

The version 1 target is a persistent, invite-only multiplayer game for the owner and friends, with shared markets and independent ships/discoveries. The current implementation has invitation-only accounts and independent pilots sharing planetary markets. A publicly reachable website will not require open public registration.

Success means a friend can open the game in a browser, create an invited account, complete a profitable trade route, upgrade a ship, sign out, and resume later. The owner can deploy, back up, restore, and update the game within a small hosting budget.

## 2. Scope and decisions

### Included in version 1

- Invite-based accounts, sign-in, sign-out, password changes, and administrator-assisted account recovery.
- One active persistent universe with 250 numbered sectors initially, generated reproducibly from a seed; sector count is configurable for later 1,000- and 10,000-sector releases.
- An administrator-triggered new-game reset through a separate CLI with a fresh seed and regenerated sector connections; games run indefinitely until manually reset.
- Travel only through sector connections; sector 12 can connect to 72 regardless of numbering.
- Named planets with randomized selections of one to three distinct products and an independent buying/selling direction for each included product, assigned at universe creation. Ships must land before trade negotiations and launch before sector jumps; landing and launching consume no travel energy initially.
- Personal exploration history, a fog-of-war map, and a list of neighboring jump destinations.
- Planets that buy and sell three original commodities: ore, provisions, and equipment.
- Shared inventories and prices affected by stock levels and replenishment.
- Cargo capacity, integer credits, travel energy, and a transaction ledger.
- Three purchasable ship types and cargo-capacity upgrades at the starting shipyard.
- Browser cockpit, keyboard shortcuts, and a small command entry field.
- Presence and relevant market notifications through SignalR, with reconnect reconciliation.
- Personal event log, net-worth leaderboard, administrator controls, and basic operational monitoring.
- Container deployment, persistent SQLite storage, and tested off-host backups.

### Deferred until after version 1

Combat, piracy, player attacks, NPC fleets, corporations, colonies, territory ownership, crafting, contracts, global chat, real-money purchases, procedural quests, 3D flight, mobile apps, multiple universes, and automated seasonal resets.

There is no ship destruction or offline loss in version 1. Players can experiment with trading without losing progress to attacks. Avoid interpreting presence as a combat system.

### Initial balance defaults

These are configurable playtesting defaults, not final economic promises. Keep versioned settings with the universe so configuration changes are deliberate.

| Setting | Initial value |
|---|---|
| Universe | 250 sectors; approximately 60 planets |
| Growth targets | CLI supports 1,000 and 10,000 for development; rollout follows map/performance/playtesting checks |
| Game duration | Indefinite; no required 30-day or 90-day cycle |
| Reset | Administrator starts a new game with a fresh seed and selected sector count |
| Connections | Bidirectional; mostly 2–4 neighbors, with a few dead ends and chokepoints |
| Starting location | Sector 1, with a shipyard and nearby profitable trading opportunities |
| Starting credits | 10,000 |
| Starting ship | Courier, 20 cargo holds |
| Commodities | Ore, provisions, equipment |
| Capacity accounting | One unit of any commodity uses one hold |
| Travel energy | 100 maximum; regenerate 1 every 5 minutes |
| Energy cost | Courier/Pathfinder: 1 per jump; Hauler: 2; trading and inspecting are free |
| Ship options | Courier, Hauler, Pathfinder; distinguish capacity, travel cost, and recovery rate; scanning deferred |
| Upgrade location | Starting shipyard |
| Initial audience | Approximately 5–20 registered friends |
| Initial load-test target | 20 concurrently active players |

Ship prices and upgrade costs must be tuned during the economy milestone. Prevent upgrades beyond each hull's capacity limit. Selling or switching ships must never discard cargo silently; reject a switch if the new ship cannot hold it. No borrowing, cargo dumping, or insurance is needed initially.

## 3. Player experience

The Guide station explains the goal: land on Terra, buy equipment, launch, jump to sector 1's lowest-numbered neighbor, land, sell equipment, buy ore, return to Terra to sell, and purchase a shipyard upgrade. Milestones and reminder preferences persist. Suggested offers use actual current-planet market data and require explicit player acceptance; remote planet details remain hidden. The guide is optional and has no time limit.

Desktop cockpit layout:

- Header: sector, credits, available holds, travel energy, connection status.
- Main map: discovered sectors and known connections, with current location highlighted.
- Sector panel: planet details, shipyard availability, visible online players, and adjacent sector numbers.
- Action panel: buy/sell quantities, total price, cargo manifest, and ship upgrades.
- Footer: recent events and command entry.

Support clicks and a deliberately small command vocabulary: `jump 72`, `land`, `launch`, `planet`, `trade`, `cargo`, `map`, `status`, and `help`. A bare sector number also requests a jump. Use the trading panel for quantity confirmation in version 1. Every command uses the same server-side rules as a button.

After arrival, reveal the sector name, planet metadata, neighboring numbers, and connections, while keeping neighboring details hidden. Market offers require landing. The current state endpoint filters map information on the server.

Return-to-Terra routing is implemented ahead of M4. It uses only discovered sectors and known connections, plans independently of the bounded map, previews the shortest path and hull-specific cost, then executes one validated jump at a time after confirmation. Launch is included when confirmed; arrival in sector 1 leaves landing manual. Cancellation waits for any in-flight command. Disconnect/timeout, insufficient energy, changed ship/location, reset, or rejected moves stop travel; uncertain mutations are not repeated. Nothing is charged upfront. Generic destination selection remains future work.

Display the current game number and start date. After a reset, show a new-game notice and discard old routes, quotes, pending commands, and map caches before presenting the new starting sector.

Provide readable contrast, visible focus, keyboard-accessible controls, reduced-motion support, and a usable narrow-screen layout. Sound is optional and off by default if added later.

## 4. Build stack and architecture

| Component | Decision |
|---|---|
| Backend | ASP.NET Core on .NET 10 LTS |
| Game model | Plain C# domain library, independent of HTTP, EF Core, and Angular |
| Frontend | Angular and TypeScript; pin a supported stable release at bootstrap |
| Map | SVG initially with a seeded layout, zoom, pan, and route highlighting; bounded neighborhood rendering and a Canvas option for larger universes |
| Persistence | SQLite parameterized commands and migrations; EF Core planned |
| Realtime | ASP.NET Core SignalR server/client, presence, and reconnect reconciliation implemented |
| Authentication | ASP.NET Core cookie authentication, Identity password hashing, invitation-only accounts, and CSRF protection implemented |
| Local deployment | .NET host and local SQLite; Docker optional |
| Administration | Separate C# console application: status, init, reset |
| Public deployment | One Linux VPS, Caddy, one application instance, persistent local SQLite data volume |
| Tests | xUnit and SQLite tests implemented; Playwright browser tests planned |
| Logging | Structured application logs with retention limits |

Keep one application process and one SQLite database on local persistent disk. Enable WAL, foreign keys, a busy timeout, and short immediate write transactions. Do not store the live database in OneDrive or network storage. Serve the compiled Angular assets through ASP.NET Core. Use same-origin HTTP APIs and SignalR to avoid separate frontend hosting and unnecessary cross-origin authentication complexity.

Suggested repository layout:

```text
StarTours.sln
global.json
src/
  StarTours.Domain/
  StarTours.Application/
  StarTours.Infrastructure/
  StarTours.Admin/
  StarTours.Web/
  StarTours.Client/
tests/
  StarTours.Tests/
deploy/
  compose.yaml
  Caddyfile
  .env.example
docs/
  VERSION_1_IMPLEMENTATION_PLAN.md
  BACKLOG.md
  OPERATIONS.md
```

Domain contains rules and value objects. Application orchestrates commands and authorization. Infrastructure implements persistence, Identity storage, and clock adapters. Web exposes endpoints and notifications. Prefer direct dependency injection and small services; no message broker, Redis, Kubernetes, or microservices are required for version 1.

The .NET host, Angular client, SQLite initialization, and admin CLI have been built and tested locally. Docker/network access was restricted in the coding session; Docker is optional. The README records dependency pins and the frontend upgrade required before release.

## 5. State and persistence model

| Entity | Important data and constraints |
|---|---|
| User / Invite | Identity account, role, hashed expiring single-use invitation token |
| Universe / ActiveGame | Game ID, seed, sector count, generation/rules versions, settings, status, creation/end times; one atomically updated active-game pointer |
| Sector / Connection | Unique sector number per universe; unique edges; no self-connections |
| Planet / PlanetMarket | Commodity direction, stock/capacity, pricing settings, replenishment timestamp |
| Player | User/universe identity, integer credits, current sector, landed flag, energy and recovery timestamp |
| PlayerShip | Hull type, installed capacity, purchase/upgrade state |
| Cargo | Unique ship/commodity row; nonnegative quantity |
| Exploration | Unique player/sector discovery record |
| CommandReceipt | Unique game/player/request ID; request fingerprint and committed result |
| TradeLedger / PlayerEvent | Financial transaction details and bounded player-visible history |
| AdminAudit | Invite, recovery, moderation, and economic configuration actions |

Use foreign keys, uniqueness constraints, nonnegative checks, and explicit transactional boundaries. Credits and quantities use bounded integers; validate arithmetic for overflow. Currency has no fractional credits in version 1.

Treat online presence as transient, derived from authenticated live connections and a short timeout; do not make the database a heartbeat store. Persist ships and location independently of presence.

## 6. Game rules and transactional correctness

### Universe generation

Generate a spanning tree first, then add extra edges to create loops and alternative routes. Assign planets and a deterministic layout from the seed. Validate that every sector is reachable, planet distribution is usable, and the starting region has a viable trading route. Persist the generated universe; restarting the server must not regenerate it.

### Universe growth

Sector count is configurable. The local build defaults to 250 and already supports 1,000/10,000 through the admin CLI. Larger friends/public rollouts still require benchmarks and map usability checks. Change size when creating a new game; do not silently rewire an existing game in progress.

Maintain roughly 24% planet density as an initial configurable default (about 240 planets at 1,000 sectors and 2,400 at 10,000), then tune for player population and travel time. Keep degree bounded and generate with adjacency lists; avoid all-pairs connections or force layouts whose cost grows quadratically. Use a stable, game-scoped layout rather than recomputing the galaxy in the browser.

Map requests must support bounded neighborhoods, incremental discovery updates, and a maximum result size. A player who has discovered 10,000 sectors must not require rendering the entire graph at once. Zoomed-out views can aggregate explored regions; route search operates on the player's known graph independently of the visible map. Adopt Canvas if measured SVG performance is inadequate.

Generation tests cover all three sizes. Measure command latency, map interaction, memory, and database behavior before larger hosted rollouts. Record results on the chosen server rather than assuming larger maps require a hosting upgrade.

### Manual new-game reset

Version 1 includes reset; automatic 30-day/90-day schedules remain deferred. A game has a start date and an optional end date, with no mandatory expiration. Reset creates a new game identity and fresh seed, generating a different graph, planet placement, and exploration experience. Sector numbers can be reused, but sector 12's neighbors will generally differ; do not promise that every individual sector must have different neighbors by chance. Reject an identical whole-graph connection fingerprint and regenerate if necessary.

Default reset behavior is a fresh competitive start: preserve user accounts, credentials, roles, aliases, suspension state, and unused valid invites; reset game-specific credits, ships, cargo, upgrades, location, energy, discoveries, tutorial progress, events, and current leaderboard. Existing accounts join the new game with the configured starting state, created on first entry. Old leaderboard summaries are archived for reference, not counted in the new game. This is the planned default; retaining wealth across resets would be a separate rule choice.

Administrator flow:

1. Run the separate CLI status/reset preview. Review the full database path, active game ID, target size, and progression reset. Preview is read-only and can run while players are online.
2. Stop the web host. Confirm the reset by supplying the exact current game ID. The CLI must acquire the same exclusive database lifetime lease held by the web host, preventing reset/init while the game is running.
3. Generate and validate a fresh graph, create a verified SQLite snapshot, and atomically activate the replacement universe using the existing reset transaction. Failure leaves the prior universe active.
4. Restart the host and refresh clients. The new game identity invalidates previous quotes, commands, routes, presence, and caches. Existing archived game data remain separate.

The game has no development panel or reset HTTP endpoint. Version 1 uses deliberate offline administrative maintenance; live reset scheduling and online maintenance orchestration are deferred.

Every mutation, quote, route, response, and notification carries a game ID. Server validation checks the active-game ID inside the immediate write transaction; activation uses the same write reservation and an application maintenance gate. This prevents a command validated just before reset from changing the new game afterward. Old requests fail with a structured `game_changed` result, even if their request IDs have a receipt in the old game. Clients never replay an old-game mutation into a new game.

Keep archived game data read-only and inaccessible through active-game endpoints. Document retention and an explicit later cleanup operation so repeated resets do not grow storage indefinitely. Restoring a pre-reset backup restores the whole game consistently, rather than merging old player state into the new graph.

### Landing and planetary trade

The gameplay loop is sector arrival -> inspect planet -> `land` -> planetary trade negotiations -> `launch` -> sector jump. A planet in a sector is optional. Persist landed status, reject landing in empty sectors, reject jumping while landed, and validate landed status on every future trade quote, negotiation, and transaction endpoint. Display the planet name separately from its economy. Version 1 supports one planet per occupied sector. Surface exchange access and basic quote-and-accept trading are implemented. Counteroffer bargaining is implemented with bounded concessions and explicit final acceptance. Existing saves migrate in place with a pre-migration SQLite snapshot.

### Economy

Each planet has fixed buy/sell directions per commodity. Supply and demand replenish toward configured caps with elapsed time. Quote prices from bounded stock/demand curves, with an intentional buy/sell spread. A trade of multiple units must account for its effect on price instead of multiplying an exploitable stale unit price.

Use an injected UTC clock. Apply replenishment lazily whenever a market is read or traded, using elapsed time and the persisted timestamp. Likewise calculate player energy recovery from elapsed time. This avoids a continuously running simulation and makes restarts inexpensive. Decorative animation never advances the economy.

Quotes include the revision and exact total. Trades submit the expected total/revision and protected negotiated offer when present. Changed markets reject the request and require a new offer; they never silently reprice. Validate direction, location, landing, funds, stock, demand, capacity, quantity, and offer terms on the server.

### Concurrency and retries

- Execute each state-changing command in a database transaction.
- Acquire a SQLite immediate write transaction before reading, validating, and mutating player or market state. Keep transactions short and handle busy/timeouts without duplicating commands. SQLite does not provide row-level write locks.
- Atomically update credits, cargo, market quantities, ledger entries, and the command receipt.
- Require request IDs for mutations. Retries return authoritative state without repeating a committed action; changed payloads cannot reuse an ID.
- Use safe unique-key handling for concurrent duplicate requests; a failed transaction cannot leave partial state.
- Emit SignalR notifications only after commit. Notifications are hints; clients refetch authoritative state after reconnects or missed events.
- Support two browser tabs without allowing double spending, duplicate energy consumption, or overselling stock.
- Limit history and receipt retention using a documented policy; old expired request IDs must not be automatically replayed by the client.

### Realtime visibility

Authenticate every hub connection. Server-controlled player/sector groups receive only authorized updates. Notify a player of their own changes, and players at a planet of relevant market/presence changes. Do not broadcast the entire galaxy, cargo manifests, balances, or private discovery histories.

## 7. API outline

| Endpoint or tool | Responsibilities | Status |
|---|---|---|
| `/api/session` | Local CSRF token/session setup | Implemented; account sessions and identity-bound CSRF tokens |
| `/api/account/*` | Invitation registration, sign-in/out, password changes | Implemented; invitations/recovery managed by CLI |
| `POST /api/game/land`, `POST /api/game/launch` | Retry-safe flight transitions | Implemented |
| `POST /api/game/routes` | Free shortest-route preview through discovered sectors | Implemented; UI targets Terra |
| `POST /api/game/route-steps` | Retry-safe discovered-sector jump with expected origin/hull | Implemented |
| `GET /api/game/state` | Player, cargo, energy, sector, filtered map, landed markets, recent events | Implemented |
| `GET /api/game/map` | Personal discoveries/frontier in a centered viewport, at most 200 nodes | Implemented; initial 80-node map remains in state |
| `POST /api/game/jumps` | Commit one adjacent jump | Implemented |
| `GET /api/game/planet` | Separate planet query | Planned if needed; currently included in state |
| `POST /api/game/trade-quotes` | Exact offer for a quantity | Implemented |
| `POST /api/game/counteroffers` | Planet bargaining response and protected offer | Implemented |
| `POST /api/game/trades` | Validate and settle an offer | Implemented |
| `POST /api/game/shipyard/quotes` | Free hull/hold purchase preview; current catalogue included in state | Implemented |
| `POST /api/game/shipyard/purchases` | Confirm price, current hull/capacity, funds, cargo; retry-safe settlement | Implemented |
| `GET /api/game/events` | Persistent event history; active game ID, 1–100 limit, exclusive sequence cursor | Implemented; newest first |
| `GET /api/game/leaderboard` | Fixed-value net worth; optional game ID for archived final standings | Implemented for participating pilots and archived final standings |
| `POST /api/game/tutorial` | Save optional guide reminder preference; progress follows committed gameplay | Implemented |
| Admin CLI | Status, init, reset preview/confirmation | Implemented; no reset HTTP API |
| Account/invitation CLI commands | Bootstrap, invitation create/list/revoke, account list/suspend/restore/recover | Implemented; offline filesystem administration |
| `/hubs/game` | Authenticated notifications/presence | Implemented; browser journeys pending |
| `/health/live`, `/health/ready` | Liveness/readiness | Implemented; HTTP verification pending |

Define request/response contracts and consistent problem responses. Mutations are authenticated, CSRF-protected, rate-limited, and bounded. Do not trust a client-supplied player ID or requested hub group. Validate payload length and command text; never interpret command entry as executable code.

## 8. Implementation milestones

Estimated focused engineering effort: 102-170 hours including manual resets and foundations for larger universes, excluding substantial visual redesign, later combat, and final 10,000-sector rollout tuning. This is a planning range to revise after the first playable build; calendar duration depends on available time.

| Milestone | Deliverable | Acceptance gate | Estimate |
|---|---|---|---|
| M0 — Bootstrap | Solution, pinned tools, Angular shell, SQLite schema migrations, CI | Clean checkout builds; database opens; health checks pass; no secrets committed | 6–10 h |
| M1 — Explore | Seeded universe, player state, navigation, energy, fog of war, basic cockpit | Sector 12 can jump to a connected 72; invalid jumps fail; discoveries survive restart | 12–20 h |
| M2 — Trade | Quotes, stock/demand, credits/cargo, replenishment, ledger, retry safety | Complete a profitable route; concurrent/retried trades cannot create money or cargo | 18–28 h |
| M3 — Progress | Shipyard, three hulls, upgrades, tutorial, personal events, leaderboard | Profits buy useful upgrades; capacity limits and leaderboard valuation are consistent | 10–16 h |
| M4 — Friends | Invite accounts, authorization, presence, notifications, reconnect handling | Two invited users play independently against shared stock; privacy and CSRF checks pass | 16–26 h |
| M5 — Polish and tune | Finished cockpit, keyboard commands, route preview, accessible states, economy tuning | New player completes tutorial without developer assistance; errors give useful recovery actions | 14–24 h |
| M6 — Operate and release | VPS package, TLS, backups/restore, load check, runbook, release notes | Restore verified; 20-player target exercised; friends can play at the public URL | 14–26 h |
| Reset and scale work across M1/M4/M6 | Configurable generation, game identity, admin CLI/service, transactional activation, stale-client handling | Reset changes graph and progression, preserves accounts, and survives failure/retries; all three graph sizes validate | Additional 12-20 h |

Implement financial integrity in M2 rather than postponing it to multiplayer. Use an explicitly development-only local identity until M4; it must not be enabled in any publicly exposed environment. Early public friend testing begins only after invite authentication and authorization exist.

Milestone M2 is the first playable trading build. M4 is the first friend-test candidate. M6 is the version 1 release.

Growth checkpoints after version 1: first enable and playtest 1,000-sector new games; then profile and enable 10,000-sector games with bounded map rendering. These are rollout checkpoints, not automatic expansions or time-based resets.

## 9. Verification strategy

Domain tests: graph connectivity and determinism across representative seeds; adjacent-only movement; energy cap and elapsed-time recovery; cargo capacity; ship changes; pricing bounds, spreads, and transaction arithmetic.

SQLite integration tests: migrations; save/reload; rollback on failure; simultaneous buys against limited stock; two trades competing for one player's balance; duplicate request races; timestamp recovery after restart; quote invalidation; unauthorized access and discovery filtering. Use a real file-backed SQLite database with the application WAL and transaction settings; an in-memory substitute does not prove restart, backup, or locking behavior.

Browser tests: invite redemption and sign-in; discover/jump/buy/sell/upgrade; reload restores progress; expired session recovery; disconnect/reconnect state refresh; invalid quantity and stale quote feedback; keyboard navigation. Keep a small number of complete user journeys rather than tests that reproduce component implementation details.

Performance check: seed a representative universe and simulate 20 active users moving and trading. Initial target is p95 command latency below 500 ms on the selected VPS, excluding internet transit; measure memory, database contention, CPU, and reconnect behavior. Record hardware and results rather than claiming an unmeasured player capacity.

Economy playtest: aim for a meaningful first upgrade in roughly 20–40 minutes. Check at least one good starter route, alternative routes after depletion, no free same-planet round-trip profits, no negative inventory, and no permanent starter starvation when several users trade together.

Reset verification: preserve accounts/roles while resetting progression; ensure all players enter the same new game; change the whole-graph fingerprint; reject stale quotes and moves; race a reset against a trade and two reset requests against one another; verify unauthorized resets fail; verify generation/backup failures leave the original game playable; verify atomic activation across process restart; verify reconnects do not restore old discoveries. Test generation at all three sector counts and benchmark bounded map payloads with a fully explored 10,000-sector player before that rollout.

## 10. Deployment and operating cost

Develop locally with .NET and SQLite; Docker is optional. The current authenticated build remains loopback-only pending release hardening and HTTP/browser verification. For authenticated friend testing, optionally expose the local application through Cloudflare Tunnel; uptime still depends on the host computer and internet connection. Use a proper hostname for a stable friend-facing address.

For version 1 release, rent a small Linux VPS with approximately 2–4 GB RAM as an initial sizing hypothesis. Run Caddy and one application container with a persistent local SQLite data volume on that host; no separate database service is required. Build Angular and .NET artifacts in CI or locally; avoid consuming the smallest server's memory building release images.

Planning budget: approximately $10–$20/month for the VPS, with domain registration, taxes, off-host backup storage, and provider extras budgeted separately. Verify the selected provider's current price and availability before purchase. No hosting account, paid resource, domain, or deployment is created by this planning task.

Operational requirements:

- Persist the SQLite data directory and ASP.NET Core Data Protection keys across container replacements.
- Keep the database private; expose only the web entry point and restricted administrative access.
- Store secrets outside source control. Configure trusted proxies, HTTPS cookies, CSRF validation, request limits, and bounded logs.
- Create the initial administrator through a one-time deployment operation; never ship a default password.
- Create consistent snapshots with the SQLite backup API, verify integrity, and upload encrypted backups daily to off-host storage; retain seven daily and four weekly copies initially.
- Test a restore before launch and document a daily-backup recovery point of up to 24 hours.
- Store migrations with the release. Back up before schema changes, apply migrations as a deployment step, and document rollback limitations for incompatible schema changes.
- Provide maintenance mode, readiness checks, restart policy, disk usage checks, and an update procedure.
- Admin recovery uses an expiring one-time reset link/token and forces a password change; do not add a paid email dependency to version 1.
- No automated destructive universe resets. A reset requires a backup and an explicit administrator operation.

## 11. Version 1 release checklist

- [ ] All milestone acceptance gates pass.
- [ ] A friend completes the tutorial and first upgrade using only the interface.
- [ ] Shared markets behave correctly under concurrent trades and retries.
- [ ] Restart preserves credits, cargo, location, discoveries, and recovery timestamps.
- [ ] Uninvited users and suspended accounts cannot play.
- [ ] Map and hub responses do not expose other players' private state.
- [ ] Production cannot enable the development identity accidentally.
- [ ] Browser sessions, HTTPS, CSRF, rate limits, and secret handling are verified.
- [ ] Backup restoration works on a clean database and is documented.
- [ ] Load measurements support the initial friends-group target.
- [ ] Manual reset regenerates the universe, preserves accounts, resets game progression, and rejects old-game commands.
- [ ] Reset backup/failure recovery and atomic activation have been verified.
- [ ] Generation validates 250, 1,000, and 10,000 sectors; public rollout remains gated by map and performance checks.
- [ ] Ongoing hosting cost and backup responsibilities are understood.
- [ ] Choose an original public name and use original writing, assets, and commodity names.

## 12. First implementation session

1. Initialize source control and ignore generated files and secrets.
2. Pin a stable .NET 10 SDK and an Angular-compatible Node version.
3. Create the solution and project references; create the Angular shell.
4. Add SQLite persistence, schema migrations, configuration examples, and health endpoints.
5. Add the first migrations for universe, sectors, connections, development player, ship, and discoveries.
6. Implement seeded generation and connectivity verification.
7. Render sector 1, adjacent jump buttons, and a minimal discovered map.
8. Implement one validated jump, persist the result, and verify reload/restart behavior.

The first concrete demonstration should be jumping between connected numbered sectors in the browser, with the game remembering the player's location.

## Trading milestone decisions

- Commodities: ore, provisions, equipment; one unit occupies one hold.
- Planets have no fixed economy type. Each planet buys and/or sells its generated selection of products; unavailable products cannot be traded there. Each commodity has one direction per planet. Terra and the first-route neighbor reserve complementary equipment/ore directions for the tutorial; their remaining availability is random.
- Initial supply/demand cap: 200 units per commodity; replenish one unit per minute, preserving partial elapsed minutes and stopping at the cap.
- Initial export/import base prices in credits: ore 20/35, provisions 25/40, equipment 60/90. Scarce exports cost more; depleted demand pays less. Sum per-unit prices across the entire quantity.
- Offer acceptance includes game ID, sector, commodity, side, quantity, expected total/revision, and request ID. Changed markets reject old quotes; no silent repricing.
- Cargo, credits, current-planet market rows, event entries, ledger, and retry receipt commit in one SQLite immediate transaction.
- Quotes do not mutate economic state. Replenishment is calculated from persisted timestamps; its effective revision changes when replenishment changes stock.
- The client keeps the original request ID for an ambiguous trade retry. Buy/sell commands request offers; only explicit Accept offer commits them.
- Schema 3 upgrades existing saves with a pre-migration SQLite snapshot. Browser verification remains distinct from compiled UI and automated domain/persistence checks.

## Bargaining rules

- Counteroffers propose the total for the whole quantity. Buyers propose less; sellers ask for more.
- Allow up to three counteroffers per offer, with at most a 5% concession from the original market total. These are initial balance defaults. Each new offer draws a hidden tolerance from its planet's stable temperament and a fresh offer mood, within that ceiling. Re-requesting an offer can change the hidden tolerance; continuing or retrying the same offer cannot.
- Accept a proposal within the planet's limit. Otherwise counter at the planet's concession pace, reaching that offer's hidden limit on the final round. Round to whole credits conservatively.
- Each response carries an authenticated, encrypted offer bound to universe, sector, commodity, direction, quantity, market revision, opening/agreed prices, round, and original expiry. The client cannot set the agreed price or add bargaining rounds.
- Offers expire five minutes after initial issuance. Negotiations are read-only with respect to the economy. Only a confirmed trade changes cargo/credits/stock and records the negotiated total atomically.
- Existing unsigned full-market-price trades remain compatible; discounted or premium settlements require a verified offer. Preserve retry IDs and payload fingerprints.
- Protected offers now also bind to authenticated pilot identity; they cannot be used by another pilot.

## Separate administration implementation

StarTours.Admin is a dedicated C# console project sharing the tested persistence/reset implementation. Commands are status, init, and reset. The web navigation service no longer exposes a reset method, the browser contains no reset controls/code, and the former /api/dev/reset route returns not found. The selected database path is shared across tools, status/preview opens SQLite read-only, and a cross-process file lease prevents a cooperating web host and admin writer from using the database concurrently. Existing schema and game progress are unchanged merely by deploying these tools.

## Approved playtest economy expansion (December 4, 2026)

Implemented ten commodities, randomized production/consumption activities, input-limited batch recipes, stock-responsive prices with varied capacities/rates/anchors, local shortage bulletins, a private dated market notebook, and catalog/search UI. New generation-5 universes activate the model. Schema 8 preserves existing worlds and keeps their classic behavior until an explicit reset. See TEN_COMMODITY_ECONOMY.md. Both builds and 188 backend / 54 client tests pass; human playtesting and the latest expanded browser run remain separate. Release tasks remain deferred at the user's request.
