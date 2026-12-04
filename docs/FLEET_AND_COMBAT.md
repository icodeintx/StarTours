# Ships, Terra services, and combat

This update adds the fleet and combat path discussed during playtesting. It keeps regenerating travel energy rather than introducing a daily move allowance. It does not add route finders, automatic market comparisons, or a galaxy-wide target directory.

## Terra services

Land on Terra in sector 1, then open **Fleet & Bank** (or enter `fleet`, `bank`, or `outfitter`). Only Terra sells military supplies, cloak power, and repairs. Banking and safe-docking reservations also require landing there. All orders have a confirmation and a persistent request ID, including retries after an uncertain response.

Deposits are separate from onboard credits, survive destruction, and count toward net worth. Withdraw money at Terra to spend it. No interest, remote transfers, or credit creation is offered. Accounts and invitations survive universe resets; bank balances and military progression belong to the universe and reset with it.

Fighters cost 150 CR each; marines 100 CR. Shield, armor, sensor, and cloak levels cost 4,000 / 3,000 / 5,000 / 8,000 CR respectively. Each level consumes one equipment slot, up to three levels per device. Fighters and marines use separate hull capacities. Hull repairs cost 40 CR per integrity point. These are initial playtesting prices.

## Fleet controls

Defensive orders use a table with radio selections, descriptions, and a separate Active indicator for the saved setting. Choose an order, set the retreat threshold when applicable, and select **Review orders**.

The retreat percentage is shown only for Attempt retreat and measures the hull condition remaining after an attack. For example, 30% attempts an escape at 30% or less remaining hull, provided enough jump energy is available. Surrender and Hold position confirmations explain their own consequences without a retreat threshold. Question-mark help buttons explain fleet stats, defensive orders, supplies, and docking on hover, keyboard focus, or tap; Escape dismisses the tooltip.

The military outfitter lists every item in a table with owned/limit, unit price, per-item quantity, total cost, and **Review purchase**. Quantities are bounded by the ship's remaining capacity and available credits. Unavailable items explain their limiting condition.

Banking, outfitting, standing orders, docking, cloak/scanning, replacement, and attacks each display their review beside the originating controls. Focus moves to that review and scrolls it into view. Confirmation is explicit; Cancel returns focus to the originating button. Completion and validation errors stay beside the same action. An uncertain network result retains the original order and exposes **Retry same fleet order**, without permitting a duplicate charge.

## Eight hulls

| Hull | Price CR | Starting / max holds | Extra hold CR | Energy / jump | Minutes / energy | Fighters / marines | Slots | Signature |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Courier | 2,500 | 20 / 40 | 250 | 1 | 5 | 20 / 10 | 4 | 1 |
| Pathfinder | 15,000 | 30 / 60 | 400 | 1 | 3 | 35 / 17 | 6 | 1 |
| Hauler | 20,000 | 60 / 120 | 300 | 2 | 5 | 60 / 30 | 5 | 3 |
| Voyager | 35,000 | 45 / 90 | 500 | 1 | 2 | 50 / 25 | 8 | 2 |
| Merchant | 55,000 | 90 / 180 | 350 | 2 | 4 | 120 / 60 | 8 | 4 |
| Argosy | 110,000 | 140 / 280 | 400 | 3 | 4 | 240 / 120 | 10 | 5 |
| Leviathan | 250,000 | 240 / 480 | 450 | 4 | 5 | 450 / 225 | 12 | 7 |
| Atlas | 600,000 | 400 / 800 | 550 | 5 | 6 | 800 / 400 | 14 | 9 |

Every hull has an original SVG illustration in the shipyard and My Ship. Existing hull identifiers, prices, and travel characteristics remain valid for current saves.

Buying a hull transfers every commodity, fighter, marine, device, remaining cloak power, bank deposit, standing order, hull damage, and registered ship name. Additional purchased holds transfer on top of the new hull's starting holds. A ship unable to accommodate all cargo, additional holds, troops, or equipment cannot be purchased. Nothing is silently discarded. Replacement purchases after destruction create a new ship identity; ordinary hull refits do not.

