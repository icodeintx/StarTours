using StarTours.Domain;

// Read-only balance harness: no save path, database, server, account, or network access.
var epoch = new DateTimeOffset(2026, 12, 3, 0, 0, 0, TimeSpan.Zero);
Console.WriteLine("# Economy baseline\n");
Console.WriteLine("Generated from the current domain rules. Opening offers only; no bargaining. A route is Terra machinery -> starter neighbor, then ore -> Terra. These are deterministic simulations, not human playtesting.\n");
Console.WriteLine("## Fresh starter route\n");
Console.WriteLine("| Holds traded | Machinery cost | Machinery sale | Ore cost | Ore sale | Profit | Energy |\n| --- | --- | --- | --- | --- | --- | --- |");
var universe = UniverseGenerator.Generate(250, 1992, epoch);
foreach (var quantity in new[] { 5, 20, 25, 40, 60, 120 })
{
    var pair = new StarterPair(universe, epoch);
    var quote = pair.Preview(quantity, epoch);
    Console.WriteLine($"| {quantity} | {quote.EquipmentCost} | {quote.EquipmentSale} | {quote.OreCost} | {quote.OreSale} | {quote.Profit} | {(quantity > 40 ? 4 : 2)} |");
}
Console.WriteLine("\nEnergy assumes Courier through 40 holds and Hauler above 40. Fresh stock/demand is 200 on all four markets.\n");
Console.WriteLine("## Repeating the same route\n");
Console.WriteLine("Each pilot has a separate starter Courier and 10,000 credits. Markets are shared. Pilots act in fixed order within a wave, with all trades at the wave timestamp; 2.5 simulated minutes pass between waves. A wave lets each pilot attempt one round. Stop at the first unaffordable, unprofitable, stock-limited, or energy-limited full round. No alternate routes or bargaining are searched. The fixed order intentionally exposes a worst-case queue disadvantage.\n");
Console.WriteLine("| Pilots sharing route | Load per pilot | Completed rounds | Pilots with no round | Total profit | Last round profit | Stop reason |\n| --- | --- | --- | --- | --- | --- | --- |");
foreach (var pilots in new[] { 1, 5, 20 })
foreach (var quantity in new[] { 5, 20 })
{
    var pair = new StarterPair(universe, epoch);
    var players = Enumerable.Range(0, pilots).Select(_ => new Player { EnergyAt = epoch }).ToArray();
    var now = epoch;
    var completed = new int[pilots];
    long profit = 0, lastProfit = 0;
    var rounds = 0;
    var reason = "100-round safety limit";
    for (var i = 0; i < 100; i++)
    {
        var player = players[i % players.Length];
        player.RecoverEnergy(now);
        if (pair.Stock(now) < quantity) { reason = "insufficient stock/demand"; break; }
        var quote = pair.Preview(quantity, now);
        if (quote.Profit <= 0) { reason = "route no longer profitable"; break; }
        if (player.Credits < quote.EquipmentCost) { reason = "insufficient purchase funds"; break; }
        if (player.Energy < player.Hull.JumpEnergy * 2) { reason = "energy recovery needed"; break; }
        lastProfit = pair.Travel(player, quantity, now);
        profit += lastProfit; rounds++; completed[i % players.Length]++;
        if ((i + 1) % players.Length == 0) now = now.AddMinutes(2.5);
    }
    Console.WriteLine($"| {pilots} | {quantity} | {rounds} | {completed.Count(n => n == 0)} | {profit} | {lastProfit} | {reason} |");
}
Console.WriteLine("\n## Solo route after resting\n");
Console.WriteLine("Four immediate 20-unit rounds deplete the same route; each row independently rests that depleted market without any other traders.\n");
Console.WriteLine("| Minutes away | Next full round profit |\n| --- | --- |");
foreach (var minutes in new[] { 0, 10, 30, 60, 120, 240 })
{
    var pair = new StarterPair(universe, epoch);
    var player = new Player { EnergyAt = epoch };
    for (var round = 0; round < 4; round++) pair.Travel(player, 20, epoch);
    Console.WriteLine($"| {minutes} | {pair.Preview(20, epoch.AddMinutes(minutes)).Profit} |");
}
Console.WriteLine("\n## Hull progression\n");
Console.WriteLine("| Hull | Starting / max holds | Purchase | Five extra holds | Energy / jump | Minutes / energy |\n| --- | --- | --- | --- | --- | --- |");
foreach (var hull in ShipCatalog.Hulls)
    Console.WriteLine($"| {hull.Name} | {hull.StartingHolds} / {hull.MaximumHolds} | {hull.Price} | {hull.HoldPrice * 5} | {hull.JumpEnergy} | {hull.RecoveryMinutes} |");
