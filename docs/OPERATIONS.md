# Star Tours — Operations

Updated: December 4, 2026

This runbook describes the loopback-only authenticated multiplayer build. Independent pilots share markets; live presence/notifications, production deployment, and off-host backup automation remain pending. See [feature status](FEATURE_STATUS.md) and [startup instructions](../README.md).

## Start and stop

From the repository root:

```powershell
.\scripts\dev.ps1
```

Open `http://localhost:5127`. Stop the server with Ctrl+C. The script builds the frontend and backend; use `-SkipClientBuild` only if the current frontend is already built.

The host is restricted to Development and loopback access while browser/release hardening and hosting verification remain pending. Public hosting and tunneling are not enabled for this build.

## Database and keys

- Windows default: `%LOCALAPPDATA%\StarTours\game.db`.
- Overrides: `Game__SavePath`, web configuration `Game:SavePath`, or `scripts/dev.ps1 -SavePath ...`.
- CLI `--database` overrides its default. Check the full path printed by status/preview.
- Keep the live database on local persistent disk, outside OneDrive and network shares.
- SQLite uses WAL, foreign keys, full synchronous writes, a busy timeout, and immediate write transactions for mutations.
- Current schema: **6**. Version 1–5 saves receive verified snapshots and migrate transactionally. Existing local progression becomes pilot ID `local`; bootstrap links it to the first administrator account. New pilots receive separate progression. Markets stay game/sector scoped. Previously retained history and standings remain intact; events pruned by older builds cannot be recovered. No universe reset is needed.
- Data Protection keys live in the save directory's `keys` subdirectory. Preserve them for local sessions and protected offers across restarts. Development keys are filesystem-protected; production key protection remains pending.

The adapter uses parameterized Microsoft.Data.Sqlite commands. Multi-user tables are implemented; EF Core integration remains optional future work. PostgreSQL is a future option if multiple application instances or measured contention justify migration.

## Admin commands

Administration is a separate console application:

```powershell
dotnet run --project src/StarTours.Admin -- --help
dotnet run --project src/StarTours.Admin -- status
dotnet run --project src/StarTours.Admin -- reset --sectors 1000
```

| Command | Effect |
|---|---|
| `status` | Read-only database path, game ID, size, seed, and start time |
| `init` | Create a universe/database; refuse existing database files |
| `reset` | Read-only preview unless the current game ID is confirmed |

Options:

- `--database`: explicit database path for any command.
- `--sectors`: 250, 1000, or 10000 for init/reset; reset defaults to the current size.
- `--seed`: optional integer for init; reset selects a fresh random seed.
- `--confirm`: current game ID, required to execute reset.

Status/preview work while the server runs. Init/confirmed reset require it to be stopped. There is no game developer panel or reset HTTP endpoint.

CLI access uses filesystem permissions on the database host. This is not remote administration or an implemented admin account/role system.

## Account administration

Stop the host before every account/invite command. Run `account bootstrap --username Scott` once to create the first administrator and retain local progression. Copy the generated initial password, restart the server, sign in, and change it. A database must already exist; bootstrap migrates it transactionally with a verified snapshot if needed.

