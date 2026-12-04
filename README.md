# Star Tours

An original sector-based space trading game inspired by classic BBS games. This repository implements navigation, planet landing, trading/bargaining, shipyard progression, a saved first-route guide, paginated history, and shared net-worth standings, invitation-only accounts, and independent pilots trading against shared markets. Authenticated SignalR updates keep the cockpit synchronized with shared markets and show nearby pilots. HTTP reconciliation remains available when live delivery drops.

See [current feature status](docs/FEATURE_STATUS.md) for implemented versus planned features, [the backlog](docs/BACKLOG.md) for task status, and [operations](docs/OPERATIONS.md) for admin and recovery procedures. Latest recorded validation: both builds and 188 .NET test cases and 54 client tests pass. The last user-reported browser success predates the new economy. The current authenticated HTTP smoke passed; the latest browser attempt could not launch Edge in this environment. Broader visual/accessibility review and GitHub CI execution remain pending.

## Implemented

- Seeded, connected universes at 250, 1,000, and 10,000 sectors.
- Adjacent-sector travel, energy recovery, personal discoveries, and a bounded map.
- Angular command deck with jump buttons, keyboard commands, ship status, and event log.
- SQLite tables for games, sectors, connections, player state, discoveries, events, and retry receipts.
- Transactional jumps; duplicate request IDs cannot charge travel energy twice.
- Separate admin CLI for inspecting, creating, and resetting universes, with verified backups, optional preview/game-ID confirmation, and the one-command reset shortcut. No reset controls or reset HTTP endpoint are exposed in the game.
- Persistence across application restarts.
- Named planets, `land` and `launch` commands, saved landed status, and a planetary exchange panel. Launch is required before jumping; landing is required before trade negotiations.

Planetary trading supports ten commodities with real production/consumption in new universes; old saves retain their classic exchanges. Request and accept exact offers through the Trade station. Terra's shipyard offers cargo upgrades and Courier, Hauler, and Pathfinder hulls. Accounts and shared-market multiplayer are implemented. SignalR browser integration is implemented; public deployment remains on the backlog. Negotiation includes up to three counteroffers: propose a lower buying total or a higher selling total, receive acceptance or a planet counteroffer, and explicitly accept to complete the trade.

## Run locally

Prerequisites: .NET 10 SDK (the repository pins 10.0.404), Node/npm, and a compatible Angular toolchain. Docker is not required.

```powershell
cd C:\Users\icode\OneDrive\src\StarTours
.\scripts\dev.ps1
```

Open <http://localhost:5127>. The script installs frontend dependencies when needed, builds Angular into the ASP.NET Core static directory, and runs the backend in Development. Use `-SkipClientBuild` only after building the frontend once.

Try a neighboring sector button or type `jump <sector>` in the command field. `land` lands on the current planet; `launch` returns to space. `planet`, `status`, `map`, `cargo`, and `help` inspect the current state. `trade` opens the exchange after landing. `buy equipment 20` or `sell ore 20` requests an offer; inspect the exact total, optionally bargain using Make counteroffer, and click Accept offer to commit. Credits, cargo, and market stock are saved atomically. Universe administration is separate; use the admin CLI documented below.

By default, the database is `%LOCALAPPDATA%\StarTours\game.db`, outside the OneDrive source folder. Keep a live SQLite database on a local disk, not in OneDrive, a shared folder, or network storage. Override with `-SavePath C:\some-local-directory\game.db` if needed. The restricted coding session uses an explicitly selected writable temporary directory for runtime checks.

This build supports separate authenticated pilots and refuses to start outside Development. It also rejects non-loopback connections, non-local Host headers, and forwarded requests. Public hosting/tunneling remain disabled pending release hardening, browser journeys, and hosting verification.

## First account and invitations

Stop the game server, then create the first administrator account from the repository root:

```powershell
dotnet run --project src/StarTours.Admin -- account bootstrap --username Scott
.\scripts\dev.ps1
```

Bootstrap works once and links the existing local ship, credits, cargo, discoveries, guide, and history to that account. Copy the generated initial password from the CLI, log in, and choose a new password when prompted. It does not reset the universe. If the database has not been created yet, run the CLI `init` command first. When using a custom save path, pass the same `--database` path to all admin commands.

