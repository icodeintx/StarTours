using StarTours.Application;
using StarTours.Domain;
using StarTours.Infrastructure;
using Xunit;

namespace StarTours.Tests;

public sealed partial class NavigationTests
{
    [Fact]
    public void Solo_full_load_route_allows_five_profitable_runs_then_recovers_with_elapsed_time_alone()
    {
        var world = UniverseGenerator.Generate(250, 1992, Now);
        var markets = StarterMarkets(world);
        foreach (var key in markets.Keys.ToArray()) markets[key] = markets[key] with { Managed = true };
        var player = new Player { EnergyAt = Now };
        var profit = Enumerable.Range(0, 6).Select(_ => BalanceRound(world, player, markets, 20)).ToArray();
        Assert.All(profit.Take(5), value => Assert.True(value > 0));
        Assert.True(profit.Zip(profit.Skip(1)).All(pair => pair.First > pair.Second), "Repeated runs still reduce profit.");
        Assert.True(profit[5] <= 0, "Rapidly repeating a full route should eventually lose its margin.");
        // No other player, simulated trade, or energy expenditure replenishes these markets.
        foreach (var sector in markets.Keys.Select(k => k.Sector).Distinct().ToArray())
        {
            var local = markets.Where(p => p.Key.Sector == sector).ToDictionary(p => p.Key.Product, p => p.Value);
            foreach (var (id, market) in PlanetEconomy.Advance(local, Now.AddHours(1))) markets[(sector, id)] = market;
        }
        var recovered = BalanceRound(world, player, markets, 20, Now.AddHours(1));
        Assert.True(recovered > 0 && recovered > profit[5], "One hour away should restore a useful profit.");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(42)]
    [InlineData(1992)]
    public void Ordinary_adjacent_ports_offer_useful_full_load_profits_without_bargaining(int seed)
    {
        var world = UniverseGenerator.Generate(1000, seed, Now);
        var starterNeighbor = world.GetSector(1).Neighbors.Min();
        var markets = world.Sectors.Where(s => s.Planet is not null && s.Number != 1 && s.Number != starterNeighbor)
            .ToDictionary(s => s.Number, s => MarketRules.Create(s.Planet!, Now, true, unchecked(seed ^ s.Number)));
        var candidates = 0; var profitable = 0; var worthwhile = 0;
        foreach (var origin in world.Sectors.Where(s => markets.ContainsKey(s.Number)))
        foreach (var neighbor in origin.Neighbors.Where(markets.ContainsKey))
        foreach (var seller in markets[origin.Number].Values.Where(m => m.SellsToPlayer && m.Stock >= 20))
        {
            if (!markets[neighbor].TryGetValue(seller.Commodity, out var buyer) || buyer.SellsToPlayer || buyer.Stock < 20) continue;
            candidates++;
            var cost = seller.Total(20); var margin = buyer.Total(20) - cost;
            if (margin > 0) profitable++;
            if (margin >= cost / 10m) worthwhile++;
        }
        Assert.True(candidates >= 20);
        Assert.True(profitable >= candidates * .75m, "Most matched ordinary markets should support a profitable full Courier delivery.");
        Assert.True(worthwhile >= candidates * .5m, "At least half should offer 10% gross cargo return before bargaining.");
    }

    [Fact]
    public void Slow_freight_catchup_matches_frequent_polling_across_restarts_and_delivery_boundaries()
    {
        var initial = FuelFactory();
        var polled = initial;
        for (var minute = 1; minute <= 997; minute++)
            polled = PlanetEconomy.Advance(polled, Now.AddMinutes(minute));
        var offline = PlanetEconomy.Advance(initial, Now.AddMinutes(997));
        foreach (var key in initial.Keys) Assert.Equal(polled[key], offline[key]);
        Assert.True(offline["fuel"].Stock > 0);
        Assert.Same(offline, PlanetEconomy.Advance(offline, Now.AddMinutes(997)));
        var split = PlanetEconomy.Advance(initial, Now.AddMinutes(127));
        split = PlanetEconomy.Advance(split, Now.AddMinutes(997));
        foreach (var key in initial.Keys) Assert.Equal(offline[key], split[key]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Scarcity_and_saturation_reduce_hidden_concessions_without_erasing_trader_personality(bool sells)
    {
        var full = new Market("ore", sells, 200, 200, 30, 0, Now, Managed: true);
        var terms = new BargainingTerms(450, 60);
        var depleted = BargainingRules.ForMarket(terms, full with { Stock = 40 });
        Assert.Equal(terms, BargainingRules.ForMarket(terms, full));
        Assert.InRange(depleted.MaximumConcessionBasisPoints, 50, 100);
        Assert.Equal(terms.CounterStepPercent, depleted.CounterStepPercent);
        Assert.Equal(terms, BargainingRules.ForMarket(terms, full with { Managed = false, Stock = 40 }));
        Assert.True(BargainingRules.ForMarket(terms with { MaximumConcessionBasisPoints = 250 }, full with { Stock = 100 })
            .MaximumConcessionBasisPoints < BargainingRules.ForMarket(terms, full with { Stock = 100 }).MaximumConcessionBasisPoints);
    }

    [Fact]
    public async Task Solo_factory_recovery_persists_and_invalidates_old_quotes_without_recording_phantom_trades()
    {
        var clock = new AdvancingClock(Now);
        using var store = new SqliteGameStore(Database, 250, 1992, clock);
        var state = await LandAtStart(new NavigationService(store, clock));
        await store.Update(game =>
        {
            game.Markets["equipment"] = game.Markets["equipment"] with { Stock = 100 };
            foreach (var id in new[] { "metals", "electronics" })
            {
                var m = game.Markets[id];
                game.Markets[id] = m with { Stock = m.SellsToPlayer ? 0 : m.Capacity };
            }
            return 0;
        });
        var service = new TradingService(store, clock, OfferCodec(clock));
        var quote = await service.Quote(new(state.GameId, 1, "equipment", "buy", 1), default);
        clock.Now = Now.AddMinutes(10);
        var recovered = await store.Read(game => game.Markets["equipment"]);
        Assert.True(recovered.Stock > 100);
        Assert.Equal("quote_changed", (await Assert.ThrowsAsync<GameRuleException>(() => service.Trade(Accept(quote), default))).Code);
        await store.Update(game => 0);
        using var reopened = new SqliteGameStore(Database, 250, 0, clock);
        Assert.Equal(recovered, await reopened.Read(game => game.Markets["equipment"]));
        Assert.Empty(await reopened.Read(game => game.Trades));
        Assert.Equal(10_000, await reopened.Read(game => game.Player.Credits));
    }
}
