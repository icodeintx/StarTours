# Star Tours — Version 1 Backlog

Current priorities and acceptance criteria: [Progression, Casino, and Ship Artwork Implementation Plan](IMPLEMENTATION_PLAN.md). The [original version-1 plan](VERSION_1_IMPLEMENTATION_PLAN.md) is historical context.

Work in order. Split tasks further when coding reveals a useful independent deliverable. SQLite is now the version 1 database. Checked tasks are verified; unchecked tasks may have partial foundations. See README for the local-only milestone limitations.

Updated: December 6, 2026. Navigation, ten-commodity trading, multiplayer, eight hulls, Terra banking/outfitting, and fleet combat are implemented. The Fleet & Bank table/help/readability pass is merged. Next work is the progression rebalance, a Terra casino, and a realistic replacement for all eight ship illustrations. Historical test counts below are snapshots; current CI is authoritative.

## Current development cycle

- [ ] E1 Reproducible progression model with discovery, expenses, and active-time measurements.
- [ ] E2 Market scales and proportionate solo production/consumption/background replenishment.
- [ ] E3 Rebalanced hull earning power and travel energy; target first purchased hull in 30-60 active minutes.
- [ ] E4 70% hull trade-in preview/settlement with lossless supplies and working-capital visibility.
- [ ] E5 Versioned balance migration, starting funds targeted at 15,000 CR, and regression verification.
- [ ] C1-C3 Terra casino: declared odds, server randomness, atomic receipt/ledger, and clear local review/results.
- [ ] A1 Independently designed, more realistic SVG illustrations for all eight hulls, with contact-sheet comparison and cockpit integration.
- [ ] P1 Integrated playtesting against the progression targets without relying on casino wins.


## M0 — Bootstrap

- [x] ST-001 Initialize Git, ignore rules, pinned SDK, compatible Node, and solution. Public MIT repository and dependency refresh are complete.
- [x] ST-002 Create Domain, Application, Infrastructure, Web, and test projects.
- [x] ST-003 Create Angular client and serve its production build from Web. Angular production build passes; the rendered browser journey passed in the user’s PowerShell environment.
- [x] ST-004 Add SQLite persistence and migrations. Parameterized SQLite migrations and multi-user storage are implemented and tested; EF Core is optional future integration. Docker is not required.
- [x] ST-005 Verify liveness/readiness and build/test CI end to end. GitHub build, audit, backend/client tests, and rendered browser workflows have passed.

## M1 — Explore

- [x] ST-006 Define configurable sector count, game identity, and deterministic seeded graph; validate 250, 1,000, and 10,000 sectors.
- [x] ST-007 Persist sectors, connections, starting player, ship, and exploration history. Navigation/player/discoveries and hull/capacity are persisted per pilot and tested. A separate multi-ship fleet entity is deferred future work, beyond this task.
- [x] ST-008 Implement injected clock, travel-energy recovery, and adjacent-only jumps.
- [x] ST-009 Create initial cockpit, sector view, and neighboring-sector controls. The user has exercised navigation and trading; broader browser automation remains in M5.
- [x] ST-010 Implement incremental map delivery. Initial 80-node neighborhood plus authenticated viewport queries capped at 200 nodes, debounced pan/zoom refresh, stale response cancellation, personal discovery/frontier filtering, sector-only rendering, persistent camera, dense-view zoom hint, and independent map retry. Tests cover 250/1,000/10,000-sector worlds and client races. The expanded browser journey passed in normal PowerShell (1 passed, 0 failed; about 31 seconds), including viewport privacy and stale-game refusal.

## M2 — Trade

- [x] ST-011 Define ten commodities and generation-5 randomized production/input/consumption profiles, varied stock limits/rates/price anchors, and bounded prices. Schema 8 preserves old worlds and data; full production uses new/reset worlds.
- [x] ST-012 Implement elapsed-time market production/consumption and exact quantity quotes, with real input inventories, bounded batch output, offline catch-up, and classic-world recovery compatibility.
- [x] ST-013 Implement atomic trades, locks, ledger, and idempotent command receipts; require landing on the planet for quotes, negotiations, and transactions.
- [x] ST-014 Build buy/sell panel and cargo manifest with stale-quote feedback.
- [x] ST-015 Verify races, rollback, retries, insufficient funds, and full holds in SQLite.
- [x] ST-016 Demonstrate a complete profitable trade route.

## M3 — Progress

- [x] ST-017 Configure eight illustrated hulls and capped cargo upgrades at Terra's shipyard; hull-specific travel costs and energy recovery.
- [x] ST-018 Implement preview/confirmation purchases and cargo-safe ship changes; transactional, retry-safe settlement and schema-4 persistence.
- [x] ST-019 Add saved tutorial milestones/preferences, current-market offer preparation, persistent cursor-paginated event history, and consistent net-worth standings for the local pilot. Reset archives final standings; shared-player ranking is now implemented.

