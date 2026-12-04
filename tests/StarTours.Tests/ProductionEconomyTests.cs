using StarTours.Application;
using StarTours.Domain;
using StarTours.Infrastructure;
using Xunit;

namespace StarTours.Tests;

public sealed partial class NavigationTests
{
    private static Dictionary<string, Market> FuelFactory() => MarketRules.Create(
        new Planet("Factory", [new("fuel", true, 2), new("chemicals", false)]), Now, true, starter: true)
        .ToDictionary(p => p.Key, p => p.Value with { Stock = p.Key == "fuel" ? 0 : p.Value.Capacity });

    [Fact]
    public void Commodity_catalog_has_ten_distinct_goods_and_acyclic_production_inputs()
    {
        Assert.Equal(10, CommodityCatalog.All.Count);
        Assert.Equal(10, MarketRules.Commodities.Distinct().Count());
        var available = new HashSet<string>();
        foreach (var commodity in CommodityCatalog.All)
        {
            Assert.True(commodity.ExportPrice > 0 && commodity.ImportPrice > commodity.ExportPrice);
            Assert.InRange(commodity.Storage, 50, 1000);
            Assert.True(commodity.ExportPrice * commodity.OutputPerBatch >= commodity.Inputs.Sum(i => CommodityCatalog.Get(i.Commodity).ImportPrice * i.Quantity));
            Assert.All(commodity.Inputs, input => { Assert.Contains(input.Commodity, available); Assert.True(input.Quantity > 0); });
            available.Add(commodity.Id);
        }
        Assert.Equal("Food", CommodityCatalog.Get("provisions").Name);
        Assert.Equal("Machinery", CommodityCatalog.Get("equipment").Name);
    }

    [Fact]
    public void Factories_use_real_inputs_and_background_freighters_prevent_permanent_stalls()
    {
        var factory = FuelFactory();
        var blocked = PlanetEconomy.Advance(factory, Now.AddMinutes(9));
        Assert.Equal(0, blocked["fuel"].Stock);
        Assert.Contains("Chemicals", PlanetEconomy.Activity(blocked["fuel"], blocked));
        var delivered = PlanetEconomy.Advance(factory, Now.AddMinutes(10));
        Assert.Equal(6, delivered["fuel"].Stock);
        Assert.Equal(36, PlanetEconomy.Advance(factory, Now.AddHours(1))["fuel"].Stock);
        var planet = new Planet("Factory", [new("fuel", true, 2), new("chemicals", false)]);
        var universe = new Universe(Guid.NewGuid(), 1, 5, Now, [new(1, "Factory sector", [], planet, 0, 0)]);
        var player = new Player { Landed = true, EnergyAt = Now, Cargo = new() { ["chemicals"] = 4 } };
        factory["chemicals"] = MarketRules.Execute(player, universe, factory["chemicals"], "sell", 4);
        var produced = PlanetEconomy.Advance(factory, Now.AddMinutes(3));
        Assert.Equal(9, produced["fuel"].Stock);
        Assert.Equal(0, PlanetEconomy.Inventory(produced["chemicals"]));
        Assert.Equal(produced["chemicals"].Capacity, produced["chemicals"].Stock);
        Assert.Empty(player.Cargo);
        Assert.Equal(0, factory["fuel"].Stock); // Projections do not mutate the saved snapshot.
    }

    [Fact]
    public void Raw_production_and_resident_consumption_obey_rates_storage_and_fractional_minutes()
    {
        var markets = MarketRules.Create(new("Settlement", [new("ore", true, 3), new("provisions", false, 2)]), Now, true, starter: true);
        markets["ore"] = markets["ore"] with { Stock = 0 };
        markets["provisions"] = markets["provisions"] with { Stock = 197 };
        var first = PlanetEconomy.Advance(markets, Now.AddSeconds(90));
        Assert.Equal(3, first["ore"].Stock);
        Assert.Equal(199, first["provisions"].Stock);
        Assert.Equal(Now.AddMinutes(1), first["ore"].UpdatedAt);
        Assert.Equal(first, PlanetEconomy.Advance(first, Now.AddSeconds(119)));
        var later = PlanetEconomy.Advance(first, Now.AddMinutes(2));
        Assert.Equal(6, later["ore"].Stock);
        Assert.Equal(200, later["provisions"].Stock);
        var full = PlanetEconomy.Advance(markets, Now.AddYears(200));
        Assert.Equal(200, full["ore"].Stock);
        Assert.Equal(200, full["provisions"].Stock);
        Assert.Equal(full["ore"].Stock, full["ore"].At(Now.AddYears(201)).Stock);
    }

