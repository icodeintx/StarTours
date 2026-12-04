using StarTours.Application;
using StarTours.Domain;
using Xunit;

namespace StarTours.Tests;

public sealed partial class NavigationTests
{
    [Fact]
    public async Task Guide_sells_the_actual_load_and_partial_sales_do_not_skip_remaining_cargo()
    {
        using var store = Store();
        var clock = new FixedClock(Now);
        var nav = new NavigationService(store, clock);
        var trading = new TradingService(store, clock, OfferCodec(clock));
        var state = await LandAtStart(nav);
        var neighbor = state.Sector.Neighbors.Min();
        async Task<GameView> Trade(string product, string side, int quantity)
        {
            var current = await nav.State(default);
            var quote = await trading.Quote(new(current.GameId, current.Sector.Number, product, side, quantity), default);
            return await trading.Trade(Accept(quote), default);
        }
        await Trade("equipment", "buy", 20);
        await nav.Launch(new(state.GameId, Guid.NewGuid(), 1), default);
        await nav.Jump(new(state.GameId, Guid.NewGuid(), neighbor), default);
        state = await nav.Land(new(state.GameId, Guid.NewGuid(), neighbor), default);
        Assert.Equal(20, state.Tutorial.Trade!.Quantity);
        state = await Trade("equipment", "sell", 5);
        Assert.False(state.Tutorial.Steps[2].Complete);
        Assert.Equal(15, state.Tutorial.Trade!.Quantity);
        using (var reopened = Store())
            Assert.Equal(15, (await new NavigationService(reopened, clock).State(default)).Tutorial.Trade!.Quantity);
        state = await Trade("equipment", "sell", 15);
        Assert.True(state.Tutorial.Steps[2].Complete);
        Assert.Empty(state.Cargo);
        Assert.Equal("ore", state.Tutorial.Trade!.Commodity);
        Assert.Equal(5, state.Tutorial.Trade.Quantity);
        await Trade("ore", "buy", 20);
        await nav.Launch(new(state.GameId, Guid.NewGuid(), neighbor), default);
        await nav.Jump(new(state.GameId, Guid.NewGuid(), 1), default);
        state = await nav.Land(new(state.GameId, Guid.NewGuid(), 1), default);
        Assert.Equal(20, state.Tutorial.Trade!.Quantity);
        state = await Trade("ore", "sell", 5);
        Assert.False(state.Tutorial.Steps[4].Complete);
        Assert.Equal(15, state.Tutorial.Trade!.Quantity);
        state = await Trade("ore", "sell", 15);
        Assert.True(state.Tutorial.Steps[4].Complete);
        Assert.Null(state.Tutorial.Trade);
        Assert.Empty(state.Cargo);
    }

    [Theory]
    [InlineData("equipment", 3)]
    [InlineData("ore", 15)]
    public void Guide_sale_quantity_respects_shared_demand_and_waits_when_demand_is_empty(string commodity, int flags)
    {
        var game = GameDocument.Create(250, 1992, Now);
        game.Player.Sector = commodity == "ore" ? 1 : game.Universe.GetSector(1).Neighbors.Min();
        game.Player.Landed = true;
        game.Player.TutorialFlags = flags;
        game.Player.Cargo[commodity] = 20;
        game.Markets = MarketRules.Create(game.Universe.GetSector(game.Player.Sector).Planet!, Now);
        game.Markets[commodity] = game.Markets[commodity] with { Stock = 3 };
        Assert.Equal(3, ProgressionRules.Tutorial(game, Now).Trade!.Quantity);
        game.Markets[commodity] = game.Markets[commodity] with { Stock = 0 };
        var tutorial = ProgressionRules.Tutorial(game, Now);
        Assert.Null(tutorial.Trade);
        Assert.Contains("wait for demand", tutorial.Instruction);
        Assert.Equal(flags, game.Player.TutorialFlags);
        Assert.Equal(20, game.Player.Cargo[commodity]);
    }

