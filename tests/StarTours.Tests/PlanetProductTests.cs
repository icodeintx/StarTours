using System.Text.Json;
using StarTours.Application;
using StarTours.Domain;
using StarTours.Infrastructure;
using Xunit;

namespace StarTours.Tests;

public sealed partial class NavigationTests
{
    private static string ProductSignature(Universe universe) => JsonSerializer.Serialize(universe.Sectors
        .Where(sector => sector.Planet is not null).Select(sector => new { sector.Number, sector.Planet!.Name, sector.Planet.Products }));

    [Theory]
    [InlineData(250)]
    [InlineData(1000)]
    [InlineData(10000)]
    public void Random_planet_products_are_seeded_varied_unique_and_include_a_viable_starter_route(int count)
    {
        var universe = UniverseGenerator.Generate(count, 1992, Now);
        Assert.Equal(UniverseGenerator.Version, universe.GenerationVersion);
        Assert.Equal(ProductSignature(universe), ProductSignature(UniverseGenerator.Generate(count, 1992, Now)));
        Assert.NotEqual(ProductSignature(universe), ProductSignature(UniverseGenerator.Generate(count, 1993, Now)));
        var planets = universe.Sectors.Where(sector => sector.Planet is not null).Select(sector => sector.Planet!).ToArray();
        foreach (var planet in planets)
        {
            Assert.InRange(planet.Products.Length, 1, 10);
            Assert.Equal(planet.Products.Length, planet.Products.Select(product => product.Commodity).Distinct().Count());
            Assert.All(planet.Products, product => Assert.Contains(product.Commodity, MarketRules.Commodities));
            var markets = MarketRules.Create(planet, Now);
            Assert.Equal(planet.Products.Length, markets.Count);
            Assert.All(planet.Products, product => Assert.Equal(product.SellsToPlayer, markets[product.Commodity].SellsToPlayer));
        }
        Assert.True(planets.Select(p => p.Products.Length).Distinct().Count() > 2);
        foreach (var commodity in CommodityCatalog.All)
        {
            Assert.Contains(planets, planet => planet.Products.Any(p => p.Commodity == commodity.Id && p.SellsToPlayer));
            Assert.Contains(planets, planet => planet.Products.Any(p => p.Commodity == commodity.Id && !p.SellsToPlayer));
        }
        var terra = universe.GetSector(1).Planet!;
        var neighbor = universe.GetSector(universe.GetSector(1).Neighbors.Min()).Planet!;
        Assert.Contains(terra.Products, product => product.Commodity == "equipment" && product.SellsToPlayer);
        Assert.Contains(terra.Products, product => product.Commodity == "ore" && !product.SellsToPlayer);
        Assert.Contains(neighbor.Products, product => product.Commodity == "ore" && product.SellsToPlayer);
        Assert.Contains(neighbor.Products, product => product.Commodity == "equipment" && !product.SellsToPlayer);
    }

    [Fact]
    public async Task Generated_products_persist_for_unvisited_planets_and_unsupported_goods_cannot_be_traded()
    {
        var clock = new FixedClock(Now);
        string signature; int sector; Planet planet;
        using (var store = Store())
        {
            signature = await store.Read(game => ProductSignature(game.Universe));
            (sector, planet) = await store.Read(game =>
            {
                var selected = game.Universe.Sectors.First(item => item.Number > 1 && item.Planet is not null && item.Planet.Products.Length < 10);
                return (selected.Number, selected.Planet!);
            });
            // Move the fixture to a non-starter planet without changing its saved configuration.
            await store.Update(game => { game.Player.Sector = sector; game.Player.Landed = true;
                game.Player.Discovered.Add(sector); game.Markets.Clear(); return 0; });
        }
        using var reopened = new SqliteGameStore(Database, 1000, 9876, clock);
        Assert.Equal(signature, await reopened.Read(game => ProductSignature(game.Universe)));
        var navigation = new NavigationService(reopened, clock); var state = await navigation.State(default);
        Assert.Equal(planet.Products.Length, state.Markets.Length);
        var product = planet.Products[0]; var market = state.Markets.Single(m => m.Commodity == product.Commodity);
        Assert.Equal(product.Commodity, market.Commodity); Assert.Equal(product.SellsToPlayer ? "buy" : "sell", market.Side);
        var trading = new TradingService(reopened, clock, OfferCodec(clock));
        Assert.Equal("wrong_direction", (await Assert.ThrowsAsync<GameRuleException>(() => trading.Quote(
            new(state.GameId, sector, product.Commodity, product.SellsToPlayer ? "sell" : "buy", 1), default))).Code);
        var unsupported = MarketRules.Commodities.First(commodity => planet.Products.All(p => p.Commodity != commodity));
        Assert.Equal("invalid_commodity", (await Assert.ThrowsAsync<GameRuleException>(() => trading.Quote(
            new(state.GameId, sector, unsupported, "buy", 1), default))).Code);
        Assert.Equal("invalid_commodity", (await Assert.ThrowsAsync<GameRuleException>(() => trading.Trade(
            new(state.GameId, Guid.NewGuid(), sector, unsupported, "sell", 1, 1, 0), default))).Code);
        if (!product.SellsToPlayer) await reopened.Update(game => { game.Player.Cargo[product.Commodity] = 1; return 0; });
        var quote = await trading.Quote(new(state.GameId, sector, product.Commodity, market.Side, 1), default);
        await trading.Trade(Accept(quote), default);
        using var anotherPilot = new SqliteGameStore(Database, 250, 0, clock, "other-pilot");
        Assert.Equal(signature, await anotherPilot.Read(game => ProductSignature(game.Universe)));
        using var reloaded = new SqliteGameStore(Database, 250, 0, clock);
        Assert.Equal(market.Stock - 1, (await new NavigationService(reloaded, clock).State(default)).Markets.Single(m => m.Commodity == product.Commodity).Stock);
    }
}
