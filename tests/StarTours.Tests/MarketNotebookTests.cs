using StarTours.Application;
using StarTours.Domain;
using StarTours.Infrastructure;
using Xunit;

namespace StarTours.Tests;

public sealed partial class NavigationTests
{
    [Fact]
    public async Task Notebook_records_only_personally_observed_markets_and_pages_without_duplicates()
    {
        using var store = Store();
        var navigation = new NavigationService(store, new FixedClock(Now));
        var state = await navigation.State(default);
        Assert.Empty((await store.MarketNotes(state.GameId, "equipment")).Notes);
        await navigation.Land(new(state.GameId, Guid.NewGuid(), 1), default);
        var first = await store.MarketNotes(state.GameId, "equipment");
        Assert.Equal(1, Assert.Single(first.Notes).Sector);
        using var stranger = new SqliteGameStore(Database, 250, 0, new FixedClock(Now), "stranger");
        Assert.Empty((await stranger.MarketNotes(state.GameId, "equipment")).Notes);
        var neighbor = state.Sector.Neighbors.Min();
        await navigation.Launch(new(state.GameId, Guid.NewGuid(), 1), default);
        await navigation.Jump(new(state.GameId, Guid.NewGuid(), neighbor), default);
        await navigation.Land(new(state.GameId, Guid.NewGuid(), neighbor), default);
        var page1 = await store.MarketNotes(state.GameId, "equipment", limit: 1);
        Assert.Equal(1, Assert.Single(page1.Notes).Sector);
        Assert.Equal(1, page1.NextAfterSector);
        var page2 = await store.MarketNotes(state.GameId, "equipment", afterSector: page1.NextAfterSector!.Value, limit: 1);
        Assert.Equal(neighbor, Assert.Single(page2.Notes).Sector);
        Assert.Null(page2.NextAfterSector);
        Assert.Equal("buy", page1.Notes[0].Side); Assert.Equal("sell", page2.Notes[0].Side);
        using var reopened = Store();
        Assert.Equal(2, (await reopened.MarketNotes(state.GameId, "equipment")).Notes.Length);
    }

    [Fact]
    public async Task Notebook_is_a_dated_snapshot_not_a_live_feed_of_another_pilots_trades()
    {
        var clock = new AdvancingClock(Now);
        using var store = new SqliteGameStore(Database, 250, 1992, clock);
        var state = await LandAtStart(new NavigationService(store, clock));
        var recorded = Assert.Single((await store.MarketNotes(state.GameId, "equipment")).Notes);
        clock.Now = Now.AddSeconds(20);
        using var other = new SqliteGameStore(Database, 250, 1992, clock, "other");
        await LandAtStart(new NavigationService(other, clock));
        var trading = new TradingService(other, clock, OfferCodec(clock));
        var quote = await trading.Quote(new(state.GameId, 1, "equipment", "buy", 20), default);
        await trading.Trade(Accept(quote), default);
        Assert.Equal(recorded, Assert.Single((await store.MarketNotes(state.GameId, "equipment")).Notes));
        var otherNote = Assert.Single((await other.MarketNotes(state.GameId, "equipment")).Notes);
        Assert.Equal(recorded.Stock - 20, otherNote.Stock);
        Assert.Equal(clock.Now, otherNote.RecordedAt);
        await store.Update(game => 0);
        Assert.Equal(otherNote, Assert.Single((await store.MarketNotes(state.GameId, "equipment")).Notes));
    }

    [Fact]
    public async Task Notebook_rejects_old_universes_invalid_pages_and_unsupported_goods()
    {
        using var store = Store();
        var state = await LandAtStart(new NavigationService(store, new FixedClock(Now)));
        Assert.Equal("invalid_page", (await Assert.ThrowsAsync<GameRuleException>(() => store.MarketNotes(state.GameId, "ore", -1))).Code);
        Assert.Equal("invalid_page", (await Assert.ThrowsAsync<GameRuleException>(() => store.MarketNotes(state.GameId, "ore", limit: 101))).Code);
        Assert.Equal("invalid_commodity", (await Assert.ThrowsAsync<GameRuleException>(() => store.MarketNotes(state.GameId, "unknown"))).Code);
        var reset = await store.Reset(new(state.GameId, 250, "RESET"), Now);
        Assert.Equal("game_changed", (await Assert.ThrowsAsync<GameRuleException>(() => store.MarketNotes(state.GameId, "ore"))).Code);
        Assert.Empty((await store.MarketNotes(reset.GameId, "equipment")).Notes);
    }
}
