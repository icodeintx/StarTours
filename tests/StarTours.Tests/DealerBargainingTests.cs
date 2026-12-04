using Microsoft.Data.Sqlite;
using StarTours.Application;
using StarTours.Domain;
using StarTours.Infrastructure;
using Xunit;

namespace StarTours.Tests;

public sealed partial class NavigationTests
{
    private static async Task<(TradeQuote Quote, CounterofferRequest LastRequest)> RefuseNegotiation(TradingService service, TradeQuote quote)
    {
        CounterofferRequest request = null!;
        for (var round = 0; round < 3; round++)
        {
            request = new(quote.GameId, quote.Sector, quote.OfferToken, quote.Side == "buy" ? 1 : long.MaxValue);
            quote = await service.Counteroffer(request, default);
        }
        return (quote, request);
    }

    [Theory]
    [InlineData("equipment", "buy")]
    [InlineData("ore", "sell")]
    public async Task Two_distinct_refusals_pause_only_bargaining_and_expire_after_five_minutes(string commodity, string side)
    {
        var clock = new AdvancingClock(Now);
        using var store = new SqliteGameStore(Database, 250, 1992, clock);
        var state = await LandAtStart(new NavigationService(store, clock));
        if (side == "sell") await store.Update(game => { game.Player.Cargo["ore"] = 10; return 0; });
        var service = new TradingService(store, clock, OfferCodec(clock));
        var first = await RefuseNegotiation(service, await service.Quote(new(state.GameId, 1, commodity, side, 10), default));
        Assert.True(first.Quote.DealerRefused);
        Assert.Equal(0, first.Quote.RoundsRemaining);
        Assert.Null(first.Quote.BargainingPausedUntil);
        Assert.Contains("final price", first.Quote.NegotiationMessage);
        var replay = await service.Counteroffer(first.LastRequest, default);
        Assert.Equal(first.Quote.Total, replay.Total);
        Assert.Equal(1, await store.Read(game => game.Bargaining[(1, commodity)].Refusals));
        Assert.Equal("final_offer", (await Assert.ThrowsAsync<GameRuleException>(() => service.Counteroffer(
            new(state.GameId, 1, first.Quote.OfferToken, side == "buy" ? 1 : long.MaxValue), default))).Code);
        var second = await RefuseNegotiation(service, await service.Quote(new(state.GameId, 1, commodity, side, 10), default));
        Assert.Equal(Now.AddMinutes(5), second.Quote.BargainingPausedUntil);
        await service.Counteroffer(second.LastRequest, default);
        Assert.Equal(2, await store.Read(game => game.Bargaining[(1, commodity)].Refusals));
        var paused = await service.Quote(new(state.GameId, 1, commodity, side, 10), default);
        Assert.Equal(0, paused.RoundsRemaining);
        Assert.Equal(second.Quote.BargainingPausedUntil, paused.BargainingPausedUntil);
        Assert.Equal("bargaining_paused", (await Assert.ThrowsAsync<GameRuleException>(() => service.Counteroffer(
            new(state.GameId, 1, paused.OfferToken, side == "buy" ? 1 : long.MaxValue), default))).Code);
        var credits = await store.Read(game => game.Player.Credits);
        var settled = await service.Trade(Accept(paused), default);
        Assert.Equal(side == "buy" ? credits - paused.Total : credits + paused.Total, settled.Credits);
        Assert.Equal(2, await store.Read(game => game.Bargaining[(1, commodity)].Refusals));
        clock.Now = Now.AddMinutes(5).AddTicks(-1);
        if (side == "sell") await store.Update(game => { game.Player.Cargo["ore"] = 10; return 0; });
        Assert.Equal(0, (await service.Quote(new(state.GameId, 1, commodity, side, 1), default)).RoundsRemaining);
        clock.Now = Now.AddMinutes(5);
        if (side == "sell") await store.Update(game => { game.Player.Cargo["ore"] = 10; return 0; });
        var fresh = await service.Quote(new(state.GameId, 1, commodity, side, 1), default);
        Assert.Equal(3, fresh.RoundsRemaining);
        Assert.Null(fresh.BargainingPausedUntil);
        Assert.Equal(0, await store.Read(game => game.Bargaining[(1, commodity)].Refusals));
    }