## Concealment and scans

Cloaks require launch and power cells. A cell costs 50 CR and powers 15 minutes of concealment, up to 96 cells (24 hours). Elapsed offline time consumes power. Partial consumption survives toggling the cloak; toggling cannot replenish power. Jumping, landing, or attacking breaks concealment. A hull refit does not repair damage or replenish supplies.

Larger hull signatures make concealment less reliable; stronger cloaks improve it and stronger sensors defeat it. Passive contact assessment is stable within five-minute windows. Active scans cost two energy and retain their detection result for five minutes for that target vessel and sector. Scan notifications appear in the target's private log. Hidden captains are filtered out of live presence for observers who cannot detect them. Refreshing the page is not a fresh active detection roll.

Contacts are limited to the current sector. Threat assessments are approximate and never expose exact enemy inventories. Detection is probabilistic, not immunity.

## Combat and protection

A captain needs fighters and five energy to initiate an attack while launched. Defense requires no energy and works while offline. A confirmed attack ends the attacker's beginner/recovery protection. Weapons have a 30-second attack cooldown. Both ships settle together inside the same immediate SQLite transaction; retries cannot repeat damage, charges, or loot. Target vessel identity prevents a delayed attack from striking a replacement ship.

Beginner and replacement captains receive two hours of protection. Surviving targets receive 15 minutes of recovery protection. Paid safe docking at Terra protects a parked ship for the reserved period (1–7 days). Each day costs 100 CR plus 5 CR per starting cargo hold. Launching ends the reservation; returning to Terra alone does not create a docking reservation. Protected targets cannot be attacked.

Standing orders are **hold**, **retreat**, or **surrender**. Retreat thresholds range from 10–90 percent hull integrity; retreat needs the hull's jump energy. A successful retreat goes to an adjacent sector without revealing a route directory. Surrender preserves at least one hull-integrity point and permits cargo capture when the attacker wins boarding superiority. Holding position can result in destruction.

Fighters determine engagement strength with bounded variation. Shields and armor reduce damage. Marines determine whether boarding succeeds. Boarding can remove 15–40 percent of each cargo item, capture ten percent of onboard credits, cause marine casualties, and disable a shield level after heavy damage. Captured goods cannot exceed the attacker's free holds; excess lost goods are destroyed. Bank deposits are never loot. Fighter casualties and hull damage occur even without boarding.

Zero hull integrity destroys the ship and all remaining onboard credits, cargo, troops, and installed equipment. The captain's escape pod returns to Terra; discoveries and bank deposits survive. Commission a Courier using 2,500 CR of bank reserves. If reserves are insufficient, emergency recovery supplies a Courier and 1,000 CR working capital; the bank is retained. Each destruction permits one replacement, guarded by ship identity and an idempotent receipt. Register a permanent name for that new vessel.

## NPC encounters and offline activity

Independent armed traders and pirates populate selected sectors outside Terra and the initial guided trading destination. Their states and casualties persist. Destroyed NPCs can return after six hours. Traders surrender cargo; pirates hold position. NPCs use the same combat, cloak detection, loss, and inventory rules as players.

The server checks parked ships once per minute. A pirate can attempt an encounter at most once per captain per 30 minutes; protection and cloaking apply. Detection attempts also consume that encounter interval. This remains active with a single player and while browsers are closed, as long as the server is running. NPC movement and ground combat are not part of this increment.

## Saves and verification

Schema 11 creates persistent vessel/NPC records and expands hull and command constraints. Existing saves receive a verified SQLite backup before the transactional migration; foreign keys are checked before commit and enforced for normal operations. Existing captains receive an initial protection period. No universe reset is required.

Validation covers migration from old saves, transfer to every hull, cargo/equipment fit refusal, bank isolation and retries, cloak timing/scans, offline PvP settlement, destruction/replacement identity, NPC raids, and existing game journeys. Prices and combat coefficients are initial values to adjust through playtesting.