    [Fact]
    public async Task Tutorial_tracks_confirmed_route_and_shipyard_purchase_across_restarts()
    {
        using var store = Store();
        var clock = new FixedClock(Now);
        var nav = new NavigationService(store, clock);
        var trading = new TradingService(store, clock, OfferCodec(clock));
        var state = await nav.State(default);
        Assert.All(state.Tutorial.Steps, step => Assert.False(step.Complete));
        Assert.Null(state.Tutorial.Trade);
        state = await LandAtStart(nav);
        Assert.Single(state.Tutorial.Steps, step => step.Complete);
        var neighbor = state.Sector.Neighbors.Min();
        async Task<GameView> GuidedTrade()
        {
            state = await nav.State(default);
            var suggested = Assert.IsType<TutorialTrade>(state.Tutorial.Trade);
            var quote = await trading.Quote(new(state.GameId, state.Sector.Number, suggested.Commodity, suggested.Side, suggested.Quantity), default);
            Assert.Equal(suggested.EstimatedTotal, quote.Total);
            Assert.Equal(state.Tutorial.Steps.Count(s => s.Complete), (await nav.State(default)).Tutorial.Steps.Count(s => s.Complete));
            var request = Accept(quote);
            var result = await trading.Trade(request, default);
            await trading.Trade(request, default);
            return result;
        }
        await GuidedTrade();
        using (var reopened = Store())
        {
            var restored = await new NavigationService(reopened, clock).State(default);
            Assert.Equal(2, restored.Tutorial.Steps.Count(s => s.Complete));
        }
        await nav.Launch(new(state.GameId, Guid.NewGuid(), 1), default);
        await nav.Jump(new(state.GameId, Guid.NewGuid(), neighbor), default);
        Assert.Null((await nav.State(default)).Tutorial.Trade);
        await nav.Land(new(state.GameId, Guid.NewGuid(), neighbor), default);
        await GuidedTrade();
        await GuidedTrade();
        await nav.Launch(new(state.GameId, Guid.NewGuid(), neighbor), default);
        await nav.Jump(new(state.GameId, Guid.NewGuid(), 1), default);
        await nav.Land(new(state.GameId, Guid.NewGuid(), 1), default);
        state = await GuidedTrade();
        Assert.Equal(5, state.Tutorial.Steps.Count(s => s.Complete));
        var yard = new ShipyardService(store, clock);
        var quote = await yard.Quote(new(state.GameId, "upgrade", "courier", 1));
        Assert.False((await nav.State(default)).Tutorial.Complete);
        state = await yard.Buy(Order(quote));
        Assert.True(state.Tutorial.Complete);
        Assert.All(state.Tutorial.Steps, step => Assert.True(step.Complete));
        Assert.Null(state.Tutorial.Trade);
    }

    [Fact]
    public async Task Tutorial_preferences_are_idempotent_persist_and_reset_without_affecting_economy()
    {
        using var store = Store();
        var clock = new FixedClock(Now);
        var nav = new NavigationService(store, clock);
        var state = await LandAtStart(nav);
        var progress = new ProgressionService(store, clock);
        await progress.SetTutorial(new(state.GameId, true));
        await progress.SetTutorial(new(state.GameId, true));
        using var reopened = Store();
        var loaded = await new NavigationService(reopened, clock).State(default);
        Assert.True(loaded.Tutorial.Dismissed);
        Assert.Single(loaded.Tutorial.Steps, s => s.Complete);
        Assert.Equal(state.Credits, loaded.Credits);
        Assert.Equal(state.Energy, loaded.Energy);
        Assert.False((await progress.SetTutorial(new(state.GameId, false))).Tutorial.Dismissed);
        var fresh = await store.Reset(new(state.GameId, 250, "RESET"), Now);
        Assert.False(fresh.Tutorial.Dismissed);
        Assert.All(fresh.Tutorial.Steps, step => Assert.False(step.Complete));
        Assert.Equal("game_changed", (await Assert.ThrowsAsync<GameRuleException>(() => progress.SetTutorial(new(state.GameId, true)))).Code);
    }

    [Fact]
    public async Task History_retains_more_than_recent_buffer_and_paginates_stably_when_new_events_arrive()
    {
        using var store = Store();
        var state = await new NavigationService(store, new FixedClock(Now)).State(default);
        await store.Update(game => { for (var i = 1; i <= 135; i++) game.Player.AddEvent(Now, $"History {i}"); return 0; });
        Assert.Equal(100, await store.Read(game => game.Player.Events.Count));
        var page = await store.Events(state.GameId, null, 20);
        Assert.Equal("History 135", page.Items[0].Message);
        Assert.NotNull(page.NextBefore);
        var all = page.Items.ToList();
        await store.Update(game => { game.Player.AddEvent(Now, "Arrived later"); return 0; });
        while (page.NextBefore is { } before)
        {
            page = await store.Events(state.GameId, before, 20);
            all.AddRange(page.Items);
        }
        Assert.Equal(136, all.Count); // The welcome event and 135 original entries.
        Assert.Equal(all.Count, all.Select(e => e.Sequence).Distinct().Count());
        Assert.DoesNotContain(all, e => e.Message == "Arrived later");
        Assert.Equal("Arrived later", (await store.Events(state.GameId, null, 1)).Items[0].Message);
        using var reopened = Store();
        Assert.Equal("Arrived later", (await reopened.Events(state.GameId, null, 1)).Items[0].Message);
        Assert.Empty((await store.Events(state.GameId, 1, 20)).Items);
    }

