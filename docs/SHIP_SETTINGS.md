# Ship setup and pilot settings

The gear button beside the pilot name opens **My Ship** and **Account**. Account is no longer a ship-station tab. The menu supports keyboard focus, Escape to close, and outside-click dismissal. Both panels can also be opened with the `ship` and `account` commands.

## Ship identity

Initial ship setup opens when a pilot enters a universe with an unnamed ship. Choose a name of 1-32 characters and save it. Whitespace is normalized, empty names and control characters are rejected, and the saved name is shown alongside the hull in the cockpit header. Ship details show the hull, current cargo, hold limit, energy, jump cost, and recovery rate.

The name is permanent for that pilot in that universe. It becomes read-only after registration. The server rejects renames, including requests from another session or a direct API call. Hull upgrades and purchases retain the registered name and cannot be used to rename it. Saving the same name again is idempotent, so an uncertain first save can safely be retried.

A universe reset starts a new game and permits a fresh name. Existing pilots receive one naming opportunity when loading this update; existing credits, cargo, discovery, and ships are retained. Names are displayed as escaped text, not HTML.

## Navigation preferences

**Center the map on my ship after arrival** is enabled by default. Disabling it preserves the current camera position during jumps. Both behaviors retain zoom. This preference remains editable after the ship name is locked and follows the pilot across sessions and universe resets. The explicit Center and Reset map controls remain available.

Ship settings can be saved in space or while landed. Saving is disabled during automatic travel. Profile updates require the authenticated pilot, current universe ID, and antiforgery token. Other pilots' settings remain independent.

## Persistence and verification

Schema 10 adds a per-game registered ship name and separate pilot navigation preferences. Existing saves receive a verified SQLite snapshot before the transactional upgrade. Restart the server and refresh the browser; no universe reset is required.

Validation covers name locking, pilot isolation, name retention on hull purchases and restarts, fresh naming after reset, persistent navigation preferences, invalid names, stale-universe rejection, and schema-9 preservation. Client checks cover initial setup, gear navigation, menu dismissal, permanent-name saves, editable preferences, and zoom-preserving navigation. An authenticated HTTP smoke verifies rejected renames, restart persistence, reset behavior, and naming in a new game. Rendered browser assertions were added and syntax-checked; the full rendered journey has not been rerun here.

Latest checks: both builds pass, 209 backend cases pass, 62 client tests pass, and the authenticated HTTP ship/bargaining/restart/reset smoke passes.

## Hull refits and military supplies

The shipyard has eight illustrated hulls. Purchases preserve cargo, additional installed holds, military supplies, devices, damage, bank reserves, orders, and the permanent ship identity. Incompatible hulls are refused without removing supplies. See [fleet and combat](FLEET_AND_COMBAT.md).