To create a single-use invitation, stop the server and run:

```powershell
dotnet run --project src/StarTours.Admin -- invite create --hours 72
```

Restart the server, and the invited player can choose **I have an invitation**, enter the token, and create their own pilot name/password. Invitations store only a hash, expire, and cannot be reused. Names use 3â€“24 letters/numbers/underscores; passwords use 12â€“128 characters. Registration never grants administrator privileges.

Use separate browsers or a private window to test two pilots locally. Each pilot has independent progression and private exploration/history, while market stock/demand are shared. Switching pilots in another tab invalidates the stale tab's game context. The **Account** station changes passwords; **Log out** ends the current session. Suspension, restoration, and password recovery remain CLI-only:

```powershell
dotnet run --project src/StarTours.Admin -- account list
dotnet run --project src/StarTours.Admin -- account suspend --username Trader
dotnet run --project src/StarTours.Admin -- account restore --username Trader
dotnet run --project src/StarTours.Admin -- account recover --username Trader
dotnet run --project src/StarTours.Admin -- invite list
dotnet run --project src/StarTours.Admin -- invite revoke --id INVITATION_ID
```

Stop the server for these commands. Recovery prints a new initial password once, invalidates old sessions, and requires a password change on login. Never publish generated passwords or invitation tokens. Resets preserve accounts, invitations, suspensions, and admin identity while starting game progression fresh. This build still binds to loopback; public hosting is pending. Live presence and notifications are implemented.

## Build and verify

```powershell
dotnet build StarTours.sln
dotnet test StarTours.sln
node --test tests/auto-navigation.test.mjs tests/live-reconciliation.test.mjs tests/live-session.test.mjs tests/session-request.test.mjs tests/login-startup.test.mjs
```

For an isolated environment that blocks VSTest's localhost transport, the same xUnit test methods can run without a testhost connection:

```powershell
dotnet run --project tests\StarTours.Tests
```

The suite also covers a profitable equipment/ore round trip, same-request trade retries, separate-connection write contention, stale quotes, quantity/capacity/funds checks, transaction rollback, market replenishment, and old-save upgrades. It covers graph connectivity/determinism at all three sizes, bidirectional connections, adjacency enforcement, energy recovery, fog of war, bounded map payloads, concurrent duplicate jumps, restart persistence, reset snapshots, stale commands, rollback, and corrupted-database handling.

## Development constraints

Package downloads and Docker engine access were unavailable in the initial coding session. Angular 20.3.12 remains a cached development bootstrap and must be upgraded before public release. SQLite now references Microsoft.Data.Sqlite.Core 10.0.15 and SQLitePCLRaw.bundle_e_sqlite3 3.0.5, replacing the vulnerable cached bundle_green 2.1.10. Restore these packages from NuGet; do not disable vulnerability audits or fall back to the old native library. The test suite also checks that the loaded native SQLite version includes the CVE-2025-6965 fix. Run dependency audits and verification before release. The application remains local-only in the meantime.

The first persistence migration uses explicit parameterized SQLite commands. EF Core integration is still pending; domain/application interfaces keep persistence separate. Schema 6 scopes player state, discoveries, cargo, events, ledger, and retry receipts by game and pilot ID while planetary markets remain shared.

## Project structure

| Project | Purpose |
|---|---|
| `StarTours.Domain` | Generation, sectors, player rules, energy, discoveries |
| `StarTours.Application` | Game-scoped commands, state projection, map filtering |
| `StarTours.Infrastructure` | SQLite schema, transactions, backup API, persistence |
| `StarTours.Admin` | Separate console application for status, initialization, and reset |
| `StarTours.Web` | Local HTTP endpoints, CSRF protection, Angular asset hosting |
| `StarTours.Client` | Angular command deck and map |
| `StarTours.Tests` | Domain and real SQLite persistence tests |

See [the implementation plan](docs/VERSION_1_IMPLEMENTATION_PLAN.md) and [the backlog](docs/BACKLOG.md).

Existing navigation saves upgrade automatically to named planets without resetting sector connections, credits, or discoveries. The upgrade creates a verified SQLite snapshot under the save directory's `backups` folder first. Restart the application and rebuild the client to load the new flow.