Console.WriteLine("\nPurchases charge the full hull price, without trade-in credit. Cargo upgrades do not transfer to another hull. The starting bank already covers five Courier holds; route profit is additional income, not the prerequisite for the first upgrade.\n");
Console.WriteLine("\n## Ordinary adjacent-market opportunities\n");
Console.WriteLine("Fresh 1,000-sector seed-1992 markets, excluding the protected starter pair. Each opportunity is a directed one-hop, 20-unit commodity delivery. This is gross cargo profit; no return cargo, bargaining, or route strategy is assumed.\n");
var sample = UniverseGenerator.Generate(1000, 1992, epoch);
var protectedNeighbor = sample.GetSector(1).Neighbors.Min();
var ordinaryMarkets = sample.Sectors.Where(s => s.Planet is not null && s.Number != 1 && s.Number != protectedNeighbor)
    .ToDictionary(s => s.Number, s => MarketRules.Create(s.Planet!, epoch, true, unchecked(sample.Seed ^ s.Number)));
var candidates = 0; var profitableDeliveries = 0; var worthwhile = 0; var previousProfitable = 0; var previousWorthwhile = 0;
long PreviousTotal(Market market, int quantity) => Enumerable.Range(0, quantity).Sum(i => (long)(market.SellsToPlayer
    ? market.BasePrice + (market.Capacity - market.Stock + i) * market.BasePrice / market.Capacity
    : market.BasePrice - (market.Capacity - market.Stock + i) * market.BasePrice * 3 / (5 * market.Capacity)));
foreach (var origin in sample.Sectors.Where(s => ordinaryMarkets.ContainsKey(s.Number)))
foreach (var neighbor in origin.Neighbors.Where(ordinaryMarkets.ContainsKey))
foreach (var seller in ordinaryMarkets[origin.Number].Values.Where(m => m.SellsToPlayer && m.Stock >= 20))
{
    if (!ordinaryMarkets[neighbor].TryGetValue(seller.Commodity, out var buyer) || buyer.SellsToPlayer || buyer.Stock < 20) continue;
    candidates++;
    var cost = seller.Total(20); var margin = buyer.Total(20) - cost;
    var oldCost = PreviousTotal(seller, 20); var oldMargin = PreviousTotal(buyer, 20) - oldCost;
    if (margin > 0) profitableDeliveries++;
    if (margin >= cost / 10m) worthwhile++;
    if (oldMargin > 0) previousProfitable++;
    if (oldMargin >= oldCost / 10m) previousWorthwhile++;
}
Console.WriteLine("| Price curve | Candidate deliveries | Profitable | At least 10% cargo return |\n| --- | --- | --- | --- |");
Console.WriteLine($"| Previous steep curve | {candidates} | {previousProfitable} | {previousWorthwhile} |");
Console.WriteLine($"| Current curve | {candidates} | {profitableDeliveries} | {worthwhile} |\n");
Console.WriteLine("## Production and shortages\n");
var works = MarketRules.Create(new Planet("Works", [new("equipment", true), new("metals", false), new("electronics", false)]), epoch, true, starter: true);
works["equipment"] = works["equipment"] with { Stock = 180 };
Console.WriteLine("| Machinery stock after 5 min | No imported inputs | Ten metals and electronics imported |\n| --- | --- | --- |");
var blocked = PlanetEconomy.Advance(works, epoch.AddMinutes(5));
works["metals"] = works["metals"] with { Stock = 190 }; works["electronics"] = works["electronics"] with { Stock = 190 };
var supplied = PlanetEconomy.Advance(works, epoch.AddMinutes(5));
Console.WriteLine($"| Initially 180 / 200 | {blocked["equipment"].Stock} | {supplied["equipment"].Stock} |");
Console.WriteLine("\nFactories consume real inputs. Slow background freighters supply a two-batch input reserve every ten UTC minutes; residents and industry use imports each minute. These processes run without player trades.\n");
Console.WriteLine("\n## Seed coverage\n");
Console.WriteLine("| Universe size | Seeds sampled | Profitable fresh starter routes | Ordinary planets | Ordinary product slots |\n| --- | --- | --- | --- | --- |");
foreach (var size in new[] { 250, 1_000, 10_000 })
{
    var profitable = 0; var planets = 0; var slots = 0;
    foreach (var seed in new[] { 0, 1, -1, 24, 42, 1992, 2026, int.MinValue, int.MaxValue })
    {
        var world = UniverseGenerator.Generate(size, seed, epoch);
        var pair = new StarterPair(world, epoch);
        if (pair.Preview(20, epoch).Profit > 0) profitable++;
        var ordinary = world.Sectors.Where(s => s.Number != 1 && s.Number != pair.Neighbor && s.Planet is not null).ToArray();
        planets += ordinary.Length; slots += ordinary.Sum(s => s.Planet!.Products.Length);
    }
    Console.WriteLine($"| {size} | 9 | {profitable} | {planets} | {slots} |");
}

