using StarTours.Application;
using StarTours.Domain;
using Xunit;

namespace StarTours.Tests;

public sealed partial class NavigationTests
{
    private static GameDocument RouteGame(int[][] neighbors, int current, params int[] known) => new()
    {
        Universe = new Universe(Guid.NewGuid(), 1992, 2, Now, neighbors.Select((edges, i) =>
            new Sector(i + 1, $"Sector {i + 1}", edges, null, i * 10, i * 10)).ToArray()),
        Player = new Player { Sector = current, EnergyAt = Now, Discovered = known.ToHashSet() }
    };

    [Fact]
    public void Route_uses_shortest_discovered_path_and_never_uses_an_unknown_shortcut()
    {
        var game = RouteGame([[2, 3], [1, 5], [1, 6], [], [2, 6], [3, 5]], 6, 1, 2, 5, 6);
        var request = new RouteRequest(game.Universe.Id, 1);
        Assert.Equal([6, 5, 2, 1], RoutePlanner.Preview(game, request, Now).Sectors);
        game.Player.Discovered.Add(3);
        Assert.Equal([6, 3, 1], RoutePlanner.Preview(game, request, Now).Sectors);
        Assert.Equal(100, game.Player.Energy);
        Assert.Equal(6, game.Player.Sector);
        Assert.Empty(game.CommandReceipts);
    }

    [Fact]
    public void Route_is_not_limited_by_map_size_and_prices_Hauler_energy_without_mutating_it()
    {
        var neighbors = Enumerable.Range(1, 130).Select(n => new[] { n - 1, n + 1 }.Where(x => x >= 1 && x <= 130).ToArray()).ToArray();
        var game = RouteGame(neighbors, 130, Enumerable.Range(1, 130).ToArray());
        game.Player.HullId = "hauler";
        game.Player.Capacity = 60;
        game.Player.Energy = 1;
        game.Player.Landed = true;
        var route = RoutePlanner.Preview(game, new(game.Universe.Id, 1), Now.AddMinutes(5));
        Assert.Equal(130, route.Sectors.Length);
        Assert.Equal(129, route.JumpCount);
        Assert.Equal(258, route.EnergyCost);
        Assert.Equal(2, route.AvailableEnergy);
        Assert.True(route.RequiresLaunch);
        Assert.Equal(1, game.Player.Energy);
        Assert.True(game.Player.Landed);
        Assert.True(NavigationService.View(game, Now).Map.Truncated);
    }

    [Fact]
    public void Route_rejects_unknown_disconnected_or_old_game_requests_without_revealing_sectors()
    {
        var game = RouteGame([[2], [1, 3], [2]], 3, 1, 3);
        Assert.Equal("no_known_route", Assert.Throws<GameRuleException>(() => RoutePlanner.Preview(game, new(game.Universe.Id, 1), Now)).Code);
        Assert.Equal("unknown_destination", Assert.Throws<GameRuleException>(() => RoutePlanner.Preview(game, new(game.Universe.Id, 2), Now)).Code);
        Assert.Equal("game_changed", Assert.Throws<GameRuleException>(() => RoutePlanner.Preview(game, new(Guid.NewGuid(), 1), Now)).Code);
    }

    [Fact]
    public async Task Already_at_Terra_preview_never_requires_launch_or_consumes_resources()
    {
        using var store = Store();
        var nav = new NavigationService(store, new FixedClock(Now));
        var state = await LandAtStart(nav);
        var route = await nav.Route(new(state.GameId, 1));
        Assert.Equal([1], route.Sectors);
        Assert.Equal(0, route.JumpCount);
        Assert.Equal(0, route.EnergyCost);
        Assert.False(route.RequiresLaunch);
        Assert.True((await nav.State(default)).Landed);
        Assert.Equal(100, (await nav.State(default)).Energy);
    }

