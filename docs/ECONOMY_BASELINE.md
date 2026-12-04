# Economy baseline

Generated from the current domain rules. Opening offers only; no bargaining. A route is Terra machinery -> starter neighbor, then ore -> Terra. These are deterministic simulations, not human playtesting.

## Fresh starter route

| Holds traded | Machinery cost | Machinery sale | Ore cost | Ore sale | Profit | Energy |
| --- | --- | --- | --- | --- | --- | --- |
| 5 | 300 | 450 | 100 | 175 | 225 | 2 |
| 20 | 1225 | 1780 | 403 | 697 | 849 | 2 |
| 25 | 1542 | 2215 | 508 | 867 | 1032 | 2 |
| 40 | 2521 | 3497 | 829 | 1370 | 1517 | 2 |
| 60 | 3890 | 5151 | 1279 | 2019 | 2001 | 4 |
| 120 | 8427 | 9735 | 2771 | 3820 | 2357 | 4 |

Energy assumes Courier through 40 holds and Hauler above 40. Fresh stock/demand is 200 on all four markets.

## Repeating the same route

Each pilot has a separate starter Courier and 10,000 credits. Markets are shared. Pilots act in fixed order within a wave, with all trades at the wave timestamp; 2.5 simulated minutes pass between waves. A wave lets each pilot attempt one round. Stop at the first unaffordable, unprofitable, stock-limited, or energy-limited full round. No alternate routes or bargaining are searched. The fixed order intentionally exposes a worst-case queue disadvantage.

| Pilots sharing route | Load per pilot | Completed rounds | Pilots with no round | Total profit | Last round profit | Stop reason |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | 5 | 38 | 0 | 4274 | 2 | route no longer profitable |
| 1 | 20 | 6 | 0 | 2595 | 30 | route no longer profitable |
| 5 | 5 | 22 | 0 | 2548 | 9 | route no longer profitable |
| 5 | 20 | 5 | 0 | 2425 | 120 | route no longer profitable |
| 20 | 5 | 21 | 0 | 2426 | 1 | route no longer profitable |
| 20 | 20 | 5 | 15 | 2425 | 120 | route no longer profitable |

## Solo route after resting

Four immediate 20-unit rounds deplete the same route; each row independently rests that depleted market without any other traders.

| Minutes away | Next full round profit |
| --- | --- |
| 0 | 120 |
| 10 | 187 |
| 30 | 357 |
| 60 | 613 |
| 120 | 848 |
| 240 | 848 |

## Hull progression

| Hull | Starting / max holds | Purchase | Five extra holds | Energy / jump | Minutes / energy |
| --- | --- | --- | --- | --- | --- |
| Courier | 20 / 40 | 2500 | 1250 | 1 | 5 |
| Hauler | 60 / 120 | 20000 | 1500 | 2 | 5 |
| Pathfinder | 30 / 60 | 15000 | 2000 | 1 | 3 |

Purchases charge the full hull price, without trade-in credit. Cargo upgrades do not transfer to another hull. The starting bank already covers five Courier holds; route profit is additional income, not the prerequisite for the first upgrade.


## Ordinary adjacent-market opportunities

Fresh 1,000-sector seed-1992 markets, excluding the protected starter pair. Each opportunity is a directed one-hop, 20-unit commodity delivery. This is gross cargo profit; no return cargo, bargaining, or route strategy is assumed.

| Price curve | Candidate deliveries | Profitable | At least 10% cargo return |
| --- | --- | --- | --- |
| Previous steep curve | 121 | 67 | 35 |
| Current curve | 121 | 116 | 98 |

## Production and shortages

| Machinery stock after 5 min | No imported inputs | Ten metals and electronics imported |
| --- | --- | --- |
| Initially 180 / 200 | 180 | 200 |

Factories consume real inputs. Slow background freighters supply a two-batch input reserve every ten UTC minutes; residents and industry use imports each minute. These processes run without player trades.


## Seed coverage

| Universe size | Seeds sampled | Profitable fresh starter routes | Ordinary planets | Ordinary product slots |
| --- | --- | --- | --- | --- |
| 250 | 9 | 9 | 529 | 2802 |
| 1000 | 9 | 9 | 2158 | 11212 |
| 10000 | 9 | 9 | 21784 | 112518 |