sealed record RoundQuote(long EquipmentCost, long EquipmentSale, long OreCost, long OreSale)
{
    public long Profit => EquipmentSale - EquipmentCost + OreSale - OreCost;
}

sealed class StarterPair
{
    private readonly Universe universe;
    private readonly Dictionary<(int Sector, string Product), Market> markets = [];
    public int Neighbor { get; }
    public StarterPair(Universe universe, DateTimeOffset epoch)
    {
        this.universe = universe;
        Neighbor = universe.GetSector(1).Neighbors.Min();
        foreach (var sector in new[] { 1, Neighbor })
            foreach (var (product, market) in MarketRules.Create(universe.GetSector(sector).Planet!, epoch, true, starter: true))
                markets[(sector, product)] = market;
    }
    private void Advance(DateTimeOffset now)
    {
        foreach (var sector in new[] { 1, Neighbor })
        {
            var local = markets.Where(p => p.Key.Sector == sector).ToDictionary(p => p.Key.Product, p => p.Value);
            foreach (var (id, market) in PlanetEconomy.Advance(local, now)) markets[(sector, id)] = market;
        }
    }
    public int Stock(DateTimeOffset now)
    {
        Advance(now);
        return new[] { (1, "equipment"), (Neighbor, "equipment"), (Neighbor, "ore"), (1, "ore") }.Min(key => markets[key].Stock);
    }
    public RoundQuote Preview(int quantity, DateTimeOffset now)
    {
        Advance(now);
        return new(markets[(1, "equipment")].Total(quantity), markets[(Neighbor, "equipment")].Total(quantity),
            markets[(Neighbor, "ore")].Total(quantity), markets[(1, "ore")].Total(quantity));
    }
    public long Travel(Player player, int quantity, DateTimeOffset now)
    {
        var before = player.Credits;
        if (!player.Landed) player.Land(universe, now);
        Trade(player, "equipment", "buy", quantity, now);
        player.Launch(universe, now); player.Jump(universe, Neighbor, now); player.Land(universe, now);
        Trade(player, "equipment", "sell", quantity, now);
        Trade(player, "ore", "buy", quantity, now);
        player.Launch(universe, now); player.Jump(universe, 1, now); player.Land(universe, now);
        Trade(player, "ore", "sell", quantity, now);
        return player.Credits - before;
    }
    private void Trade(Player player, string product, string side, int quantity, DateTimeOffset now)
    {
        Advance(now);
        var key = (player.Sector, product);
        markets[key] = MarketRules.Execute(player, universe, markets[key].At(now), side, quantity);
    }
}