    [Fact]
    public async Task Return_uses_normal_launch_and_jumps_and_preserves_cargo_and_credits()
    {
        using var store = Store();
        var nav = new NavigationService(store, new FixedClock(Now));
        var state = await nav.State(default);
        var neighbor = state.Sector.Neighbors.Min();
        await nav.Jump(new(state.GameId, Guid.NewGuid(), neighbor), default);
        await nav.Land(new(state.GameId, Guid.NewGuid(), neighbor), default);
        await store.Update(game => { game.Player.Cargo["ore"] = 8; return 0; });
        var route = await nav.Route(new(state.GameId, 1));
        Assert.True(route.RequiresLaunch);
        Assert.Equal(1, route.EnergyCost);
        var step = new RouteStepRequest(state.GameId, Guid.NewGuid(), neighbor, 1, "courier");
        Assert.Equal("ship_landed", (await Assert.ThrowsAsync<GameRuleException>(() => nav.RouteStep(step))).Code);
        await nav.Launch(new(state.GameId, Guid.NewGuid(), neighbor), default);
        var arrived = await nav.RouteStep(step);
        await nav.RouteStep(step);
        Assert.Equal(1, arrived.Sector.Number);
        Assert.False(arrived.Landed);
        Assert.Equal(98, arrived.Energy);
        Assert.Equal(8, arrived.UsedHolds);
        Assert.Equal(10_000, arrived.Credits);
        Assert.Equal(98, (await nav.State(default)).Energy);
        Assert.Equal("Terra", (await nav.Land(new(state.GameId, Guid.NewGuid(), 1), default)).Sector.Planet?.Name);
    }

    [Fact]
    public async Task Route_step_checks_origin_hull_discovery_and_fingerprinted_retries()
    {
        using var store = Store();
        var nav = new NavigationService(store, new FixedClock(Now));
        var state = await nav.State(default);
        var neighbor = state.Sector.Neighbors.Min();
        var step = new RouteStepRequest(state.GameId, Guid.NewGuid(), 1, neighbor, "courier");
        Assert.Equal("unknown_destination", (await Assert.ThrowsAsync<GameRuleException>(() => nav.RouteStep(step))).Code);
        await nav.Jump(new(state.GameId, Guid.NewGuid(), neighbor), default);
        step = step with { Origin = neighbor, Destination = 1 };
        Assert.Equal("route_changed", (await Assert.ThrowsAsync<GameRuleException>(() => nav.RouteStep(step with { Origin = 1 }))).Code);
        Assert.Equal("route_changed", (await Assert.ThrowsAsync<GameRuleException>(() => nav.RouteStep(step with { HullId = "hauler" }))).Code);
        await nav.RouteStep(step);
        Assert.Equal("request_reused", (await Assert.ThrowsAsync<GameRuleException>(() => nav.RouteStep(step with { Origin = 1 }))).Code);
        Assert.Equal("request_reused", (await Assert.ThrowsAsync<GameRuleException>(() => nav.Jump(new(state.GameId, step.RequestId, 1), default))).Code);
        await store.Reset(new(state.GameId, 250, "RESET"), Now);
        Assert.Equal("game_changed", (await Assert.ThrowsAsync<GameRuleException>(() => nav.RouteStep(step))).Code);
    }

    [Fact]
    public async Task Route_steps_stop_at_energy_limit_without_charging_future_jumps()
    {
        using var store = Store();
        var nav = new NavigationService(store, new FixedClock(Now));
        var state = await nav.State(default);
        var path = await store.Read(game => game.Universe.GetSector(1).Neighbors.SelectMany(a =>
            game.Universe.GetSector(a).Neighbors.Where(b => b != 1).Select(b => (A: a, B: b))).First());
        await store.Update(game =>
        {
            game.Player.Sector = path.B;
            game.Player.Discovered.UnionWith([path.A, path.B]);
            game.Player.HullId = "hauler";
            game.Player.Capacity = 60;
            game.Player.Energy = 2;
            return 0;
        });
        var first = await nav.RouteStep(new(state.GameId, Guid.NewGuid(), path.B, path.A, "hauler"));
        Assert.Equal(0, first.Energy);
        Assert.Equal("no_energy", (await Assert.ThrowsAsync<GameRuleException>(() => nav.RouteStep(new(state.GameId, Guid.NewGuid(), path.A, 1, "hauler")))).Code);
        Assert.Equal(path.A, (await nav.State(default)).Sector.Number);
        Assert.Equal(0, (await nav.State(default)).Energy);
    }
}
