# Star Tours - Progression, Casino, and Ship Artwork Implementation Plan

Date: December 6, 2026  
Status: planned; this document does not apply gameplay balance changes or implement the casino/artwork.

This is the current implementation plan for the next development cycle. It consolidates the economy analysis, the revised progression goals, a casino at Terra, and a replacement for the current ship illustrations. The original version-1 plan is retained as historical context. Feature status and passing CI describe the current implementation.

## 1. Experience to preserve

Players should earn progress through memory, exploration, route selection, negotiation, and risk management. Successful trading should produce visible progress during the first session and fund increasingly capable ships.

- Keep sector connections, personal discovery, map privacy, and the existing zoom/pan/arrival behavior. Do not add a global route directory, automatic profit finder, or tools that reveal unexplored markets.
- Markets must evolve through elapsed time, production, consumption, and background supply with one player or a few players. Other human traders must not be required for recovery or profitability.
- Repeating an exhausted route should reduce its profitability. Finding and remembering other opportunities should be rewarding.
- Retain regenerating energy. Daily move allowances remain a separate design discussion.
- Terra remains the location for banking, ship purchases, military supplies, repairs, safe docking, and the new casino.
- Preserve cargo, purchased additional holds, fighters, marines, devices, remaining cloak power, bank deposits, orders, damage, and permanent vessel identity during compatible hull refits. Refuse a refit that cannot fit everything.
- Ship naming remains permanent for the vessel, including hull refits. Destruction/replacement creates a new vessel and a new naming opportunity.
- Preserve the Fleet & Bank tables, local confirmations/results, onboard-credit terminology, explanatory help, and readable typography (14px body/help text and 16px quantity inputs).

## 2. Current implementation versus planned work

| Area | Current state | Next work |
| --- | --- | --- |
| Trading | Ten commodities, randomized planet product mixes, quantity pricing, bargaining, elapsed-time markets | Rebalance earning growth, market scale, production, and sustainable opportunities |
| Ships | Eight hulls with different cargo, energy, and military capacities | Verify their economic roles, introduce trade-in value, replace all eight illustrations |
| Terra services | Bank, shipyard, outfitter, repairs, safe docking | Add a separate casino and clarify purchase affordability after a refit |
| Fleet/combat | Standing orders, cloak/sensors, NPC/PvP encounters, losses, replacement ships | Include operating losses in progression testing; retain current mechanics during the economy pass |
| Fleet UI | Tables, local reviews, help tooltips, clearer orders, onboard credits | Reuse these interaction standards for casino and shipyard changes |
| Casino | Not implemented | Build random, retry-safe credit wagering with explicit payout/chance choices |
| Release | Public MIT source repository, feature PRs and CI; application remains local-development hosting only | Keep the existing review/check workflow; public hosting is outside this plan |

## 3. Progression goals and starting funds

Use active playing time, excluding time logged out or waiting away from the game. These are playtesting targets for reasonably good decisions, not rewards unlocked by a timer or guaranteed results for every strategy.

| Milestone | Target total active playing time |
| --- | --- |
| First cargo expansion | 10-20 minutes |
| First purchased replacement hull | 30-60 minutes |
| Capable medium ship | 2-4 hours |
| Large, well-equipped ship | 6-10 hours |
| Top-tier flagship | 10-15 hours |

The first replacement-hull target means a purchased upgrade with enough money left to trade. It does not mean the emergency Courier provided after destruction. Strong route knowledge should accelerate progress; poor trades and combat losses can delay it.

### Starting balance: 15,000 CR

Initial tuning target: 15,000 onboard credits, the existing Courier, and 20 starting holds. Advanced sensors, cloaking, and complete military outfitting remain purchases to work toward.

Illustrative fresh-market allocation, not an automatic purchase package:

| Use | Credits |
| --- | ---: |
| 10 fighters, 5 marines, one shield level | 6,000 |
| Five additional cargo holds | 1,250 |
| Initial 25-unit machinery load at fresh prices | 1,542 |
| Protected bank reserve | 3,000 |
| Remaining onboard buffer | 3,208 |
| Total | 15,000 |

