using StarTours.Application;
using StarTours.Domain;
using Xunit;

namespace StarTours.Tests;

public sealed partial class NavigationTests
{
    private static ShipyardRequest Order(ShipyardQuote quote, Guid? id = null) => new(quote.GameId,
        id ?? Guid.NewGuid(), quote.Action, quote.HullId, quote.Quantity, quote.ExpectedHull, quote.ExpectedCapacity, quote.ExpectedTotal);

    [Fact]
    public async Task Upgrade_preview_is_free_and_concurrent_retries_charge_once_and_survive_restart()
    {
        using var store = Store();
        var clock = new FixedClock(Now);
        var nav = new NavigationService(store, clock);
        var state = await LandAtStart(nav);
        var yard = new ShipyardService(store, clock);
        var quote = await yard.Quote(new(state.GameId, "upgrade", "courier", 5));
        Assert.Equal(1250, quote.ExpectedTotal);
        Assert.Equal(25, quote.ResultingCapacity);
        Assert.Equal(10_000, (await nav.State(default)).Credits);
        Assert.Equal(20, (await nav.State(default)).Capacity);
        var order = Order(quote);
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => yard.Buy(order)));
        using var reopened = Store();
        var after = await new NavigationService(reopened, clock).State(default);
        Assert.Equal(8750, after.Credits);
        Assert.Equal(25, after.Capacity);
        Assert.Single(after.Events, e => e.Message.StartsWith("Terra shipyard:", StringComparison.Ordinal));
        await new ShipyardService(reopened, clock).Buy(order);
        Assert.Equal(8750, (await nav.State(default)).Credits);
        Assert.Equal("request_reused", (await Assert.ThrowsAsync<GameRuleException>(() => yard.Buy(order with { Quantity = 6 }))).Code);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(21)]
    [InlineData(int.MaxValue)]
    public async Task Upgrade_rejects_invalid_quantities_without_changing_credits(int quantity)
    {
        using var store = Store();
        var clock = new FixedClock(Now);
        var nav = new NavigationService(store, clock);
        var state = await LandAtStart(nav);
        Assert.Equal("invalid_upgrade", (await Assert.ThrowsAsync<GameRuleException>(() =>
            new ShipyardService(store, clock).Quote(new(state.GameId, "upgrade", "courier", quantity)))).Code);
        Assert.Equal(10_000, (await nav.State(default)).Credits);
    }

    [Fact]
    public async Task Shipyard_requires_Terra_landing_and_current_game()
    {
        using var store = Store();
        var clock = new FixedClock(Now);
        var nav = new NavigationService(store, clock);
        var state = await nav.State(default);
        var yard = new ShipyardService(store, clock);
        var request = new ShipyardQuoteRequest(state.GameId, "upgrade", "courier", 1);
        Assert.False(state.Shipyard.Available);
        Assert.Equal("shipyard_required", (await Assert.ThrowsAsync<GameRuleException>(() => yard.Quote(request))).Code);
        state = await LandAtStart(nav);
        Assert.True(state.Shipyard.Available);
        var order = Order(await yard.Quote(request));
        await nav.Launch(new(state.GameId, Guid.NewGuid(), 1), default);
        Assert.Equal("shipyard_required", (await Assert.ThrowsAsync<GameRuleException>(() => yard.Buy(order))).Code);
        await nav.Jump(new(state.GameId, Guid.NewGuid(), state.Sector.Neighbors.Min()), default);
        await nav.Land(new(state.GameId, Guid.NewGuid(), state.Sector.Neighbors.Min()), default);
        Assert.Equal("shipyard_required", (await Assert.ThrowsAsync<GameRuleException>(() => yard.Quote(request))).Code);
        await store.Reset(new(state.GameId, 250, "RESET"), Now);
        Assert.Equal("game_changed", (await Assert.ThrowsAsync<GameRuleException>(() => yard.Buy(order))).Code);
    }

    [Fact]
    public async Task Purchases_preserve_cargo_persist_hull_and_refuse_unsafe_downsizing()
    {
        using var store = Store();
        var clock = new FixedClock(Now);
        var nav = new NavigationService(store, clock);
        var state = await LandAtStart(nav);
        await store.Update(game => { game.Player.Credits = 50_000; game.Player.Cargo["ore"] = 18; return 0; });
        var yard = new ShipyardService(store, clock);
        var hauler = Order(await yard.Quote(new(state.GameId, "purchase", "hauler", 1)));
        state = await yard.Buy(hauler);
        Assert.Equal("hauler", state.Ship.HullId);
        Assert.Equal(60, state.Capacity);
        Assert.Equal(30_000, state.Credits);
        Assert.Equal(18, state.UsedHolds);
        using var reopened = Store();
        Assert.Equal("hauler", (await new NavigationService(reopened, clock).State(default)).Ship.HullId);
        var smaller = Order(await yard.Quote(new(state.GameId, "purchase", "courier", 1)));
        await store.Update(game => { game.Player.Cargo["ore"] = 21; return 0; });
        Assert.Equal("cargo_would_not_fit", (await Assert.ThrowsAsync<GameRuleException>(() => yard.Buy(smaller))).Code);
        Assert.Equal(30_000, (await nav.State(default)).Credits);
        Assert.Equal("hauler", (await nav.State(default)).Ship.HullId);
        await store.Update(game => { game.Player.Cargo["ore"] = 20; return 0; });
        state = await yard.Buy(smaller);
        Assert.Equal(20, state.UsedHolds);
        Assert.Equal(20, state.Capacity);
        Assert.Equal(27_500, state.Credits);
        // A delayed replay of the original purchase cannot buy another Hauler.
        Assert.Equal("courier", (await yard.Buy(hauler)).Ship.HullId);
    }

    [Fact]
    public async Task Stale_preview_price_funds_and_request_ID_are_validated_at_commit()
    {
        using var store = Store();
        var clock = new FixedClock(Now);
        var nav = new NavigationService(store, clock);
        var state = await LandAtStart(nav);
        var yard = new ShipyardService(store, clock);
        var order = Order(await yard.Quote(new(state.GameId, "upgrade", "courier", 5)));
        Assert.Equal("price_changed", (await Assert.ThrowsAsync<GameRuleException>(() => yard.Buy(order with { ExpectedTotal = 1 }))).Code);
        Assert.Equal("invalid_request", (await Assert.ThrowsAsync<GameRuleException>(() => yard.Buy(order with { RequestId = Guid.Empty }))).Code);
        await store.Update(game => { game.Player.Credits = 100; return 0; });
        Assert.Equal("insufficient_credits", (await Assert.ThrowsAsync<GameRuleException>(() => yard.Buy(order))).Code);
        await store.Update(game => { game.Player.Credits = 10_000; return 0; });
        await yard.Buy(order);
        Assert.Equal("ship_changed", (await Assert.ThrowsAsync<GameRuleException>(() => yard.Buy(order with { RequestId = Guid.NewGuid() }))).Code);
        Assert.Equal("request_reused", (await Assert.ThrowsAsync<GameRuleException>(() =>
            nav.Launch(new(state.GameId, order.RequestId, 1), default))).Code);
    }

    [Fact]
    public async Task Concurrent_different_upgrades_do_not_charge_for_a_stale_capacity()
    {
        using var store = Store();
        var clock = new FixedClock(Now);
        var state = await LandAtStart(new NavigationService(store, clock));
        var yard = new ShipyardService(store, clock);
        var quote = await yard.Quote(new(state.GameId, "upgrade", "courier", 20));
        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(async _ =>
        {
            try { await yard.Buy(Order(quote)); return "ok"; }
            catch (GameRuleException error) { return error.Code; }
        }));
        Assert.Contains("ok", results);
        Assert.Contains("ship_changed", results);
        Assert.Equal(5000, (await new NavigationService(store, clock).State(default)).Credits);
    }

    [Theory]
    [InlineData("courier", 1, 5)]
    [InlineData("hauler", 2, 5)]
    [InlineData("pathfinder", 1, 3)]
    public void Hull_travel_cost_and_recovery_are_used_in_commands_and_views(string hull, int cost, int recovery)
    {
        var game = GameDocument.Create(250, 1992, Now);
        game.Player.HullId = hull;
        game.Player.Jump(game.Universe, game.Universe.GetSector(1).Neighbors[0], Now);
        Assert.Equal(100 - cost, game.Player.Energy);
        var view = NavigationService.View(game, Now.AddMinutes(recovery));
        Assert.Equal(Math.Min(100, 101 - cost), view.Energy);
        Assert.Equal(100 - cost, game.Player.Energy);
        game.Player.Energy = cost - 1;
        Assert.Equal("no_energy", Assert.Throws<GameRuleException>(() => game.Player.Jump(game.Universe, 1, Now)).Code);
    }

    [Fact]
    public async Task Hull_change_settles_old_energy_rate_and_reset_restores_starter_ship()
    {
        using var store = Store();
        var clock = new AdvancingClock(Now);
        var nav = new NavigationService(store, clock);
        var state = await LandAtStart(nav);
        await store.Update(game => { game.Player.Credits = 30_000; game.Player.Energy = 50; return 0; });
        clock.Now = Now.AddMinutes(14);
        var yard = new ShipyardService(store, clock);
        state = await yard.Buy(Order(await yard.Quote(new(state.GameId, "purchase", "pathfinder", 1))));
        Assert.Equal(52, state.Energy);
        Assert.Equal(clock.Now.AddMinutes(3), state.NextEnergyAt);
        state = await store.Reset(new(state.GameId, 250, "RESET"), clock.Now);
        Assert.Equal("courier", state.Ship.HullId);
        Assert.Equal(20, state.Capacity);
        Assert.Equal(10_000, state.Credits);
    }
}
