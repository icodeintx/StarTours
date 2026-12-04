using System.Globalization;

namespace StarTours.Domain;

/// <summary>Lazy deterministic minute simulation. Imports are real inventories, not free factory inputs.</summary>
public static class PlanetEconomy
{
    public static Dictionary<string, Market> Advance(Dictionary<string, Market> source, DateTimeOffset now)
    {
        if (source.Count == 0 || !source.Values.All(m => m.Managed)) return source;
        var start = source.Values.First().UpdatedAt;
        if (source.Values.Any(m => m.UpdatedAt != start)) throw new InvalidDataException("Planetary economy clocks do not agree.");
        var minutes = (long)Math.Floor((now - start).TotalMinutes);
        if (minutes <= 0) return source;
        var markets = source.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        var keys = CommodityCatalog.All.Where(c => markets.ContainsKey(c.Id)).Select(c => c.Id).ToArray();
        var revisions = keys.ToDictionary(key => key, key => source[key].Revision, StringComparer.Ordinal);
        var seen = new Dictionary<string, (long Tick, long[] Revisions)>(StringComparer.Ordinal);
        long tick = 0;
        while (tick < minutes)
        {
            // Bounded stores make the system finite. Skip repeated stock cycles during long absences.
            var before = keys.Select(key => markets[key].Stock).ToArray();
            var minute = start.UtcTicks / TimeSpan.TicksPerMinute + tick + 1;
            var signature = (minute % 10).ToString(CultureInfo.InvariantCulture) + ":" + string.Join(',', before.Select(stock => stock.ToString(CultureInfo.InvariantCulture)));
            if (seen.TryGetValue(signature, out var previous))
            {
                var cycle = tick - previous.Tick;
                var repetitions = (minutes - tick) / cycle;
                if (repetitions > 0)
                {
                    for (var i = 0; i < keys.Length; i++)
                        revisions[keys[i]] = checked(revisions[keys[i]] + (revisions[keys[i]] - previous.Revisions[i]) * repetitions);
                    tick += repetitions * cycle; continue;
                }
            }
            else seen.Add(signature, (tick, keys.Select(key => revisions[key]).ToArray()));

            // Slow background freighters supply real factory inputs every ten UTC minutes.
            // Only a two-batch reserve is supplied; player deliveries can run factories faster.
            if (minute % 10 == 0)
            {
                var inputs = CommodityCatalog.All.Where(c => markets.TryGetValue(c.Id, out var m) && m.SellsToPlayer)
                    .SelectMany(c => c.Inputs).GroupBy(i => i.Commodity);
                foreach (var input in inputs)
                    if (markets.TryGetValue(input.Key, out var material) && !material.SellsToPlayer)
                    {
                        var reserve = Math.Min(material.Capacity, input.Sum(i => i.Quantity) * 2);
                        var delivered = Math.Max(0, reserve - Inventory(material));
                        markets[input.Key] = material with { Stock = material.Stock - delivered };
                    }
            }

            // Catalog order is topological: raw materials precede manufactured goods.
            foreach (var item in CommodityCatalog.All)
            {
                if (!markets.TryGetValue(item.Id, out var output) || !output.SellsToPlayer) continue;
                var units = Math.Min(output.Rate, (output.Capacity - output.Stock) / item.OutputPerBatch);
                foreach (var input in item.Inputs)
                    units = Math.Min(units, markets.TryGetValue(input.Commodity, out var material)
                        ? Inventory(material) / input.Quantity : 0);
                if (units <= 0) continue;
                foreach (var input in item.Inputs)
                {
                    var material = markets[input.Commodity];
                    markets[input.Commodity] = material with { Stock = material.Stock + (material.SellsToPlayer ? -1 : 1) * units * input.Quantity };
                }
                markets[item.Id] = output with { Stock = output.Stock + units * item.OutputPerBatch };
            }
            // Residents and local industry use imports even with no human traders.
            foreach (var item in CommodityCatalog.All)
                if (markets.TryGetValue(item.Id, out var market) && !market.SellsToPlayer)
                    markets[item.Id] = market with { Stock = Math.Min(market.Capacity, market.Stock + market.Rate) };

            for (var i = 0; i < keys.Length; i++)
                if (markets[keys[i]].Stock != before[i]) revisions[keys[i]] = checked(revisions[keys[i]] + 1);
            tick++;
        }
        foreach (var key in markets.Keys.ToArray())
            markets[key] = markets[key] with { UpdatedAt = start.AddMinutes(minutes), Revision = revisions[key] };
        return markets;
    }

    public static int Inventory(Market market) => market.SellsToPlayer ? market.Stock : market.Capacity - market.Stock;

    public static string Activity(Market market, IReadOnlyDictionary<string, Market> markets)
    {
        if (!market.Managed) return "Local exchange";
        var item = CommodityCatalog.Get(market.Commodity);
        if (!market.SellsToPlayer)
            return item.ConsumerGood ? "Local consumption and industry" : "Local industry and factory input";
        if (market.Stock >= market.Capacity) return "Storage full";
        if (market.Capacity - market.Stock < item.OutputPerBatch) return "Storage almost full";
        var missing = item.Inputs.Where(i => !markets.TryGetValue(i.Commodity, out var m) || Inventory(m) < i.Quantity)
            .Select(i => CommodityCatalog.Get(i.Commodity).Name).ToArray();
        return missing.Length > 0 ? "Waiting for " + string.Join(", ", missing) : item.Inputs.Length == 0 ? "Extracting" : "Producing";
    }
}
