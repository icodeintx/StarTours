# Browser verification

From the repository root in normal Windows PowerShell:

```powershell
.\scripts\browser-tests.ps1
```

Requirements: the pinned .NET SDK, a Node version supported by the client (Node 24 LTS, 24.15.0 or newer, recommended), Microsoft Edge, and npm/NuGet access for dependencies. The script builds the Angular client and solution, installs the separate browser-test dependency, and starts a headless Edge session. Use `-SkipBuild` after a successful build when rerunning. A running development host may lock build outputs; stop it if the build reports a file-in-use error.

The tests always create their own temporary SQLite database and explicitly pass its path to every host and administrator command. They use a dynamically assigned loopback port, separate browser contexts, generated fixture credentials, and no existing browser profile. They never administer the default save or connect to an existing game server. The host restarts on the same fixture port so reconnects exercise the real SignalR behavior. Cleanup stops only owned processes and validates that the directory is within the temporary fixture root before removing it.

The journey covers:

1. Liveness/readiness and the first-administrator setup screen.
2. CLI bootstrap, initial login, mandatory password replacement, and live connection.
3. The equipment/ore round trip, guide completion, first cargo upgrade, and persistence after reload.
4. Invitation redemption, refusal to reuse it, independent progression, local presence, shared-market updates, stale-offer rejection, and cross-pilot refusal.
5. Browser disconnection, a missed market update, and authoritative recovery without changed credits/cargo for the disconnected pilot.
6. Cookie expiry returning to the rendered login form and signing back in.
7. Offline administrative reset, host restart, automatic recovery into the new universe for both browsers, keyboard command entry, and a narrow-screen overflow check.

Game changes are performed through the rendered interface except the separate CLI administrator steps. Read-only HTTP requests inspect saved results and authorization. Uncaught page errors fail the journey. Failure screenshots, when a browser was opened, are written beneath `.local/browser-results`. Request traces, passwords, invite tokens, and browser storage are not saved or uploaded.

The **Browser journeys** GitHub Actions workflow can also be run manually. It remains separate from the normal build workflow until the first successful browser run has been reviewed. Normal CI continues to run the .NET and client tests.

## Latest recorded result

The user ran the full journey in normal PowerShell and reported **1 passed, 0 failed**, with total duration **29,679.1191 ms**. Every diagnostic phase completed, including station keyboard navigation, focus, skip links, viewport map privacy and stale-universe refusal, sector-only rendering, mouse-wheel zoom, drag-to-pan, the profitable first route/upgrade, guide quantities and progress after a partial cargo sale, independent invited pilots, live presence/shared-market behavior, offline reconciliation, session expiry and login, and two-browser reset recovery. This completes ST-029 and ST-040.

The coding session separately verified the isolated fixture lifecycle and client regressions. The restricted coding session cannot launch Edge successfully; the passing browser result comes from the user's reported normal-terminal run, not a local run by the coding agent.

Remaining checks include execution on GitHub Actions, broader manual visual/accessibility review and device coverage, economy playtesting, load measurements, and production verification. A passing journey does not establish those release gates.

The recorded passing run includes the new viewport endpoint assertions for personal discovery/frontier filtering, absent planet metadata, and stale-game rejection. Incremental map delivery (ST-010) now has passing browser endpoint checks alongside its backend and client regression coverage.

The cockpit polish pass adds another diagnostic phase for station tabs: arrows skip unavailable stations, End selects Account, Right wraps to Map, Tab focuses the panel, and the station skip link transfers focus with a visible outline. It also checks map/header overflow at 320 pixels. These assertions passed in the latest normal-terminal browser run. Manual screen-reader, forced-color, touch-target, and browser-zoom review remain separate checks.

Station keyboard assertions wait for the expected `selected: true` tab before inspecting focus or pressing the next key. Angular schedules rendering after event handling, so an immediate `getAttribute` read can observe the previous frame even after the keypress is dispatched. This replaces the premature selection reads without relaxing the expected selected station. The corrected expanded journey passed in normal PowerShell (1 passed, 0 failed; 29,679.1191 ms total).

The economy/progression pass additionally splits the first 20-unit equipment sale into 5 and 15 units, checks that the guide still recommends the remaining cargo after the partial sale, then verifies sale-step completion after clearing the hold. This assertion passed in the latest normal-terminal run, alongside every other diagnostic phase.

The map-link regression adds a tiny viewport request centered on the ship and checks that every direct neighbor and its link is retained. This latest addition awaits a normal-terminal run. The recorded passing run above predates the map-link correction.

The bargaining personality pass adds an aggressive equipment bid through the UI, checks that it is countered, follows with a modest bid that is accepted, and verifies credits/cargo remain unchanged until trade confirmation. This newest browser phase awaits a normal-terminal run. Unit/integration coverage and both builds pass; the last recorded full browser success predates this bargaining change.

The ten-commodity economy expansion checks the full catalog, new Food/Machinery labels, supply-chain help, market search, personally recorded prices, notebook product selection, and separation of guest observations. Commodity selectors are now named explicitly because the market has direction/filter controls as well. These newest assertions are syntax-checked but have not been executed in this coding session; the last reported full browser pass remains the older run above. The new domain, migration, persistence, notebook, and client cases pass independently.

## Current economy verification

Both builds, 188 backend cases, and 54 client tests pass. The actual isolated web host starts and returns a ready SQLite health response. An authenticated live HTTP smoke also passed login/password replacement, the ten-commodity catalog, a new-commodity purchase and duplicate retry, private notes, restart persistence, travel observations, a 1,000-sector quick reset, and stale-note rejection. These are real HTTP checks rather than mocked component requests.

The expanded rendered browser journey was attempted, but Edge exited during launch with a named-pipe error (0x6D), before any application page or journey assertion ran. No passing result is claimed for this newest rendered journey. Run scripts/browser-tests.ps1 in normal PowerShell for that verification.

The fixture also accepts STAR_TOURS_TEST_OUTPUT as a relative project output directory, defaulting to bin. This permits testing isolated build outputs such as .local/planet-verify without replacing a running development host's binaries. Parent traversal and absolute paths are rejected. STAR_TOURS_TEST_CONFIGURATION still selects Debug/Release.

## Public alpha dependency refresh

The browser-test runner is pinned in its own lockfile and installed with `npm ci`. The Browser journeys workflow now runs on pull requests into main as well as manual dispatch, using Node 24 LTS. Build/unit CI separately audits the client and browser lockfiles, failing on high or critical advisories.

The updated runner still encounters the existing Windows named-pipe error when launched inside the restricted coding host. This fails before opening an application page and must not be reported as a passing rendered journey. The GitHub-hosted Windows job is the independent rendered verification for the cleanup PR. Existing unit and authenticated HTTP checks remain separate evidence.