Cargo prices vary with market conditions. Docking and repairs come from the buffer when needed. Players choose their own purchases. Existing captains retain their balances; the new starting value applies to newly created per-universe pilots. Do not silently overwrite existing wallets or bank balances.

### What the current analysis established

Simulations used current domain rules, starter-route sessions, and ordinary routes across three 10,000-sector universes. They excluded bargaining, combat losses, repairs, and docking, and did not reproduce human discovery or every possible multi-port strategy.

- A fresh 20-unit starter round produced 849 CR.
- One continuous hour repeating the starter route produced about 2,662 CR; its market was the bottleneck.
- Two half-hour sessions twelve hours apart produced about 5,365 CR on day one in a Courier and 4,875 CR in an Atlas on that same reference route.
- Mixed-cargo two-port benchmarks also showed weak large-freighter scaling. The median profitable Atlas load was about 116 units against 400 starting holds, even with ample working capital. The Voyager had much better profit per travel energy in those scenarios.
- Raising starting credits from 10,000 to 15,000 did not increase trading income in the controlled sessions.

Starting cash, ongoing income, travel costs, and upgrade value therefore need to be tuned together.

## 4. Phase 1 - Economy and ship progression

### E1. Reproducible balance harness

Promote the useful analysis into a repeatable balance report using the real pricing, production, travel, purchase, and military rules. Correct stale descriptions in the existing economy harness, including the old statement that additional holds do not transfer.

Test a guided beginner, a cautious solo trader, and an experienced trader using discovered routes. Compare fixed-route repetition with diversified single- and mixed-commodity loads. Include military purchases, repairs, reserves, and working capital. Exclude casino winnings from progression targets.

Separate perfect-information upper bounds from discovery-limited strategies. Sample multiple seeds at 250, 1,000, and 10,000 sectors and both one-player and shared-market scenarios. State action-time assumptions and report profit per active hour, profit per energy, reserve money, and upgrade milestones.

### E2. Markets that support larger ships

Introduce persisted market scales such as small exchanges, regular exchanges, and major industrial exchanges. Scale is independent of randomized products and trade direction; do not reintroduce fixed mining/farming planet types.

- Retain small local opportunities while distributing larger opportunities throughout the universe.
- Major exchanges should support economically useful loads in the hundreds of units. Use roughly 500-2,000 units as a starting range for testing, with commodity-specific variation rather than one universal warehouse size.
- Scale manufacturing inputs, storage, production, local consumption, and background deliveries together. Enlarging warehouses while retaining a fixed two-batch input reserve is insufficient.
- Preserve exact quantity quotes and meaningful scarcity/saturation. Repeated runs should lose margin, while elapsed time and alternate markets create fresh opportunities.
- Make knowledge of useful industrial markets valuable without exposing their locations or economics globally.

Choose final scales, spreads, and throughput from the balance harness and playtesting, not the illustrative ranges alone.

### E3. Hull economics and travel

Evaluate every hull's earning potential, energy usage, recovery time, military capacity, and working-capital needs. Heavy freighters may be slower, but a substantially more expensive trading hull must offer a worthwhile economic advantage on appropriate routes.

Tune travel costs/recovery and market opportunities together. Preserve meaningful roles for scouts and fast expedition ships. Do not assume increasing cargo capacity alone improves earnings. Revisit purchase prices after measuring the revised income curve.

### E4. Hull trade-in value

Initial proposed trade-in rate: 70% of the old hull's catalog value.

Show the new hull price, old hull allowance, net amount paid or refunded, resulting capacity, and onboard credits remaining before confirmation. Equipment and transferred additional holds must not also receive a cash trade-in allowance. Validate fit before settling any funds.

Handle affordable upgrades, legitimate downgrades/refunds, integer rounding, credit limits, stale ship previews, and concurrent/retried purchases. Circular refits must never create a profit. All balances, transferred supplies, event records, and receipts commit atomically.

Make low remaining working capital clear in the review so a captain can see when a hull purchase would leave too little to buy cargo. Preserve the player's ability to make strategic spending choices.