## M4 — Friends

- [x] ST-020 Add ASP.NET Core cookie authentication/Identity password hashing, hashed expiring single-use invitations, account sessions, lockout/rate limits, and login/register/password-change UI.
- [x] ST-021 Scope progression/receipts/offers to the signed-in pilot; add bootstrap admin identity, offline invitation/account administration, suspension/restoration, stamp-based session revocation, and recovery. No web admin mutations are exposed.
- [x] ST-022 Authenticated SignalR groups, transient presence expiry, account-stamp checks, post-commit hints, official browser client, and local presence display are implemented. Server behavior and client lifecycle are tested; the full browser journey passed under ST-029.
- [x] ST-023 SignalR reconnect resubscription and authoritative reconciliation, session expiry/account-switch handling, reset cache invalidation, bounded request timeouts, offline travel cancellation, fallback reads, and retained same-request purchase retries are implemented and unit tested. The full browser journey passed under ST-029.
- [x] ST-024 Verify independent pilots sharing market stock, cross-pilot offer refusal, same-ID receipt isolation, filtered discoveries/private history, and concurrent stale-quote rejection in SQLite. The full HTTP/browser journey passed under ST-029.

## M5 — Polish

- [ ] ST-025 Refine cockpit styling, empty/loading/error states, and narrow-screen layout. Compact flight panel, station navigation, automatic Trade/Map transitions, desktop viewport layout, and responsive controls are implemented. Added reserved map loading/error/empty feedback, stronger input/connection contrast, focus indicators, larger touch targets, narrow header wrapping, and map height for wrapped controls. The expanded browser journey passes, including keyboard focus and 320-pixel layout checks; broader manual visual/device review remains pending.
- [ ] ST-026 Complete keyboard shortcuts and accessibility verification. Command entry, Enter submission, player commands, focus styling, skip links, named scroll regions/table captions, selected commodity state, and semantic station tabs with arrow/Home/End navigation are implemented. A client regression covers disabled-station skipping, wrapping, and modifier keys. Browser checks for tab/panel focus, skip links, and 320-pixel layout passed in normal PowerShell (1 passed, 0 failed; about 30 seconds). Broader screen-reader/high-contrast/device review remains pending.
- [x] ST-027 Add shortest-known-route preview and interruptible step-by-step return to Terra, moved ahead of M4 at the user's request. Includes launch confirmation, hull-specific energy, origin/hull/discovery validation, progress/highlighting, safe retries, cancellation, and failure stops. Generic destination controls remain a later extension; browser visual verification remains pending.
- [ ] ST-028 Tune starter routes, market recovery, and upgrade progression with playtesting. Added a reproducible domain-rule economy simulator and baseline across nine seeds at each supported universe size, multiple hull/load sizes, repeated trading, shared-market queue pressure, and recovery. Corrected guide sales to clear actual cargo and retain incomplete sale steps after partial trades; regression coverage includes reload and shared demand. Prices remain at the measured baseline. Timed human progression and multiplayer playtesting remain pending. See ECONOMY_TUNING.md and ECONOMY_BASELINE.md.
- [x] ST-029 Browser journey suite passed in the user’s normal PowerShell environment: 1 passed, 0 failed, approximately 28 seconds. Verified health/bootstrap/login/password change, map wheel/drag, first profitable route and upgrade/reload, invitations/independent pilots/presence/shared markets/stale offers, offline recovery, session expiry/login, and reset recovery for both browsers. See BROWSER_TESTING.md. GitHub CI execution and broader manual visual/accessibility checks remain separate.

## M6 — Release

- [ ] ST-030 Package production containers, Caddy, persistent SQLite data/key volumes, and secrets.
- [ ] ST-031 Write operations runbook, migration/update procedure, and maintenance mode.
- [ ] ST-032 Implement encrypted off-host backups and verify a clean restore.
- [ ] ST-033 Exercise 20 active users and record latency/resource measurements.
- [ ] ST-034 Choose public name, complete release checklist, and prepare release notes.
- [ ] ST-035 Select and provision hosting within the agreed budget; deploy and verify HTTPS.

## Reset requirements — included in version 1

Games run indefinitely until an administrator resets them through the CLI. Reset archives all participating pilots, preserves account identities/invitations/suspensions, and starts per-game progression fresh.

