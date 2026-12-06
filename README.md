# Star Tours

Star Tours is a space trading and exploration game where you captain a small ship in a vast, unfamiliar universe. Starting from Terra, you set out to discover new worlds, find profitable trade routes, and build your fortune.

Travel between connected sectors, land on planets, and buy cargo where it is plentiful to sell where it is needed. Each planet trades its own selection of ten commodities, and dealers have different bargaining personalities. Markets change as goods are produced, consumed, and traded, so a profitable route can cool off while new opportunities develop elsewhere. Time keeps the economy moving even when you play alone.

Profits let you expand your cargo capacity and buy better ships. Balance your cargo space and travel energy, keep notes on promising markets, and decide when to trade, explore, or return to Terra. Play solo or invite other pilots into the same universe, where you share markets, see nearby players, and compare your progress in the standings.

[![Build and verify](https://github.com/icodeintx/StarTours/actions/workflows/ci.yml/badge.svg)](https://github.com/icodeintx/StarTours/actions/workflows/ci.yml)

**Development alpha.** The source is MIT-licensed. The application currently runs only in Development on localhost; public hosting, reverse proxies, and tunnels are deliberately blocked. Publishing this repository does not make the game ready for an internet-facing deployment.

## What you can play

- Explore seeded universes of 250, 1,000, or 10,000 connected sectors, with personal discovery and unique planet names.
- Zoom and pan the sector-only map; offscreen jump connections retain visited/unexplored indicators. Arrival centering is configurable and preserves zoom.
- Trade ten commodities against shared, time-driven markets. Local production, consumption, and slow background deliveries keep solo games active.
- Negotiate bounded counteroffers with varied trader personalities. Two refused negotiations pause bargaining on that product for five minutes; ordinary quoted-price trading remains available.
- Buy hulls and cargo upgrades on Terra, follow the first-trade guide, and track cargo, private market notes, history, and standings.
- Register a ship name once per universe. The header gear opens My Ship and Account; navigation preferences remain editable.
- Use invitation-only accounts with independent pilots, authenticated SignalR presence, and HTTP reconciliation when live delivery drops.
- Keep progression in SQLite with transactional trades, retry receipts, migrations, and verified backups before resets/upgrades.

See [feature status](docs/FEATURE_STATUS.md), [the current implementation plan](docs/IMPLEMENTATION_PLAN.md), [economy details](docs/TEN_COMMODITY_ECONOMY.md), and [the backlog](docs/BACKLOG.md) for scope and remaining work.

## Fleet and combat

Eight illustrated ship classes offer different cargo, travel, and defense capacities. Return to Terra to bank your earnings, buy fighters and marines, install protection and sensors, replenish cloak power, and repair damage. Set standing orders before parking: other captains and NPC pirates can attack, including while you are offline. Cloaking helps conceal your ship, and paid docking provides protection. Defeat can cost supplies or the entire ship; bank deposits survive. See [fleet and combat](docs/FLEET_AND_COMBAT.md) for the rules and current playtesting values.

## Run locally

Star Tours is built with Angular, ASP.NET Core, and SQLite.

Prerequisites:

- .NET 10 SDK; `global.json` pins the tested SDK version.
- Node.js 24 LTS, version 24.15.0 or newer. Supported alternatives are listed in the client package's `engines` field.
- PowerShell 7 for the helper scripts. Microsoft Edge is used by default for browser journeys.

```powershell
git clone https://github.com/icodeintx/StarTours.git
cd StarTours

dotnet run --project src/StarTours.Admin -- init --sectors 1000 --seed 1992
dotnet run --project src/StarTours.Admin -- account bootstrap --username YourPilot
.\scripts\dev.ps1
```

Open <http://localhost:5127>. Bootstrap prints an initial password once. Log in, replace it when prompted, and choose your permanent ship name. Initialization and bootstrap are first-run steps; subsequent sessions only need `.\scripts\dev.ps1`.

The server uses `%LOCALAPPDATA%\StarTours\game.db` by default. Keep live databases outside OneDrive, shared folders, and network storage. Use `-SavePath` with the development script and the same `--database` with admin commands for an alternate save. Databases, keys, credentials, generated assets, and backups are excluded from Git.

## Play and settings

Land on a planet to trade and launch before jumping. The first-trade guide introduces the protected Terra/machinery and neighboring ore route. Prices depend on the entire load and current market conditions; a next-unit price is not a guaranteed price for every unit. Repeated runs reduce margins, and elapsed time restores opportunities without requiring other players.

| Command | Action |
| --- | --- |
| `jump 72` or a neighboring sector number | Jump to a connected sector |
| `land`, `launch` | Access or leave a planetary exchange |
| `map`, `trade`, `shipyard`, `cargo` | Open a ship station |
| `markets`, `log`, `guide`, `standings` | View recorded prices, events, help, or valuation |
| `ship`, `account` | Open the settings panels also available from the header gear |
| `home` or `return` | Preview a return route to Terra; confirm before travel |
| `cancel` | Stop automatic travel after any current request completes |
| `buy equipment 5`, `sell ore 5` | Request an offer; confirmation settles the trade |

The display names Food and Machinery keep the saved IDs `provisions` and `equipment`. Friendly aliases such as `food` and `machinery` also work.

A ship name locks after its first save for the current universe, including subsequent hull purchases. Universe resets permit a new name; navigation preferences follow the pilot. See [ship setup](docs/SHIP_SETTINGS.md) and [dealer bargaining](docs/BARGAINING.md).

## Accounts and administration

Stop the server before admin operations. To create a single-use invitation:

```powershell
dotnet run --project src/StarTours.Admin -- invite create --hours 72
```

The invited player selects **I have an invitation** on the login screen. Use separate browsers/private windows to try multiple pilots locally. Password changes are under **gear > Account**; recovery, suspension, and invitations are managed through the CLI. Never publish generated credentials or invitation tokens.

To reset a universe, stop the server and run:

```powershell
. .\scripts\commands.ps1
reset-universe 10000
.\scripts\dev.ps1
```

Resetting creates a verified backup, archives standings, preserves accounts/passwords/invitations, and starts fresh progression and markets. Sizes 250, 1000, and 10000 are supported. Installing an update does not reset a universe. See [operations](docs/OPERATIONS.md) for custom save paths and recovery commands.

## Build and verify

```powershell
Push-Location src/StarTours.Client
npm ci
npm audit --audit-level=high
npm run build
Pop-Location

dotnet build StarTours.sln --configuration Release
dotnet test StarTours.sln --no-build --configuration Release
node --test tests/auto-navigation.test.mjs tests/live-reconciliation.test.mjs tests/live-session.test.mjs tests/session-request.test.mjs tests/login-startup.test.mjs
```

For environments that block VSTest's localhost transport, `dotnet run --project tests/StarTours.Tests` executes the same test methods through the direct runner.

The full rendered journey uses disposable accounts and a separate temporary database:

```powershell
.\scripts\browser-tests.ps1
```

See [browser testing](docs/BROWSER_TESTING.md) for alternate browsers, isolated build outputs, screenshots, and troubleshooting. Stop a running development server before rebuilding its binaries. Tests never reset the normal game save.

CI builds Angular and the .NET solution, runs client/.NET tests, and audits client/browser dependencies. High or critical npm audit findings fail the required `verify` check. NuGet vulnerability auditing is enabled with warnings treated as errors. Full browser journeys run in a separate workflow on PRs into `main` and can also be started manually; a green unit/build check is not a claim that the browser workflow passed.

## Contributing

Use `feature/<description>` branches and PRs into `main`. Required checks and owner review protect `main`; only the owner can use the PR-only review override, which does not bypass the separate integrity checks. See [GitHub workflow](docs/GITHUB_WORKFLOW.md). Please do not commit saves, credentials, dependency folders, or generated build output.

Report security concerns as described in [SECURITY.md](SECURITY.md). Public hosting hardening and broader multiplayer/device testing remain separate release work.

## Project structure

| Project | Purpose |
| --- | --- |
| `StarTours.Domain` | Universe generation, ships, trading, production, and player rules |
| `StarTours.Application` | Game commands, projections, navigation, settings, and progression |
| `StarTours.Infrastructure` | SQLite persistence, accounts, transactions, migrations, and backups |
| `StarTours.Admin` | Separate local administration CLI |
| `StarTours.Web` | Authenticated HTTP endpoints, SignalR, and client hosting |
| `StarTours.Client` | Angular command deck and map |
| `StarTours.Tests` | Domain, service, and real SQLite regression tests |
| `StarTours.Economy` | Read-only deterministic market balance simulations |

## License

[MIT](LICENSE). Copyright (c) 2026 Scott Durrett. Third-party packages retain their respective licenses.