## First trading route

1. Return to sector 1 and land on Terra.
2. Request an offer to buy 20 equipment, then accept it.
3. Launch and jump to sector 1's lowest-numbered neighbor, whose planet buys equipment and sells ore.
4. Land, request an offer to sell the equipment, and accept it.
5. Buy ore there, then launch and bring it back to Terra to sell.

Prices depend on remaining supply/demand and the full quantity, so the displayed next-unit price is not a promise that every unit in a large order costs the same. A stale offer is rejected rather than repriced silently. Stock/demand initially cap at 200 units and recover one unit per minute. Trades and quotes require landing; one cargo unit occupies one hold.

SQLite schema version 3 adds cargo, per-planet markets, and an immutable transaction ledger. Existing saves receive a verified pre-upgrade backup and retain credits, location, discoveries, and landed state. A new-game reset clears active-game cargo, markets, and ledger scope along with other progression.

## Compact command deck

Sector/planet details, landing/launch, and neighboring jump buttons share a compact flight panel. Map, Trade, Shipyard, Cargo, Log, Guide, Standings, and Account occupy a single switchable station beside it on desktop, rather than stacking down the page. Landing opens Trade automatically; launching or jumping returns to Map. Trading stays selected after a completed transaction.

The credit/cargo/energy strip and command entry remain outside the scrolling station on desktop. An offer replaces the quantity form while bargaining. `map`, `trade`, `shipyard`, `cargo`, `log`, `guide`, and `standings` open their corresponding stations. Narrow screens use a stacked layout with compact jump controls and sticky command entry. Browser visual verification is still pending in this session.

## Return to Terra

Click **Return to Terra** in the flight panel, or type `home`, `return`, or `terra`. This prepares a free preview of the shortest route through discovered sectors, with jump count, hull-specific energy cost, and an expandable sector list. The visible map highlights route connections within its local neighborhood; planning uses the complete discovery history.

Confirm **Begin return to Terra**, or **Launch and return to Terra** when landed. The ship follows one validated jump at a time, paying normal energy per completed jump. A warning appears if energy cannot cover the whole route; travel stops at the last affordable sector. Arrival leaves the ship in space in sector 1, ready to land manually.

**Cancel travel** or the `cancel` command stops after the current in-flight command finishes. Travel also stops on connection failure, reset, insufficient energy, a changed hull/location, or a rejected jump. An uncertain command is never repeated automatically. Reloading/closing the page stops further queued travel; any command already sent can still complete. A new preview is required to continue. This adds no database migration or reset requirement.

The client travel tests use the installed TypeScript package; run `npm ci` in `src/StarTours.Client` before running them on a fresh checkout. They test the actual route controller without requiring a browser.

## Guide, log, and standings

Open **Guide** or type `guide` for a six-step route from Terra through the lowest-numbered connected sector and back to a shipyard purchase. Progress and the optional reminder preference survive restarts. The guide can prepare an offer from the current market; you still bargain and accept it yourself. Any positive trade quantity advances its matching step. You can explore freely and return to the guide later.

Open **Log** or type `log` for saved history. **Load older events** fetches another 20 entries; **Latest events** returns to current activity. Older builds retained only the last 100 events, so only that retained history can be migrated. Future events remain available through pagination.

Open **Standings** or type `standings` for net worth: credits plus fixed cargo values, hull catalog value, and installed-hold value. It ranks pilots who have entered this universe, with catalog-based aggregate asset values. Final standings are frozen on reset and can be retrieved using `/api/game/leaderboard?gameId=OLD_GAME_ID`. See [feature status](docs/FEATURE_STATUS.md) for the valuation rules and history API.

Schema 5 adds tutorial state, event history, and final-standings archives. Existing saves receive a verified backup and retain their universe and progression. A restart and frontend rebuild are sufficient; no reset is needed.

## Shipyard

Land on Terra in sector 1, then use the shipyard panel or type `shipyard`. Preview an additional-holds upgrade or a hull purchase, inspect the total cost and resulting capacity, then click **Confirm purchase**. Five Courier holds cost 1,250 CR and increase capacity from 20 to 25.