- [x] ST-036 Scope current game data/mutations to game IDs; persist the active pointer, seed, and generation metadata. Per-pilot identity separation is implemented in M4.
- [x] ST-037 Add reset preview, game-ID confirmation, selected sector count, fresh seed, and status through a separate admin CLI. Offline reset and account/invitation controls are implemented.
- [ ] ST-038 Complete reset release requirements. Offline exclusive access, fresh generation, verified backup, final-standings archive, and atomic activation exist; broader failure injection awaits M6.
- [x] ST-039 Preserve accounts/admin identity/invites/suspensions while starting fresh per-game pilots on entry; archive final standings for all participating pilots.
- [x] ST-040 Live reset reconciliation verified in the passing two-browser journey: offline CLI reset and host restart preserve accounts, both clients enter the new universe, and old location/cargo/discoveries are replaced with fresh progression.
- [ ] ST-041 In M6, test trade/reset races, duplicate resets, authorization, failed generation/backup, and restart recovery; document retention and restore procedures.

## Growth checkpoints — after version 1

- [ ] ST-042 Benchmark/tune 1,000-sector games before friends/public rollout. CLI generation/reset already supports this size in development.
- [ ] ST-043 Benchmark 10,000-sector games before rollout. Generation, CLI selection, and bounded map projection exist; interaction/latency/memory measurements and aggregation remain pending.

## Later candidates

Contracts, corporations, colonies, territorial control, ground combat, shared chat, and seasonal universes. Ship combat and NPC encounters are already implemented; the current cycle prioritizes progression, the casino, and artwork.

## Planet landing change

- [x] ST-044 Replace sector planets formerly described as ports with named planets; economy types have since been replaced by explicit product configurations; add persisted landing/launch commands, jump/trade access rules, retry-safe flight commands, and an upgrade for existing SQLite saves. Basic quote-and-accept negotiations and transactions are now implemented in M2.

Trading milestone note: cargo manifest and market/offer UI compile successfully; all trade changes share a SQLite transaction and game-scoped retry receipt. Interactive browser verification remains pending because this session cannot access localhost. Ship purchases and upgrades are now implemented.

## Bargaining update

- [x] ST-045 Add buying/selling counteroffers, three-round planet responses, authenticated expiring offers, explicit settlement confirmation, and agreed-price ledger entries. Add counteroffer UI and offer/accept/cancel commands.
- [x] ST-046 Bind protected offers to the authenticated pilot as well as game/sector; refuse transferring quotes or counteroffers between pilots.

## Separate administration

- [x] ST-047 Remove the game developer panel and reset API; add StarTours.Admin status/init/reset commands, read-only previews, game-ID confirmation, a shared database path, and an exclusive server/admin lease. Test creation, previews, existing-data protection, stale confirmation, running-server refusal, reset backups, cancellation, and selected-database overrides.

Current priority: user playtesting for a few days, with bug fixes, balance adjustments, and UI enhancements driven by feedback. The latest browser journey passed including partial-sale guide progress (1 passed, 0 failed; about 30 seconds). Broader accessibility/device review, production packaging, backup/restore automation, load tests, GitHub CI execution, and hosting/deployment are paused until the user resumes release preparation.

Playtest correction: ST-010 viewport loading pins the ship and its complete immediate jump network within the 200-node budget; client rendering keeps those links during refresh/travel and adds numbered offscreen-neighbor indicators. Camera/zoom are preserved. Backend/client regression checks added; the newest browser assertion awaits a normal-terminal run.

Playtest naming/reset requests: implemented generation-4 planet names from a 17,803-name catalog, including 400 distinct hand-authored entries before compound names for large worlds. Planet names are seeded and unique, independent of sector labels; old saves are unchanged. Added a one-command `reset-universe 250|1000|10000` shell/admin shortcut with existing backup/archive/account and exclusive-access guarantees. The legacy reset preview/confirmation flow remains available.

Playtest bargaining improvement: planets now have stable temperaments and concession speeds, with fresh hidden tolerance per offer. Reasonable offers are accepted and aggressive bids are countered within bounded terms; identical counteroffer retries remain deterministic. Terms are carried inside protected tokens and validated at settlement. Existing worlds work without reset. Both builds and 164 .NET / 48 client tests pass; the new bargaining browser phase awaits a normal-terminal run.

- [x] ST-048 Implement the approved ten-commodity economy, production chains and shortages, consumer demand, local market bulletins, private dated price notebook, market filtering/catalog UI, aliases, save migration, and expanded regression/browser coverage. Human balance/UI feedback continues under ST-028.

## Fleet and combat playtesting

- [x] Terra bank, military outfitting, repairs, safe docking, eight hulls, and lossless supply transfer with fit checks.
- [x] Cloak power, local detection, sensors, standing orders, atomic PvP/NPC combat, offline raids, losses, and replacement ships.
- [ ] Tune prices, encounter strength, detection, and recovery through sustained playtesting.

See [fleet rules](FLEET_AND_COMBAT.md).