Use `invite create --hours 72` to print a token once; it is stored as a hash and can be redeemed once. `invite list` prints metadata only; `invite revoke --id ID` revokes an unused token. `account list` prints safe account metadata. `account suspend --username NAME`, `account restore --username NAME`, and `account recover --username NAME` manage access; recovery prints a generated initial password and requires changing it at login. The bootstrap admin cannot be suspended by this command. Use `--database` consistently when overriding the web save path. See [full examples](../README.md#first-account-and-invitations).

Cookie sessions use persisted Data Protection keys. Suspension, recovery, and password changes invalidate security stamps and reject old sessions on their next request. Five failed password attempts lock login for 15 minutes. Account endpoints allow 10 requests/minute per source IP. Login/register/password-change/logout mutations require CSRF validation. If a registration response is lost after commit, try logging in with the chosen credentials before asking for another invitation.

For API integrations, get a session CSRF token, log in, then fetch `/api/session` again for the authenticated token/account. Include `X-Pilot-ID` on all game requests and `X-CSRF-TOKEN` on mutations. Stale tabs are rejected with `pilot_changed`; temporary passwords receive `password_change_required` until changed. Public hosting is still disabled; current cookie settings permit local HTTP and require Secure cookies when HTTPS is used.

## Reset procedure

1. Run status/reset preview. Review the database path, active game ID, target size, and progression reset.
2. Stop the web host with Ctrl+C.
3. Repeat the command with the exact `--confirm GAME_ID` printed by the preview.
4. The CLI acquires exclusive access, checks the game ID, generates a different universe, creates a verified snapshot, and switches the active game transactionally.
5. Restart the host and refresh the browser.

Reset starts credits, cargo, location, landed state, energy, discoveries, markets, and tutorial state fresh. It freezes final net-worth standings in the same transaction as activation; archive failure leaves the old universe active. Old game rows/history remain archived. The new game's history begins with a welcome event. Old game IDs, offers, and requests cannot act on the new game. Accounts, admin identity, invitations, suspensions, and password/session state are preserved. Other pilots receive fresh progression when they next enter the new universe.

Keep the prior game ID from status/preview to retrieve final standings after restarting: `GET /api/game/leaderboard?gameId=OLD_GAME_ID`. Snapshots use fixed cargo prices and catalog hull/hold values; see [feature status](FEATURE_STATUS.md). Snapshots begin with schema 5 resets. History reads currently require the active game ID and support cursor pagination through `/api/game/events`.

Games run indefinitely until reset. There is no automatic 30-day or 90-day schedule.

The host and admin writers share an exclusive database lease. A leftover `.instance.lock` file is normal: its open OS handle determines ownership, and crashes release the handle. Restart older host builds after deploying this change so they participate in the lease protocol. Live online reset orchestration is not implemented.

## Backups and restore

- Before migration/reset, the SQLite backup API creates snapshots under the save directory's `backups` folder and checks them with `PRAGMA integrity_check`.
- Do not copy only a live `.db` file: committed changes may still be in the WAL.
- Local snapshots are not off-host disaster recovery. Scheduled encrypted copies and retention automation remain pending.
- For manual restore, stop the host/admin writers. Preserve the existing database/WAL/SHM set, restore a verified snapshot as the selected database, and ensure no old WAL/SHM pair remains beside it. Restart and check game ID, location, credits, cargo, and discoveries.
- Full restore automation and production recovery objectives still need release-level verification.

## Trading integrity

Quoting, bargaining, buying, and selling require landing. Confirmed settlement commits credits, cargo, market, events, ledger, and retry receipt together. An ambiguous retry retains its request ID; a changed payload cannot reuse it.

Bargaining allows three counteroffers. Stable per-planet temperament and fresh per-offer mood set a hidden concession tolerance inside the existing 5% economy ceiling. Counteroffer pacing varies by planet. The encrypted offer token binds these terms, so replaying a counteroffer does not reroll them. Existing unexpired older tokens keep their prior terms until expiry; new offers use the personality rules immediately. No schema migration or universe reset is needed. Protected offers bind the game, planet, commodity, quantity, direction, market revision, prices, round, and original five-minute expiry. No money/cargo moves until explicit acceptance. Changed markets or expired offers require a new offer.

## Dependencies and verification

Return-to-Terra travel is browser-orchestrated through normal launch and validated jump endpoints. There is no background travel worker or persistent route job. Reloading stops further requests, while a command already sent may still commit. Cancellation waits for the current command; connection failures/timeouts stop without retrying uncertain mutations. New previews read authoritative location/energy. Arrival is in space and requires manual landing. No schema change is required.

SQLite references Microsoft.Data.Sqlite.Core 10.0.15 and SQLitePCLRaw.bundle_e_sqlite3 3.0.5. The vulnerable cached bundle_green 2.1.10 was removed. NuGet audits direct/transitive dependencies and treats warnings as errors. A runtime test checks the native SQLite version against the CVE-2025-6965 fix.

Angular 20.3.12 remains a cached development bootstrap; upgrading the frontend and completing dependency audits are release requirements.

Latest recorded validation:

- .NET solution: builds with zero warnings/errors.
- Angular production build: passes.
- Direct test runner: **188 .NET cases pass**, plus **54 client tests**, including the guided route, preference persistence, keyset event pagination, fixed valuation, archive/reset atomicity, generation, trading, bargaining, ship purchases/upgrades, cargo safety, hull energy rules, old-save migration, write contention, rollback, and admin safeguards.
- Actual CLI executable: exercised on an isolated temporary database.
- Compiled client: checked to exclude old reset controls and the reset endpoint.
- Browser/HTTP verification: pending; localhost access failed in the coding session.
- GitHub CI: configured, not yet verified. Public deployment: not performed.

Run `dotnet build StarTours.sln` and `dotnet test StarTours.sln` normally. If the environment blocks VSTest's localhost transport, `dotnet run --project tests/StarTours.Tests` invokes the same methods directly.

## Planet product upgrade

Schema 7 replaces planet economy labels with persisted product configurations. A verified pre-upgrade SQLite snapshot is created first. Old worlds retain their exact product directions and saved stock, prices, revisions, progression, and accounts; no reroll or universe reset occurs during migration. New universes use generation version 3 and randomized product availability/directions, with the complementary starter pair retained. Stop the old host before rebuilding and restarting. To adopt random layouts in place of an old world, use the existing explicit CLI reset preview/confirmation process only when a fresh game is intended.

## Quick local reset shortcut

`dev.ps1` now registers `reset-universe` in the current PowerShell session. To register it without starting the server, run `. .\scripts\commands.ps1` once from the repository root. Stop the host, run `reset-universe 1000`, then restart with `.\scripts\dev.ps1`. Sizes 250, 1000, and 10000 are accepted. An optional `-Database` selects an explicit database; otherwise the normal Game__SavePath/default path applies. Database paths are printed before activation.

This shortcut intentionally performs an immediate reset: it captures the active game ID, acquires the existing exclusive lease, rechecks that ID, and uses the same verified-backup/transaction/archive reset path as the confirmed CLI command. A stale game, active host, invalid size, or missing database fails rather than creating or overwriting another universe. No profile or PATH files are changed. It is a local shell command, not a browser reset endpoint.

The admin helper builds into separate `.local/admin-tools` output so it does not overwrite running web-host binaries. It reuses restored dependencies when available. Account/password/invitation preservation and fresh progression follow the existing reset semantics. The normal preview command remains available when a read-only preview is wanted.

Generation 4 gives newly created/reset worlds seeded, unique planet names from a 17,803-name catalog. Generation 1-3 worlds retain their saved names; this requires no schema migration and never renames an existing planet automatically.

## Generation-5 production economy

Schema 8 widens commodity constraints, persists planetary rates, and adds per-pilot market records. Saves from schemas 1-7 receive a verified snapshot before transactional migration. Existing universes retain their exact product configurations, stock, prices, names, receipts, accounts, and progression; they keep classic recovery. Newly created/reset worlds use ten goods and actual input-limited production/consumption. Food/Machinery retain their old internal save IDs, preserving old receipts and cargo.

For the full economy playtest, stop the server and use `reset-universe 1000`, then restart dev.ps1. No extra bootstrap is required after resetting an authenticated game. The usual verified backup/archive/account preservation rules apply. The market notebook records personal observations on landing/trading or explicit recording; it does not query live remote markets. Notes from an old universe cannot be read through the active-game endpoint after reset.

Production is projected from saved timestamps; repeated reads cannot replay it. Writes persist projected production and trades together. All planetary starting markets are inserted when the universe is created, including unseen planets. Both builds and 188 backend / 54 client cases pass; the new full browser checks await a normal-terminal run. See TEN_COMMODITY_ECONOMY.md.

## Dealer bargaining save upgrade

Schema 9 introduced dealer state. Its original upgrade from schemas 1-8 created a verified `schema-N-before-9` SQLite snapshot before adding per-pilot dealer bargaining state. The current schema-10 snapshot procedure is described below. No universe reset is required. Refusal counts and five-minute pauses survive server restarts and returning to a planet; ordinary quoted-price trades remain available. Offers issued before this update may need to be refreshed before bargaining. See [dealer bargaining](BARGAINING.md).

## Ship setup and pilot settings

Schema 10 adds a permanent per-game ship name and pilot navigation preferences. Existing schemas 1-9 receive a verified `schema-N-before-10` SQLite snapshot before transactional migration. No reset is required. Existing pilots can choose a ship name once; it remains locked for that universe, including hull purchases. Universe resets allow a new name while retaining navigation preferences. My Ship and Account are available from the header gear. See [ship settings](SHIP_SETTINGS.md).
