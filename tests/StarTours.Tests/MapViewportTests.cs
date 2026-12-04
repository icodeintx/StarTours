using StarTours.Application;
using StarTours.Domain;
using Xunit;

namespace StarTours.Tests;

public sealed partial class NavigationTests
{
    [Theory]
    [InlineData(250)]
    [InlineData(1_000)]
    [InlineData(10_000)]
    public void Map_windows_are_bounded_and_reach_beyond_the_initial_neighborhood(int size)
    {
        var game = GameDocument.Create(size, 1992, Now);
        game.Player.Discovered.UnionWith(Enumerable.Range(1, size));
        var initial = NavigationService.View(game, Now).Map;
        Assert.Equal(80, initial.Sectors.Length);
        var full = MapViewport.View(game, new(game.Universe.Id, 500, 500, 1_000, 1_000));
        Assert.Equal(MapViewport.Limit, full.Map.Sectors.Length);
        Assert.True(full.Map.Truncated);
        var remote = game.Universe.Sectors.First(s => initial.Sectors.All(n => n.Number != s.Number));
        var window = MapViewport.View(game, new(game.Universe.Id, remote.X, remote.Y, 1, 1));
        Assert.Contains(window.Map.Sectors, s => s.Number == remote.Number);
        Assert.False(window.Map.Truncated);
        Assert.All(full.Map.Sectors, s => Assert.Null(s.Planet));
        var visible = full.Map.Sectors.Select(s => s.Number).ToHashSet();
        Assert.All(full.Map.Connections, e => { Assert.Contains(e.From, visible); Assert.Contains(e.To, visible); });
    }

    [Fact]
    public void Map_windows_reveal_only_personal_discoveries_and_frontier_without_planets()
    {
        var game = GameDocument.Create(250, 1992, Now);
        var known = game.Universe.GetSector(1).Neighbors.Append(1).ToHashSet();
        var view = MapViewport.View(game, new(game.Universe.Id, 500, 500, 2_000, 2_000));
        Assert.Equal(known.Order(), view.Map.Sectors.Select(s => s.Number).Order());
        Assert.All(view.Map.Sectors, s =>
        {
            Assert.Null(s.Planet);
            Assert.Equal(s.Number == 1, s.Visited);
            Assert.Equal(s.Number == 1, s.Current);
            if (!s.Visited) Assert.Null(s.Name);
        });
        Assert.All(view.Map.Connections, e => Assert.True(e.From == 1 || e.To == 1));
        var hidden = game.Universe.Sectors.First(s => !known.Contains(s.Number));
        var remoteView = MapViewport.View(game, new(game.Universe.Id, hidden.X, hidden.Y, .01, .01));
        Assert.DoesNotContain(remoteView.Map.Sectors, s => s.Number == hidden.Number);
        Assert.Equal(known.Order(), remoteView.Map.Sectors.Select(s => s.Number).Order());
    }

    [Theory]
    [InlineData(250)]
    [InlineData(10_000)]
    public void Zoomed_and_distant_windows_always_keep_the_current_jump_network_within_the_node_budget(int size)
    {
        var game = GameDocument.Create(size, 1992, Now);
        game.Player.Sector = 59;
        game.Player.Discovered.UnionWith(Enumerable.Range(1, size));
        var ship = game.Universe.GetSector(59);
        MapWindow[] windows = [new(game.Universe.Id, ship.X, ship.Y, .01, .01),
            new(game.Universe.Id, 50_000, 50_000, 1, 1), new(game.Universe.Id, 500, 500, 2_000, 2_000)];
        foreach (var window in windows)
        {
            var map = MapViewport.View(game, window).Map;
            Assert.InRange(map.Sectors.Length, ship.Neighbors.Length + 1, MapViewport.Limit);
            Assert.Single(map.Sectors, n => n.Current && n.Number == 59);
            foreach (var neighbor in ship.Neighbors)
            {
                Assert.Contains(map.Sectors, n => n.Number == neighbor);
                Assert.Contains(new MapEdge(Math.Min(59, neighbor), Math.Max(59, neighbor)), map.Connections);
            }
        }
    }

    [Fact]
    public void Map_windows_reject_stale_games_and_invalid_coordinates()
    {
        var game = GameDocument.Create(250, 1992, Now);
        var valid = new MapWindow(game.Universe.Id, 500, 500, 1_000, 1_000);
        Assert.Equal("game_changed", Assert.Throws<GameRuleException>(() => MapViewport.View(game, valid with { GameId = Guid.NewGuid() })).Code);
        MapWindow[] invalid = [valid with { X = double.NaN }, valid with { Y = double.PositiveInfinity },
            valid with { Width = 0 }, valid with { Height = -1 }, valid with { Width = double.NaN }, valid with { X = 100_001 }];
        foreach (var window in invalid)
            Assert.Equal("invalid_map_window", Assert.Throws<GameRuleException>(() => MapViewport.View(game, window)).Code);
    }

    [Fact]
    public async Task Map_endpoint_service_reads_saved_discoveries_and_rejects_reset_context()
    {
        using var store = Store();
        var navigation = new NavigationService(store, new FixedClock(Now));
        var state = await navigation.State(default);
        await navigation.Jump(new(state.GameId, Guid.NewGuid(), state.Sector.Neighbors[0]), default);
        var window = new MapWindow(state.GameId, 500, 500, 2_000, 2_000);
        var map = await navigation.MapWindow(window);
        Assert.Equal(2, map.Map.Sectors.Count(s => s.Visited));
        await store.Reset(new(state.GameId, 250, "RESET"), Now);
        Assert.Equal("game_changed", (await Assert.ThrowsAsync<GameRuleException>(() => navigation.MapWindow(window))).Code);
    }
}