Courier starts at 20 holds and supports 40; Hauler starts at 60 and supports 120; Pathfinder starts at 30 and supports 60. The Hauler costs 20,000 CR and uses two energy per jump. The Pathfinder costs 15,000 CR and recovers one energy every three minutes. Other hulls recover one every five minutes. All energy caps remain 100. See [feature status](docs/FEATURE_STATUS.md) for the full initial price table.

Purchases replace your ship at full price without trade-in credit. Cargo transfers intact; existing hold upgrades do not transfer to the replacement hull. The shipyard refuses any switch whose starting capacity cannot fit your cargo. Previewing costs nothing; confirmation revalidates funds, cargo, and the current ship. Repeating a committed request cannot charge twice.

Schema 4 saves hull identity and shipyard retry receipts. Existing schema 1/2/3 saves migrate transactionally after a verified backup, retaining progress and receiving the Courier hull identity. No universe reset is needed. Restart the server and rebuild the frontend to use this feature.

## Bargaining

Use the **5**, **10**, **15**, or **Max** buttons to fill in a trade quantity, or **âˆ’5/+5** to adjust it in steps of five. Adjustments stop at one and the currently allowed maximum; unavailable presets are disabled. Max accounts for cargo, free holds, credits, and stock/demand. Manual entry remains available. These controls only select a quantity; **Request offer** and **Accept offer** are still separate actions.

After requesting an offer, enter your proposed total in credits and click **Make counteroffer**. For an opening buying offer of 375 CR, try 365 CR. The planet may accept or counter with another total. When selling, ask for more instead. There are three counteroffers per offer; after those, accept the final amount or walk away. An agreement does not itself trade cargo: **Accept offer** is still required.

Keyboard equivalents: offer 365 (or counter 365), accept, and cancel. These operate on the current offer. Proposed prices are totals for the full quantity, not prices per unit.

Offers are verified on the server, expire five minutes after the initial request, and become invalid when the market changes. Bargaining does not extend the original expiry. The agreed total is used for credit movement, event messages, and the transaction ledger. This update does not require a database migration or reset.

## Admin CLI

Universe administration lives in a separate console application, not the game interface or HTTP API. Run these from the repository root:

```powershell
dotnet run --project src/StarTours.Admin -- status
dotnet run --project src/StarTours.Admin -- reset --sectors 1000
```

The reset command above only previews the change and prints the current game ID. To execute it, stop the game server with Ctrl+C, repeat the same command, and append the exact --confirm GAME_ID shown by the preview. Confirmation is tied to that specific universe; stale IDs are rejected. Omitting --sectors retains the current size. Choices are 250, 1000, or 10000.

To create a database at a new location:

```powershell
dotnet run --project src/StarTours.Admin -- init --sectors 250 --seed 1992 --database C:\StarToursData\game.db
```

Init refuses to overwrite any existing database. Reset uses a fresh random seed, archives the old game, creates and verifies a pre-reset SQLite backup, and starts player progression over. It does not run on a schedule.

Both the CLI and web host use Game__SavePath when configured, otherwise LOCALAPPDATA/StarTours/game.db. The CLI --database option overrides that location; always check the full database path printed by status/preview. A custom database initialized above must also be selected when starting the game with scripts/dev.ps1 -SavePath.

The web host holds an exclusive lifetime lease on the selected database. Admin init/reset must acquire that same lease, so mutations are refused while the updated server is running. Status and preview remain available. Stop and restart the host after deploying this change so it uses the new lease behavior. A leftover .instance.lock file is harmless: the open OS handle determines whether it is locked, and crashes release that handle automatically.

CLI administration uses filesystem permissions and runs on the machine that owns the database. It is not a player-facing remote admin service. After a confirmed reset, restart the web host and refresh the browser. Existing saves require no schema change for this separation.

## Multiplayer synchronization

The cockpit uses Microsoft’s SignalR client to subscribe to private pilot updates and market/presence hints in the current sector. The status strip shows the live connection and nearby pilot names. Hints trigger authoritative HTTP reads as soon as any in-flight command finishes. A 15-second fallback refresh also reconciles missed hints and market replenishment. This updates shared markets and the currently open log/standings station. A network failure marks the link as reconnecting and cancels queued travel; recovery reads current state and discards unaccepted previews. An uncertain purchase keeps its original request ID for an explicit retry. No command is replayed automatically. A session expiry or account change clears the previous pilot's caches; game changes clear old routes/history. Requests time out after 15 seconds.