### E5. Save compatibility and quote integrity

Version balance settings and market scales deliberately. Back up existing saves before migration. Preserve accounts, discoveries, product configurations, cargo, ships, troops/devices, bank deposits, and pilot settings.

For existing markets, define and test how inventory proportions, capacities, production clocks, and prices migrate. Invalidate affected outstanding quotes through revisions/version checks rather than silently settling an old price against new rules. Do not require a universe reset as the default upgrade procedure.

### Phase-1 completion criteria

- The first expansion and first purchased hull are attainable near their targets while retaining usable trading capital.
- Larger trading hulls show a measured earning advantage on suitable discovered routes.
- Solo market recovery works without human deliveries or trades.
- Repeated-route profitability still declines; the tuning does not restore unlimited profitable shuttling.
- Trading can fund the progression without casino wins or attacks on other players.
- Existing transaction, migration, isolation, and browser journeys pass; timing claims remain provisional until human playtesting.

## 5. Phase 2 - Terra casino

### C1. Betting model

Add a separate Casino station available after landing on Terra. Use in-game onboard credits only. Bank deposits are protected and are never automatically withdrawn to fund a bet.

The captain chooses a whole-credit wager and a payout option. There is no arbitrary small maximum: permit any positive amount covered by onboard funds and safe payout arithmetic. Show an explicit all-in warning when a loss would leave no onboard credits.

Initial proposed house edge: 5%, identical across the three options. Choosing a larger payout changes risk, not expected profitability. Display the actual win chance and explain that each independent bet can win or lose.

| Profit odds | Win chance | Profit on a winning 100-CR bet | Total returned on that win | Loss on an unsuccessful bet |
| --- | ---: | ---: | ---: | ---: |
| 2:1 | 31.67% | 200 CR | 300 CR | 100 CR |
| 5:1 | 15.83% | 500 CR | 600 CR | 100 CR |
| 10:1 | 8.64% | 1,000 CR | 1,100 CR | 100 CR |

A winning bet returns the stake plus the listed profit. Losing forfeits the stake. These odds imply an expected return of 95 CR per 100 wagered over many bets, with highly variable individual sessions. The edge is a proposed initial tuning value, not an existing implementation or a requirement supplied by the user.

### C2. Randomness, money, and receipts

- Use a cryptographically secure server-side random draw. The browser cannot pick or predict the result.
- Keep the declared odds fixed for the selected option. Do not alter chances based on a pilot's wealth, previous results, streaks, or wager size.
- Validate authenticated pilot, active universe, current vessel, Terra landing, whole positive stake, available onboard credits, and maximum possible payout before drawing.
- Settle debit, payout, balance, immutable bet record, and command receipt in one database transaction.
- Retrying the same request returns the same recorded outcome without charging or rolling again. Reject changed payloads that reuse a request ID.
- Concurrent bets cannot overspend. Handle credit overflow safely. Reconnects and restarts must preserve results.
- Maintain a private, bounded/paginated per-pilot bet history with stake, option, outcome, payout, net change, resulting balance, and time.
- Keep bank balances and other pilots' funds isolated. Update the cockpit, private log, and standings after settlement.

### C3. Casino interface

Use selectable payout cards or a table, not a dropdown hiding the choices. Show win chance, stake, possible profit, total return, and possible loss together. Use onboard credits consistently.

Place a review next to the wager controls and require explicit confirmation. Show a clear win/loss result and net balance change in the same place. Preserve the same request for uncertain-result retries. Provide helpful explanations for payout odds and house edge, readable type, keyboard/touch controls, and no automatic repeat betting.

The casino is an optional chance-based diversion and credit sink. It must not be necessary to afford ships or substitute for fixing trading progression.

### Casino completion criteria

Test exact payout arithmetic, every option, RNG boundaries, invalid wagers, insufficient funds, all-in results, extreme numeric limits, concurrent bets, replay after reconnect/restart, changed-payload refusal, bank/pilot isolation, wrong location, stale universe/vessel, and migration/reset behavior. Inject deterministic draws in tests; prove the payout probabilities/expected return without flaky win-frequency assertions.