    [Fact]
    public void Offline_catchup_matches_minute_by_minute_updates_including_revisions()
    {
        var planet = new Planet("Integrated works", CommodityCatalog.All.Select(c => new PlanetProduct(c.Id, true, 3)).ToArray());
        var start = MarketRules.Create(planet, Now, true);
        foreach (var key in start.Keys.ToArray()) start[key] = start[key] with { Stock = 0 };
        var smallSteps = start;
        for (var minute = 1; minute <= 500; minute++) smallSteps = PlanetEconomy.Advance(smallSteps, Now.AddMinutes(minute));
        var oneStep = PlanetEconomy.Advance(start, Now.AddMinutes(500));
        foreach (var key in start.Keys) Assert.Equal(smallSteps[key], oneStep[key]);
        var unchanged = PlanetEconomy.Advance(oneStep, Now.AddMinutes(400));
        Assert.Same(oneStep, unchanged);
        Assert.All(oneStep.Values, market => Assert.InRange(market.Stock, 0, market.Capacity));
    }

    [Fact]
    public void Local_industry_restores_input_demand_without_player_or_factory_activity()
    {
        var markets = MarketRules.Create(new("Warehouse", [new("ore", false)]), Now, true);
        markets["ore"] = markets["ore"] with { Stock = 10 };
        var result = PlanetEconomy.Advance(markets, Now.AddYears(1));
        Assert.Equal(result["ore"].Capacity, result["ore"].Stock);
        Assert.True(result["ore"].Revision > markets["ore"].Revision);
    }

    [Fact]
    public void A_factory_waits_for_enough_storage_for_a_whole_batch_without_consuming_inputs()
    {
        var factory = FuelFactory();
        factory["fuel"] = factory["fuel"] with { Stock = 199 };
        factory["chemicals"] = factory["chemicals"] with { Stock = 190 };
        var result = PlanetEconomy.Advance(factory, Now.AddMinutes(5));
        Assert.Equal(199, result["fuel"].Stock);
        Assert.Equal(195, result["chemicals"].Stock); // Local industry uses five, but the full factory uses none.
        Assert.Equal("Storage almost full", PlanetEconomy.Activity(result["fuel"], result));
    }

    [Fact]
    public async Task An_unvisited_planet_advances_from_universe_creation_not_first_arrival()
    {
        var clock = new AdvancingClock(Now);
        using var store = new SqliteGameStore(Database, 250, 1992, clock);
        var target = await store.Read(game => game.Universe.Sectors.First(s => s.Number != 1 && s.Number != game.Universe.GetSector(1).Neighbors.Min() && s.Planet is not null &&
            s.Planet.Products.Count(p => p.SellsToPlayer) == 1 &&
            s.Planet.Products.Any(p => p.SellsToPlayer && p.Commodity is "ore" or "water")));
        var product = target.Planet!.Products.Single(p => p.SellsToPlayer);
        var initial = await store.Read(game => MarketRules.Create(target.Planet!, game.Universe.StartedAt, true,
            unchecked(game.Universe.Seed ^ target.Number), target.Number == game.Universe.GetSector(1).Neighbors.Min())[product.Commodity]);
        clock.Now = Now.AddMinutes(10);
        await store.Update(game => { game.Player.Sector = target.Number; game.Player.Discovered.Add(target.Number); game.Markets.Clear(); return 0; });
        var arrived = await store.Read(game => game.Markets[product.Commodity]);
        Assert.Equal(Math.Min(initial.Capacity, initial.Stock + product.Rate * 10), arrived.Stock);
        Assert.Equal(clock.Now, arrived.UpdatedAt);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(250)]
    [InlineData(1_000)]
    [InlineData(10_000)]
    public void Production_profiles_have_valid_inputs_rates_and_worldwide_trade_opportunities(int size)
    {
        foreach (var seed in new[] { 0, 1992, -1, int.MaxValue })
        {
            var universe = UniverseGenerator.Generate(size, seed, Now);
            var planets = universe.Sectors.Where(s => s.Planet is not null).Select(s => s.Planet!).ToArray();
            foreach (var item in CommodityCatalog.All)
            {
                Assert.Contains(planets, p => p.Products.Any(g => g.Commodity == item.Id && g.SellsToPlayer));
                Assert.Contains(planets, p => p.Products.Any(g => g.Commodity == item.Id && !g.SellsToPlayer));
            }
            foreach (var planet in planets)
            foreach (var product in planet.Products)
            {
                Assert.InRange(product.Rate, 1, 3);
                if (product.SellsToPlayer)
                    Assert.All(CommodityCatalog.Get(product.Commodity).Inputs,
                        input => Assert.Contains(planet.Products, p => p.Commodity == input.Commodity));
            }
        }
    }