    [Fact]
    public async Task Failed_commands_and_duplicate_receipts_do_not_append_history()
    {
        using var store = Store();
        var nav = new NavigationService(store, new FixedClock(Now));
        var state = await nav.State(default);
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.Update<int>(game =>
        {
            game.Player.AddEvent(Now, "Must roll back");
            game.Player.TutorialFlags = 63;
            throw new InvalidOperationException("Injected failure");
        }));
        var request = new FlightRequest(state.GameId, Guid.NewGuid(), 1);
        await nav.Land(request, default);
        await nav.Land(request, default);
        var events = await store.Events(state.GameId, null, 100);
        Assert.Equal(2, events.Items.Length);
        Assert.DoesNotContain(events.Items, e => e.Message == "Must roll back");
        Assert.False((await nav.State(default)).Tutorial.Complete);
    }

    [Theory]
    [InlineData(0, 20)]
    [InlineData(-1, 20)]
    [InlineData(1, 0)]
    [InlineData(1, 101)]
    public async Task History_rejects_invalid_cursors_and_page_sizes(long cursor, int limit)
    {
        using var store = Store();
        var state = await new NavigationService(store, new FixedClock(Now)).State(default);
        Assert.Equal("invalid_page", (await Assert.ThrowsAsync<GameRuleException>(() => store.Events(state.GameId, cursor, limit))).Code);
    }

    [Fact]
    public async Task Net_worth_values_assets_consistently_and_upgrades_do_not_create_wealth()
    {
        using var store = Store();
        var nav = new NavigationService(store, new FixedClock(Now));
        var state = await LandAtStart(nav);
        var original = Assert.Single((await store.Standings()).Entries);
        Assert.Equal(12_500m, original.NetWorth);
        var yard = new ShipyardService(store, new FixedClock(Now));
        await yard.Buy(Order(await yard.Quote(new(state.GameId, "upgrade", "courier", 5))));
        var upgraded = Assert.Single((await store.Standings()).Entries);
        Assert.Equal(original.NetWorth, upgraded.NetWorth);
        Assert.Equal(1250, upgraded.UpgradeValue);
        await store.Update(game => { game.Player.Cargo["ore"] = 2; game.Player.Cargo["provisions"] = 3; game.Player.Cargo["equipment"] = 4; return 0; });
        Assert.Equal(355, Assert.Single((await store.Standings()).Entries).CargoValue);
        await nav.Launch(new(state.GameId, Guid.NewGuid(), 1), default);
        var before = await store.Standings();
        await nav.Jump(new(state.GameId, Guid.NewGuid(), state.Sector.Neighbors.Min()), default);
        Assert.Equal(before.Entries, (await store.Standings()).Entries);
        var extreme = new Player { Credits = long.MaxValue };
        Assert.Equal((decimal)long.MaxValue + 2500, ProgressionRules.Value(extreme).NetWorth);
    }

    [Fact]
    public async Task Failed_standings_archive_leaves_the_original_universe_active()
    {
        using var store = Store();
        var nav = new NavigationService(store, new FixedClock(Now));
        var original = await nav.State(default);
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={System.IO.Path.Combine(directory, "game.db")};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TRIGGER fail_standings BEFORE INSERT ON final_standings BEGIN SELECT RAISE(ABORT,'injected archive failure'); END";
            command.ExecuteNonQuery();
        }
        await Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(() => store.Reset(new(original.GameId, 250, "RESET"), Now));
        Assert.Equal(original.GameId, (await nav.State(default)).GameId);
        Assert.False((await store.Standings(original.GameId)).Archived);
        Assert.Single((await store.Events(original.GameId, null, 100)).Items);
    }

    [Fact]
    public async Task Reset_archives_frozen_final_values_and_isolates_new_history()
    {
        using var store = Store();
        var nav = new NavigationService(store, new FixedClock(Now));
        var state = await nav.State(default);
        await store.Update(game => { game.Player.Credits = 18_000; game.Player.Cargo["ore"] = 4; return 0; });
        var final = (await store.Standings()).Entries;
        var fresh = await store.Reset(new(state.GameId, 250, "RESET"), Now.AddDays(1));
        var archive = await store.Standings(state.GameId);
        Assert.True(archive.Archived);
        Assert.Equal(final, archive.Entries);
        Assert.Equal(Now.AddDays(1), archive.ValuedAt);
        Assert.False((await store.Standings()).Archived);
        Assert.Equal(12_500m, Assert.Single((await store.Standings()).Entries).NetWorth);
        Assert.Single((await store.Events(fresh.GameId, null, 20)).Items);
        Assert.Equal("game_changed", (await Assert.ThrowsAsync<GameRuleException>(() => store.Events(state.GameId, null, 20))).Code);
        await Assert.ThrowsAsync<GameRuleException>(() => store.Standings(Guid.NewGuid()));
        await store.Reset(new(fresh.GameId, 250, "RESET"), Now.AddDays(2));
        using var reopened = Store();
        Assert.Equal(final, (await reopened.Standings(state.GameId)).Entries);
    }
}