A rendered journey must exercise option selection, amount entry, review/cancel, settlement display, balance updates, and repeat-request reconciliation. Existing casino-free trading journeys must continue to pass.

## 6. Phase 3 - Replace all eight ship illustrations

The current illustrations share too much visual structure and look too simple. Replace them with independently designed spacecraft rather than palette changes or variations on one polygon template.

### Art direction

Preserve SVG ship graphics as previously requested. Aim for a realistic hard-surface science-fiction illustration style: coherent three-quarter views, substantial hull volume, believable metal shading, functional propulsion, panel depth, cargo access, radiators, docking equipment, and consistent lighting. Do not claim photographic realism from a minimal icon treatment.

Use original designs. Each ship must have a distinct silhouette, proportions, and visible purpose, even at small card size or with color removed. Avoid copying recognizable ships from existing franchises. Keep backgrounds restrained so the vessels remain legible in the cockpit.

| Hull | Distinct visual brief |
| --- | --- |
| Courier | Compact working ship with one small cargo section, a clear cockpit, and simple compact engines |
| Pathfinder | Slender exploration hull with prominent sensor structures, antennae, and lightweight outriggers |
| Hauler | Industrial transport with clearly separated external freight pods and a utilitarian towing/drive frame |
| Voyager | Streamlined expedition ship dominated by efficient drive assemblies and long radiators |
| Merchant | Broad commercial vessel with an integrated cargo deck, visible loading bays, and a separate bridge |
| Argosy | Long modular carrier built around a structural spine with multiple substantial cargo sections |
| Leviathan | Deep, heavy bulk carrier with large enclosed holds, powerful engines, and a visibly reinforced industrial hull |
| Atlas | Capital-scale superfreighter with a massive multi-deck cargo structure, distinct command section, and multiple propulsion clusters |

Present a labeled contact sheet and silhouette comparison covering all eight. Show relative size cues and representative shipyard-card crops. Review the artwork as a set for realism, distinctness, and consistency before treating it as complete.

### Integration and completion criteria

Replace the shipyard and My Ship assets without changing hull IDs or ownership. Preserve meaningful alternative text and accessible labels. Ship names/specifications stay in HTML rather than being tiny text embedded in the artwork.

Optimize SVG size and rendering complexity; lazy-load catalog images and keep the Angular bundle separate from artwork. Check large/high-DPI display, normal card size, narrow screens, contrast, missing-image behavior, and browser performance. No scripts or external asset dependencies inside ship SVGs.

The artwork pass is complete only when all eight are visually distinct and materially more convincing than the current designs; passing an image-file existence test is insufficient.

## 7. Delivery order and review

1. Establish the repeatable balance report and implement economy/ship-progression tuning, including starting funds and trade-in previews.
2. Validate the revised progression with solo and shared-market scenarios, then open its focused feature PR.
3. Implement the Terra casino and its independent transactional/randomness tests in a separate feature PR.
4. Complete and integrate the eight-ship artwork replacement in a separate feature PR with a visual comparison.
5. Perform an integrated playtest covering trading income, military expenses/losses, banking, hull purchases/transfers, casino settlement, reconnect/restart, and universe reset.

Every PR must build the application, pass applicable backend/client checks and the rendered browser journey, and follow the feature-branch/owner-review rules. Do not merge or reset the live universe automatically. Use disposable test saves and retain verified migration backups.

## 8. Playtest acceptance and exclusions

Record active time, idle/recovery time, trading profit, losses, reserves, hull purchases, and what information the player had discovered. Test with casino use disabled when assessing progression. Compare an ordinary cautious player with a skilled trader rather than tuning only against the best possible route.

Use a few days of real play to adjust the provisional numbers. Preserve challenge through finding markets, remembering routes, choosing cargo, managing energy, and protecting earnings. Avoid substituting repeated clicks or waiting for a viable route to recover for meaningful progression.

This cycle does not add daily move limits, automatic navigation assistance, open registration/public hosting, real-money betting/cash-out, player-owned planets, ground tanks/combat, corporations, or new commodity types. Those remain separate future decisions.
