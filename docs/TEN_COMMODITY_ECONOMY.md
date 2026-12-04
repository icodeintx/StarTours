# Ten-commodity production economy

Generation 5 introduces ten goods, randomized planetary industries and consumption, input-limited production, varied storage and local price anchors, market bulletins, and a private price notebook. There are no fixed planet types. Every commodity has a producer and an importer somewhere in the generated universe, including the protected machinery/ore starter route.

## Solo-market tuning update

Existing generation-5 saves receive the stronger price curve, scarcity-aware bargaining, background input deliveries, and local industrial consumption after restarting the server. No reset is required. Older classic worlds keep their original price and recovery rules. No trade quotas, route bans, or energy-based market resets are added. Previously issued offers may need to be refreshed when prices change.

## Start the playtest

From the project root, stop the running server with Ctrl+C, then:

```powershell
. .\scripts\commands.ps1
reset-universe 1000
.\scripts\dev.ps1
```

Resetting starts a fresh universe and player progression, preserves accounts/passwords/invitations, archives standings, and makes a verified backup. This update never resets your existing universe automatically. If you use a custom database, pass the same `-Database` to the shortcut and `-SavePath` to dev.ps1.

Existing worlds remain playable with their saved product availability, inventories, prices, names, and classic replenishment behavior. Their schema is upgraded transactionally to version 10 after a verified snapshot. Start a new/reset universe to get all ten goods and the new production model. No new account bootstrap is needed after a reset of an existing authenticated game.

## Products and recipes

| Product | Production recipe | Base export / import anchor, CR | Default storage before local variation |
| --- | --- | --- | --- |
| Ore | Extracted locally | 20 / 35 | 320 |
| Water | Extracted locally | 12 / 22 | 400 |
| Food | 1 water makes 2 food | 25 / 40 | 260 |
| Chemicals | 1 ore + 1 water makes 2 chemicals | 40 / 65 | 220 |
| Fuel | 1 chemicals makes 3 fuel | 35 / 55 | 240 |
| Metals | 1 ore + 1 fuel makes 3 metals | 45 / 72 | 240 |
| Electronics | 1 metals + 1 chemicals makes 2 electronics | 80 / 120 | 160 |
| Machinery | 1 metals + 1 electronics makes 4 machinery | 60 / 90 | 180 |
| Medicine | 1 chemicals + 1 food makes 2 medicine | 100 / 150 | 140 |
| Luxury goods | 1 electronics + 1 food makes 2 luxury goods | 150 / 220 | 100 |

Each whole unit uses one hold. A planet's random production activities bring their required input products into its exchange. Local consumer demand is also generated. A commodity has one trading direction per planet; a factory may consume another locally produced export as its input. Food, water, fuel, medicine, luxury goods, and machinery imported for industrial upkeep are consumed locally.

Production runs at one to three batches per minute depending on the planet. Consumption also varies by planet. Factories need actual inventories of every input and enough room for a whole batch. They stop on shortages or full stores. Raw extraction does not require manufactured inputs. Initial inventories represent supplies already present when the universe is created; later manufactured output is not created from nothing.

Fuel is a traded planetary transport/industry resource. Ship movement continues to use the existing energy system.

## Prices and player effects

Planets have seeded price anchors and storage limits with local variation. Exports get more expensive as available stock falls; import offers decline as remaining demand is filled. A bulk quote prices each unit against the changing stock, rather than multiplying the first unit price by the load size. For production worlds, export prices rise from the local anchor toward 160% of that anchor as stock runs out, and import offers fall toward 65% of the anchor as demand fills. Trader personalities negotiate bounded discounts/premiums on that market total; concessions shrink as supply or demand dries up.

Selling a factory its missing input increases physical inventory. Subsequent production consumes that input, creates output, and opens new import demand. Buying output frees warehouse room for more production. Slow background freighters bring a two-batch reserve of imported factory inputs every ten UTC minutes. Local residents and industry consume all imported goods at their configured rate each minute, restoring demand. Factories still consume actual inputs. These processes run with no player activity, including while the server is offline; player deliveries support faster production than background freight.

The starter pair keeps its initial 200-unit storage and existing price anchors so the familiar first route remains viable. After early trading, its factories need the same real inputs as other industries. The guide still suggests small first purchases, sells the actual carried load, and retains a sale step after partial sales.

## Finding opportunities

- The Trade station shows local stock/demand, capacity, nominal production rate, and activity such as Producing, Storage full, or Waiting for inputs.
- Search products or activity, filter buying versus selling, and open Commodities and supply chains to inspect recipes.
- Local market bulletins call out shortages, high demand, and factories needing inputs. They use only the current exchange's visible information.
- The Markets station is your private notebook. Landing and trading record local prices automatically; Record prices updates them manually. Each entry shows when it was recorded. The notebook is paginated and does not fetch live prices from other planets or reveal another pilot's observations.
- `markets` or `notebook` opens recorded prices. Commodity commands accept the ten product IDs and the player-facing aliases `food`, `machinery`, and `luxury goods`. Older `provisions` and `equipment` commands remain supported.

The internal saved IDs for Food and Machinery remain `provisions` and `equipment`, preserving existing cargo, receipts, ledgers, and archives. This is an API/save compatibility detail; the game displays the new names.

## Persistence and time

All new-world planetary markets are initialized and saved at universe creation, including unvisited planets. Production catches up from saved timestamps in whole-minute steps. Fractional minutes carry forward. A repeated-stock-cycle optimization skips long inactive periods without changing the result or revisions. Reopening, polling, or retrying a request cannot replay production.

The current planet's computed production and accepted trades are saved under the same SQLite transaction and shared across pilots. Quotes are invalidated when the relevant market changes. An explicit rejected trade releases the stale offer so a fresh quote can be requested; an uncertain network/server outcome retains the exact original request ID for a safe retry. No financial command is replayed automatically.

## Verification and limits

Coverage includes catalog/recipe validity, commodity availability across seeds and supported sizes, manufacturing inputs, batch capacity, consumer demand, fractional time, long offline catch-up, first visits, revisions, stale quotes, all new commodities, valuation, private notebook snapshots/pagination, reset isolation, and migrations from schema 1-7. Client coverage includes filtering, labels, command aliases, bulletins, notebook response races, and rejected versus uncertain trades.

The browser journey has been extended for the ten-product catalog, search, production information, and notebook privacy. Its newest expansion has not been executed in this coding session. The last user-reported browser pass predates this economy update.

The generated [economy baseline](ECONOMY_BASELINE.md) now uses the production engine for repeated routes. Timed human playtesting, broader visual/device checks, and release work remain separate. Production events are minute-based, not continuous. Random economic shocks, player-owned factories, and public hosting are outside this playtest update.

Final verification: 188 backend cases and 54 client tests pass, as do both builds. A real authenticated HTTP smoke covered login, the ten-product catalog, new-commodity settlement/idempotency, notebook persistence, restart, travel records, reset, and stale context. Edge could not launch the rendered journey in this session; its application assertions remain pending a normal-terminal run.

Dealer refusals and persistent five-minute bargaining pauses are described in [dealer bargaining](BARGAINING.md). Ordinary quoted-price trades remain available during a bargaining pause.