The authenticated `/hubs/game` SignalR endpoint exposes only `Watch(pilotId, gameId)`. It derives sector membership from the saved pilot and validates the current account security stamp on every Watch. Call Watch every 15 seconds; the server removes missing/revoked connections on a 15-second sweep after a 45-second heartbeat lifetime. Multiple tabs count as one pilot in presence. `Changed` messages carry only `{ gameId, kind }`, where kind is `pilot`, `market`, or `presence`; consumers refetch state. Mutations send hints after commit, and notification failure cannot roll back or fail a completed command. Logout disconnects that pilot's live connections.

The client pins `@microsoft/signalr` 10.0.0. Automatic reconnect uses delays of 0, 2, 5, and 10 seconds; failed starts and exhausted reconnects retry after five seconds. Each start/reconnect revalidates the HTTP session, resubscribes with the current pilot/game, and refetches state. Watch runs every 15 seconds even during auto-navigation. Logout, password changes, pilot switches, and new universes retire the old connection; its late callbacks cannot affect the next session. Presence responses include the game and sector so a late response cannot show pilots from the previous location. No schema migration or reset is required. Browser journey verification remains pending because of this coding environment’s localhost restrictions.

The login form fetches fresh session context before submitting credentials. If the server explicitly rejects an expired antiforgery token before doing any work, the client renews session context and resubmits the exact request once. Incorrect passwords, network failures, other errors, and a changed pilot never trigger that retry. Initial-password changes use the authenticated token issued after login. A socket-free endpoint regression test exercises stale-token rejection, renewal, login, and the initial password change using the actual account endpoints, cookie handler, and antiforgery service.

## Browser journeys

Run `.\scripts\browser-tests.ps1` from a normal Windows PowerShell window to build and exercise the isolated browser journeys. See [browser verification](docs/BROWSER_TESTING.md) for coverage, prerequisites, and the manually triggered GitHub workflow. The full browser journey passed in normal PowerShell, including two-browser reset recovery. Edge still cannot launch inside the restricted coding session; GitHub CI execution and broader visual/accessibility review remain pending.

## Map controls

The map shows sectors/connections and ship, discovery, and route highlights; there are no planet markers. Scroll up/down over the map to zoom around the mouse pointer, or use the +/- buttons. Drag with the mouse or one finger to pan. When the map has keyboard focus, arrow keys pan, +/- zoom, and 0 resets the view. Center brings the current ship into view without changing zoom; Reset fits the local neighborhood. Zoom and camera position remain fixed across movement, automatic return travel, station changes, and background refreshes. Reloading, switching pilots, or entering a new universe starts with a fitted view. The initial map contains up to 80 nearby sectors. Larger personal maps load the visible area as you pan or zoom, with at most 200 nodes per response. Dense views show a zoom-in hint and allow up to 20x zoom. Map updates preserve the camera and never block flight controls.

## Random planet markets

New universes use generation version 3: ordinary planets are assigned one to three distinct products when the universe is created. Each included product independently either sells to the player or buys from the player. Absent products cannot be traded there. Planets have no Mining/Agricultural/Industrial classification. Product configurations are saved for every planet, including unvisited ones, and remain fixed across landings, restarts, and different pilots; stock and demand still replenish normally.

Terra and its lowest-numbered neighbor retain complementary equipment/ore directions for the first-route guide. Their third product, if present, remains random. Other planets may buy everything they handle, sell everything they handle, or have a mixture. Prices, bargaining, capacity, shared-market settlement, and retry protection work as before.

Schema 7 stores per-planet product configurations. Upgrading an existing save creates a verified backup and preserves its existing product directions, stock, prices, revisions, account identities, progression, and universe. Existing markets are not rerolled. New randomized layouts apply to newly created universes, including a separately confirmed administrator reset. Stop and restart the server with `.\scripts\dev.ps1` to rebuild and migrate; no automatic reset is performed.