    [Fact]
    public async Task Production_is_shared_persisted_and_does_not_replay_after_reopening()
    {
        var clock = new AdvancingClock(Now);
        using var store = new SqliteGameStore(Database, 250, 1992, clock);
        var state = await LandAtStart(new NavigationService(store, clock));
        await store.Update(game =>
        {
            game.Markets["equipment"] = game.Markets["equipment"] with { Stock = 190 };
            foreach (var id in new[] { "metals", "electronics" })
            {
                var m = game.Markets[id]; game.Markets[id] = m with { Stock = m.SellsToPlayer ? 20 : m.Capacity - 20 };
            }
            return 0;
        });
        var trading = new TradingService(store, clock, OfferCodec(clock));
        var oldQuote = await trading.Quote(new(state.GameId, 1, "equipment", "buy", 1), default);
        clock.Now = Now.AddMinutes(1);
        var current = await store.Read(game => game.Markets["equipment"]);
        Assert.Equal(194, current.Stock);
        Assert.Equal("quote_changed", (await Assert.ThrowsAsync<GameRuleException>(() => trading.Trade(Accept(oldQuote), default))).Code);
        await store.Update(game => 0); // Save the computed production atomically without a player trade.
        using var reopened = new SqliteGameStore(Database, 250, 0, clock);
        using var other = new SqliteGameStore(Database, 250, 0, clock, "other");
        Assert.Equal(current, await reopened.Read(game => game.Markets["equipment"]));
        Assert.Equal(current, await other.Read(game => game.Markets["equipment"]));
        Assert.Equal(10_000, await store.Read(game => game.Player.Credits));
        Assert.Empty(await store.Read(game => game.Trades));
    }

    [Fact]
    public async Task Delivering_a_new_commodity_through_the_trade_service_restarts_a_real_saved_factory()
    {
        var clock = new AdvancingClock(Now);
        using var store = new SqliteGameStore(Database, 250, 1992, clock);
        var sector = await store.Read(game => game.Universe.Sectors.First(s => s.Planet is not null &&
            s.Planet.Products.Any(p => p.Commodity == "fuel" && p.SellsToPlayer) &&
            s.Planet.Products.Any(p => p.Commodity == "chemicals" && !p.SellsToPlayer) &&
            !s.Planet.Products.Any(p => p.Commodity == "metals" && p.SellsToPlayer)).Number);
        await store.Update(game =>
        {
            game.Player.Sector = sector; game.Player.Landed = true; game.Player.Discovered.Add(sector);
            game.Player.Cargo["chemicals"] = 1; game.Markets.Clear(); return 0;
        });
        await store.Update(game =>
        {
            game.Markets["fuel"] = game.Markets["fuel"] with { Stock = 0 };
            var input = game.Markets["chemicals"];
            game.Markets["chemicals"] = input with { Stock = input.Capacity };
            return 0;
        });
        var navigation = new NavigationService(store, clock);
        var start = await navigation.State(default);
        Assert.Contains("Chemicals", start.Markets.Single(m => m.Commodity == "fuel").Activity);
        var trading = new TradingService(store, clock, OfferCodec(clock));
        var quote = await trading.Quote(new(start.GameId, sector, "chemicals", "sell", 1), default);
        await trading.Trade(Accept(quote), default);
        clock.Now = Now.AddMinutes(1);
        var result = await navigation.State(default);
        Assert.Equal(3, result.Markets.Single(m => m.Commodity == "fuel").Stock);
        var demand = result.Markets.Single(m => m.Commodity == "chemicals");
        Assert.Equal(demand.Capacity, demand.Stock);
        Assert.Equal(10_000 + quote.Total, result.Credits);
        Assert.Empty(result.Cargo);
    }

    [Theory]
    [InlineData("water")]
    [InlineData("metals")]
    [InlineData("fuel")]
    [InlineData("chemicals")]
    [InlineData("electronics")]
    [InlineData("medicine")]
    [InlineData("luxuries")]
    public async Task New_commodities_trade_persist_and_have_book_values(string commodity)
    {
        using var store = Store();
        var clock = new FixedClock(Now);
        var sector = await store.Read(game => game.Universe.Sectors.First(s => s.Planet?.Products.Any(p => p.Commodity == commodity && p.SellsToPlayer) == true).Number);
        await store.Update(game => { game.Player.Sector = sector; game.Player.Landed = true; game.Player.Discovered.Add(sector); game.Markets.Clear(); return 0; });
        var trading = new TradingService(store, clock, OfferCodec(clock));
        var gameId = await store.Read(game => game.Universe.Id);
        var quote = await trading.Quote(new(gameId, sector, commodity, "buy", 1), default);
        var request = Accept(quote);
        await trading.Trade(request, default); await trading.Trade(request, default);
        using var reopened = Store();
        Assert.Equal(1, await reopened.Read(game => game.Player.Cargo[commodity]));
        Assert.Equal(10_000 - quote.Total, await reopened.Read(game => game.Player.Credits));
        Assert.Equal(CommodityCatalog.Get(commodity).ExportPrice, await reopened.Read(game => ProgressionRules.Value(game.Player).CargoValue));
        Assert.Single(await reopened.Read(game => game.Trades));
    }
}