    [Fact]
    public async Task Pauses_survive_reopening_travel_and_new_quotes_but_do_not_affect_other_pilots_products_or_universes()
    {
        var clock = new AdvancingClock(Now);
        using var store = new SqliteGameStore(Database, 250, 1992, clock);
        var state = await LandAtStart(new NavigationService(store, clock));
        var codec = OfferCodec(clock);
        var service = new TradingService(store, clock, codec);
        for (var i = 0; i < 2; i++) await RefuseNegotiation(service, await service.Quote(new(state.GameId, 1, "equipment", "buy", 10), default));
        using var reopened = Store();
        var returning = new TradingService(reopened, clock, codec);
        await reopened.Update(game => { game.Player.Sector = game.Universe.GetSector(1).Neighbors.Min(); game.Markets.Clear(); return 0; });
        var neighbor = await reopened.Read(game => game.Player.Sector);
        await reopened.Update(game => { game.Player.Cargo["equipment"] = 1; return 0; });
        Assert.Equal(3, (await returning.Quote(new(state.GameId, neighbor, "equipment", "sell", 1), default)).RoundsRemaining);
        await reopened.Update(game => { game.Player.Sector = 1; game.Markets.Clear(); game.Player.Cargo["ore"] = 1; return 0; });
        Assert.Equal(3, (await returning.Quote(new(state.GameId, 1, "ore", "sell", 1), default)).RoundsRemaining);
        Assert.Equal(0, (await returning.Quote(new(state.GameId, 1, "equipment", "buy", 1), default)).RoundsRemaining);
        using var other = new SqliteGameStore(Database, 250, 1992, clock, "other");
        await LandAtStart(new NavigationService(other, clock));
        Assert.Equal(3, (await new TradingService(other, clock, codec).Quote(new(state.GameId, 1, "equipment", "buy", 1), default)).RoundsRemaining);
        var reset = await store.Reset(new(state.GameId, 250, "RESET"), Now);
        await LandAtStart(new NavigationService(store, clock));
        Assert.Equal(3, (await service.Quote(new(reset.GameId, 1, "equipment", "buy", 1), default)).RoundsRemaining);
    }

    [Fact]
    public async Task Stale_prices_invalid_bids_and_superseded_tokens_never_count_as_refusals()
    {
        using var store = Store();
        var clock = new FixedClock(Now);
        var state = await LandAtStart(new NavigationService(store, clock));
        var service = new TradingService(store, clock, OfferCodec(clock));
        var old = await service.Quote(new(state.GameId, 1, "equipment", "buy", 10), default);
        var current = await service.Quote(new(state.GameId, 1, "equipment", "buy", 10), default);
        Assert.Equal("invalid_offer", (await Assert.ThrowsAsync<GameRuleException>(() => service.Counteroffer(new(state.GameId, 1, old.OfferToken, 1), default))).Code);
        Assert.Equal("invalid_counteroffer", (await Assert.ThrowsAsync<GameRuleException>(() => service.Counteroffer(new(state.GameId, 1, current.OfferToken, 0), default))).Code);
        await store.Update(game => { var m = game.Markets["equipment"]; game.Markets["equipment"] = m with { Stock = m.Stock - 10, Revision = m.Revision + 1 }; return 0; });
        var changed = await Assert.ThrowsAsync<GameRuleException>(() => service.Counteroffer(new(state.GameId, 1, current.OfferToken, 1), default));
        Assert.Equal("quote_changed", changed.Code);
        Assert.Contains("not a dealer refusal", changed.Message);
        Assert.Equal(0, await store.Read(game => game.Bargaining[(1, "equipment")].Refusals));
        var fresh = await service.Quote(new(state.GameId, 1, "equipment", "buy", 10), default);
        var accepted = await service.Counteroffer(new(state.GameId, 1, fresh.OfferToken, fresh.Total - 1), default);
        Assert.False(accepted.DealerRefused);
        Assert.Equal(0, accepted.RoundsRemaining);
        Assert.Empty(await store.Read(game => game.Trades));
    }

    [Fact]
    public async Task Schema_eight_save_upgrades_with_verified_backup_and_preserves_cargo_credits_and_universe()
    {
        Guid gameId;
        using (var store = Store())
        {
            gameId = await store.Update(game => { game.Player.Credits = 12345; game.Player.Cargo["ore"] = 3; return game.Universe.Id; });
        }
        using (var connection = new SqliteConnection($"Data Source={Database};Pooling=False"))
        {
            connection.Open(); using var command = connection.CreateCommand();
            command.CommandText = "DROP TABLE vessel_state; DROP TABLE npc_vessels; DROP TABLE pilot_settings; ALTER TABLE player_state DROP COLUMN ship_name; ALTER TABLE player_state DROP COLUMN ship_name_assigned; DROP TABLE dealer_bargaining; DELETE FROM schema_versions WHERE version>=9;";
            command.ExecuteNonQuery();
        }
        using var upgraded = Store();
        Assert.Equal(gameId, await upgraded.Read(game => game.Universe.Id));
        Assert.Equal(12345, await upgraded.Read(game => game.Player.Credits));
        Assert.Equal(3, await upgraded.Read(game => game.Player.Cargo["ore"]));
        Assert.Empty(await upgraded.Read(game => game.Bargaining));
        Assert.Single(Directory.GetFiles(Path.Combine(directory, "backups"), "schema-8-before-11-*.db"));
    }
}