Station tabs support Left/Right arrows and Home/End, skipping unavailable Trade and Shipyard stations. Tab enters the selected station content. Keyboard skip links jump to main content, the station, or command entry. Touch controls have larger targets, and map feedback includes loading, retry, and empty-view guidance. These changes have a passing client build, unit coverage, and a passing expanded browser journey in normal PowerShell (1 passed, 0 failed; about 30 seconds).

Economy/progression checks and the reproducible balance tool are described in [economy tuning](docs/ECONOMY_TUNING.md), with a generated [baseline report](docs/ECONOMY_BASELINE.md). Guide sales now suggest the actual carried load, limited by demand, and remain on the sale step after partial trades. The conservative five-unit purchase suggestion is retained. No universe reset is needed.

The map always retains your current sector, every directly connected sector, and their links when loading a zoomed viewport. These nodes count toward the 200-node limit. When your ship is in view and a connected sector is offscreen, a numbered boundary indicator identifies it. Zoom and camera position are preserved.

## Planet names and quick universe reset

New universes use generation 4: 400 hand-authored planet names plus word combinations for a catalog of 17,803 unique names. Examples include Aurelia, Halcyon, Moraine, Wayfarer, Nautilus, Caldera, Obsidian, and Firefly. Names no longer reuse the sector prefix or append sector numbers. Terra remains Terra. Names are deterministic for a seed and unique within each universe; existing saves retain their names. Connections, placement, and product generation use their existing independent random streams.

Stop the server with Ctrl+C, then reset in one command:

```powershell
. .\scripts\commands.ps1  # once per terminal; dev.ps1 also loads this automatically
reset-universe 1000
.\scripts\dev.ps1
```

Supported sizes: 250, 1000, and 10000. This immediately resets the selected universe without copying a game ID or typing a second confirmation command. It creates a verified pre-reset backup, archives the old standings, and preserves accounts, passwords, and invitations. Player progression and markets start fresh. It refuses an active server or another administrator writer. The new world includes the expanded planet names. Your current world is never reset just by installing the update.

Use `reset-universe 1000 -Database "C:\path\game.db"` for an explicit database, or invoke `scripts/reset-universe.ps1` directly. The existing `reset` preview and exact-game-ID confirmation commands remain available. For direct CLI access: `dotnet run --project src/StarTours.Admin -- reset-universe 1000`.

See the [curated planet-name list](docs/PLANET_NAMES.md) to review the 400 standalone names. Latest verification: solution build and 188 .NET cases pass; the PowerShell reset shortcut was exercised on an isolated database.

Planet bargaining now combines a stable local temperament with a fresh hidden tolerance on each new offer. Reasonable proposals are accepted; aggressive ones can draw different counteroffers and concession speeds. The same protected offer retains its terms across retries and its three rounds, and no trade occurs until confirmation. This works in existing universes without a reset.

## Ten-commodity economy playtest

New generation-5 universes have Food, Water, Ore, Metals, Fuel, Chemicals, Electronics, Machinery, Medicine, and Luxury goods. Random planetary activities consume actual inputs and create output batches; shortages can stop production. Prices react to local stock/demand, and capacities, rates, and price anchors vary. The Trade station includes activity, filtering, supply-chain reference, and local bulletins. The Markets station remembers only your personally recorded prices, with dates rather than live remote inventories.

Existing saves migrate safely to schema 8 and keep their names, markets, progression, and classic recovery. To activate the complete new economy, stop the server, load `. .\scripts\commands.ps1`, run `reset-universe 1000`, then start `.\scripts\dev.ps1`. Reset creates a verified backup and preserves accounts while starting player progression over. No real user universe was reset during development.

See [the economy guide](docs/TEN_COMMODITY_ECONOMY.md) for recipes, behavior, and morning startup instructions. Both builds, 188 backend cases, and 54 client tests pass. The new browser journey assertions are prepared and syntax-checked but have not been executed here.

The final live HTTP check passed login/password setup, the ten-good catalog, a new-commodity trade and duplicate retry, market notebook persistence, host restart, travel observations, a 1,000-sector reset, and stale-notebook refusal. This used only an isolated fixture; no real user universe was modified.
