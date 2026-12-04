using StarTours.Domain;
using Xunit;

namespace StarTours.Tests;

public sealed partial class NavigationTests
{
    [Theory]
    [InlineData(250)]
    [InlineData(1_000)]
    [InlineData(10_000)]
    public void First_two_full_Courier_rounds_fund_five_extra_holds_without_recovery(int sectors)
    {
        foreach (var seed in new[] { 0, 1, -1, 24, 42, 1992, 2026, int.MinValue, int.MaxValue })
        {
            var world = UniverseGenerator.Generate(sectors, seed, Now);
            var player = new Player { EnergyAt = Now };
            var markets = StarterMarkets(world);
            var start = player.Credits;
            var first = BalanceRound(world, player, markets, 20);
            var second = BalanceRound(world, player, markets, 20);
            Assert.True(first > second && second > 0, "A repeated route should show depletion while remaining profitable initially.");
            Assert.True(player.Credits - start >= ShipCatalog.Get("courier").HoldPrice * 5,
                "The first cargo expansion should be earnable with two full starter rounds, beyond the initial bank.");
            Assert.Empty(player.Cargo);
            Assert.Equal(96, player.Energy);
        }
    }

    [Theory]
    [InlineData("courier")]
    [InlineData("hauler")]
    [InlineData("pathfinder")]
    public void Every_hull_can_complete_a_profitable_fresh_starter_round_with_its_starting_load(string hullId)
    {
        var world = UniverseGenerator.Generate(250, 1992, Now);
        var hull = ShipCatalog.Get(hullId);
        var player = new Player { HullId = hullId, Capacity = hull.StartingHolds, EnergyAt = Now };
        var profit = BalanceRound(world, player, StarterMarkets(world), player.Capacity);
        Assert.True(profit > 0);
        Assert.Empty(player.Cargo);
        Assert.Equal(100 - hull.JumpEnergy * 2, player.Energy);
    }

    [Fact]
    public void Shared_route_depletion_reduces_returns_and_waiting_restores_the_fresh_opening_prices()
    {
        var world = UniverseGenerator.Generate(250, 1992, Now);
        var markets = StarterMarkets(world);
        var player = new Player { EnergyAt = Now };
        var first = BalanceRound(world, player, markets, 20);
        long last = first;
        // Ten full loads consume all 200 units of shared supply and demand at the same timestamp.
        for (var round = 1; round < 10; round++) last = BalanceRound(world, player, markets, 20);
        Assert.True(last < 0, "Overused markets should encourage scouting or waiting instead of unlimited profitable loops.");
        Assert.All(markets.Where(item => item.Key.Product is "equipment" or "ore"), item => Assert.Equal(0, item.Value.Stock));
        Assert.All(markets.Where(item => item.Key.Product == "provisions"), item => Assert.Equal(item.Value.Capacity, item.Value.Stock));
        foreach (var key in markets.Keys.ToArray()) markets[key] = markets[key].At(Now.AddMinutes(200));
        Assert.All(markets.Values, market => Assert.Equal(market.Capacity, market.Stock));
        var nextPilot = new Player { EnergyAt = Now.AddMinutes(200) };
        Assert.Equal(first, BalanceRound(world, nextPilot, markets, 20, Now.AddMinutes(200)));
    }

    private static Dictionary<(int Sector, string Product), Market> StarterMarkets(Universe world)
    {
        var markets = new Dictionary<(int, string), Market>();
        foreach (var sector in new[] { 1, world.GetSector(1).Neighbors.Min() })
            foreach (var (product, market) in MarketRules.Create(world.GetSector(sector).Planet!, Now))
                markets[(sector, product)] = market;
        return markets;
    }

    private static long BalanceRound(Universe world, Player player, Dictionary<(int Sector, string Product), Market> markets, int quantity, DateTimeOffset? at = null)
    {
        var now = at ?? Now;
        var start = player.Credits;
        void Trade(string commodity, string side)
        {
            var key = (player.Sector, commodity);
            markets[key] = MarketRules.Execute(player, world, markets[key].At(now), side, quantity);
        }
        if (!player.Landed) player.Land(world, now);
        Trade("equipment", "buy");
        player.Launch(world, now); player.Jump(world, world.GetSector(1).Neighbors.Min(), now); player.Land(world, now);
        Trade("equipment", "sell"); Trade("ore", "buy");
        player.Launch(world, now); player.Jump(world, 1, now); player.Land(world, now);
        Trade("ore", "sell");
        return player.Credits - start;
    }
}
