namespace StarTours.Domain;

public sealed record PlanetProduct(string Commodity, bool SellsToPlayer, int Rate = 1);
public sealed record Planet(string Name, PlanetProduct[] Products);
public sealed record Sector(int Number, string Name, int[] Neighbors, Planet? Planet, double X, double Y);

public sealed record Universe(Guid Id, int Seed, int GenerationVersion, DateTimeOffset StartedAt, Sector[] Sectors)
{
    public Sector GetSector(int number) => number >= 1 && number <= Sectors.Length
        ? Sectors[number - 1] : throw new GameRuleException("invalid_sector", "That sector does not exist.");
}

public sealed class GameRuleException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>Versioned, deterministic generation, linear in sector count; never builds an all-pairs graph.</summary>
public static class UniverseGenerator
{
    public const int Version = 5;
    public static Universe Generate(int count, int seed, DateTimeOffset now)
    {
        if (count is < 10 or > 10_000)
            throw new GameRuleException("invalid_size", "Choose between 10 and 10,000 sectors.");

        var random = new StableRandom(seed);
        var order = Enumerable.Range(2, count - 1).ToArray();
        for (var i = order.Length - 1; i > 0; i--)
        {
            var j = random.Next(i + 1);
            (order[i], order[j]) = (order[j], order[i]);
        }
        var route = new[] { 1 }.Concat(order).ToArray();
        var edges = Enumerable.Range(0, count + 1).Select(_ => new HashSet<int>()).ToArray();
        void Connect(int a, int b) { edges[a].Add(b); edges[b].Add(a); }
        // The shuffled spine guarantees connectivity, while its ends leave potential dead ends.
        for (var i = 1; i < route.Length; i++) Connect(route[i - 1], route[i]);
        for (var attempt = 0; attempt < count * 3; attempt++)
        {
            var a = 1 + random.Next(count);
            var b = 1 + random.Next(count);
            if (a != b && edges[a].Count < 4 && edges[b].Count < 4 && random.Next(3) == 0)
                Connect(a, b);
        }

        string[] names = ["Vega", "Orion", "Kepler", "Carina", "Lyra", "Draco", "Argo", "Cygnus", "Vela", "Perseus"];
        string[] regions = ["Reach", "Crossing", "Expanse", "Drift", "Passage", "Frontier"];
        var marketRandom = new StableRandom(unchecked(seed ^ 0x51A7B39D));
        var nameRandom = new StableRandom(unchecked(seed ^ 0x2D8B50A1));
        var planetNames = PlanetNames.Sequence(nameRandom.Next);
        var nextPlanetName = 0;
        PlanetProduct[] Products()
        {
            var commodities = MarketRules.Commodities.ToArray();
            for (var index = commodities.Length - 1; index > 0; index--)
            {
                var target = marketRandom.Next(index + 1);
                (commodities[index], commodities[target]) = (commodities[target], commodities[index]);
            }
            var products = commodities.Take(1 + marketRandom.Next(3))
                .Select(commodity => new PlanetProduct(commodity, true, 1 + marketRandom.Next(3))).ToDictionary(p => p.Commodity);
            foreach (var output in products.Values.ToArray())
                foreach (var input in CommodityCatalog.Get(output.Commodity).Inputs)
                    products.TryAdd(input.Commodity, new(input.Commodity, false, 1));
            foreach (var commodity in commodities.TakeLast(1 + marketRandom.Next(3)))
                if (CommodityCatalog.Get(commodity).ConsumerGood)
                    products.TryAdd(commodity, new(commodity, false, 1 + marketRandom.Next(3)));
            return products.Values.OrderBy(p => p.Commodity).ToArray();
        }
        Planet Starter(Planet planet, bool terra)
        {
            // Reserve the two directions needed by the saved first-route guide.
            // Any third product retains its randomly generated availability/direction.
            var products = planet.Products.ToDictionary(product => product.Commodity);
            products["equipment"] = new("equipment", terra);
            products["ore"] = new("ore", !terra);
            if (terra) products["metals"] = new("metals", true);
            foreach (var output in products.Values.Where(p => p.SellsToPlayer).ToArray())
                foreach (var input in CommodityCatalog.Get(output.Commodity).Inputs)
                    products.TryAdd(input.Commodity, new(input.Commodity, false));
            return planet with { Products = products.Values.OrderBy(product => product.Commodity).ToArray() };
        }
        var sectors = new Sector[count];
        for (var i = 1; i <= count; i++)
        {
            var angle = i * 2.399963229728653;
            var radius = Math.Sqrt(i / (double)count) * 450;
            var hasPlanet = i == 1 || random.Next(100) < 24;
            var name = i == 1 ? "Sol Anchorage" : $"{names[random.Next(names.Length)]} {regions[random.Next(regions.Length)]}";
            var planet = !hasPlanet ? null : new Planet(i == 1 ? "Terra" : planetNames[nextPlanetName++], Products());
            if (i == 1) planet = Starter(planet!, true);
            sectors[i - 1] = new Sector(i, name, edges[i].Order().ToArray(), planet,
                Math.Round(500 + Math.Cos(angle) * radius, 2), Math.Round(500 + Math.Sin(angle) * radius, 2));
        }
        // A nearby complementary planet makes the first trade route possible for every seed.
        var starter = sectors[0].Neighbors[0];
        var starterPlanet = sectors[starter - 1].Planet ?? new Planet(planetNames[nextPlanetName++], Products());
        sectors[starter - 1] = sectors[starter - 1] with { Planet = Starter(starterPlanet, false) };
        // Randomize activities, but never generate a commodity without a source or destination.
        var worlds = sectors.Where(s => s.Planet is not null).Select(s => s.Number).ToArray();
        foreach (var commodity in CommodityCatalog.All)
        {
            if (!worlds.Any(n => sectors[n - 1].Planet!.Products.Any(p => p.Commodity == commodity.Id && p.SellsToPlayer)))
            {
                var number = worlds[(Array.IndexOf(MarketRules.Commodities, commodity.Id) + 2) % worlds.Length];
                var planet = sectors[number - 1].Planet!;
                var products = planet.Products.ToDictionary(p => p.Commodity);
                products[commodity.Id] = new(commodity.Id, true, 1 + marketRandom.Next(3));
                foreach (var input in commodity.Inputs) products.TryAdd(input.Commodity, new(input.Commodity, false));
                sectors[number - 1] = sectors[number - 1] with { Planet = planet with { Products = products.Values.OrderBy(p => p.Commodity).ToArray() } };
            }
            if (!worlds.Any(n => sectors[n - 1].Planet!.Products.Any(p => p.Commodity == commodity.Id && !p.SellsToPlayer)))
            {
                var number = worlds.FirstOrDefault(n => (n != 1 || commodity.Id != "equipment") && (n != starter || commodity.Id != "ore") &&
                    !sectors[n - 1].Planet!.Products.Any(p => p.Commodity == commodity.Id && p.SellsToPlayer));
                // If every planet exports this product, turn one into an importer; another
                // source remains. Never override the two protected tutorial directions.
                if (number == 0) number = worlds.First(n => (n != 1 || commodity.Id != "equipment") && (n != starter || commodity.Id != "ore"));
                if (number != 0)
                {
                    var planet = sectors[number - 1].Planet!;
                    sectors[number - 1] = sectors[number - 1] with { Planet = planet with { Products = planet.Products.Where(p => p.Commodity != commodity.Id)
                        .Append(new(commodity.Id, false)).OrderBy(p => p.Commodity).ToArray() } };
                }
            }
        }
        return new Universe(Guid.NewGuid(), seed, Version, now, sectors);
    }

    private sealed class StableRandom(int seed)
    {
        private uint state = unchecked((uint)seed) ^ 0x9E3779B9u;
        public int Next(int limit)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            if (state == 0) state = 0xA341316Cu;
            return (int)(state % (uint)limit);
        }
    }
}
