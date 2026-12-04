using StarTours.Application;
using StarTours.Domain;
using StarTours.Infrastructure;
using Xunit;

namespace StarTours.Tests;

public sealed partial class NavigationTests
{
    private static TradeRequest Accept(TradeQuote quote, Guid? requestId = null) => new(quote.GameId, requestId ?? Guid.NewGuid(),
        quote.Sector, quote.Commodity, quote.Side, quote.Quantity, quote.Total, quote.Revision, quote.OfferToken);

    private static async Task<GameView> LandAtStart(NavigationService navigation)
    {
        var state = await navigation.State(default);
        return await navigation.Land(new FlightRequest(state.GameId, Guid.NewGuid(), state.Sector.Number), default);
    }

    [Fact]
    public async Task Starter_round_trip_trades_equipment_and_ore_profitably_and_preserves_each_market()
    {
        using var store = Store();
        var clock = new FixedClock(Now);
        var navigation = new NavigationService(store, clock);
        var trading = new TradingService(store, clock, OfferCodec(clock));
        var start = await LandAtStart(navigation);
        var miningSector = start.Sector.Neighbors[0];
        var buy = await trading.Quote(new QuoteRequest(start.GameId, 1, "equipment", "buy", 20), default);
        var loaded = await trading.Trade(Accept(buy), default);
        Assert.Equal(20, loaded.UsedHolds);
        Assert.Equal(10_000 - buy.Total, loaded.Credits);
        await navigation.Launch(new FlightRequest(start.GameId, Guid.NewGuid(), 1), default);
        await navigation.Jump(new JumpRequest(start.GameId, Guid.NewGuid(), miningSector), default);
        var mining = await navigation.Land(new FlightRequest(start.GameId, Guid.NewGuid(), miningSector), default);
        Assert.Contains(mining.Sector.Planet!.Products, p => p.Commodity == "ore" && p.SellsToPlayer);
        var sell = await trading.Quote(new QuoteRequest(start.GameId, miningSector, "equipment", "sell", 20), default);
        var unloaded = await trading.Trade(Accept(sell), default);
        Assert.True(unloaded.Credits > start.Credits);
        Assert.Empty(unloaded.Cargo);
        var ore = await trading.Quote(new QuoteRequest(start.GameId, miningSector, "ore", "buy", 20), default);
        await trading.Trade(Accept(ore), default);
        await navigation.Launch(new FlightRequest(start.GameId, Guid.NewGuid(), miningSector), default);
        await navigation.Jump(new JumpRequest(start.GameId, Guid.NewGuid(), 1), default);
        var returned = await navigation.Land(new FlightRequest(start.GameId, Guid.NewGuid(), 1), default);
        Assert.Equal(180, Assert.Single(returned.Markets, x => x.Commodity == "equipment").Stock);
        var sellOre = await trading.Quote(new QuoteRequest(start.GameId, 1, "ore", "sell", 20), default);
        var finished = await trading.Trade(Accept(sellOre), default);
        Assert.True(finished.Credits > unloaded.Credits);
        Assert.Equal(0, finished.UsedHolds);
        Assert.Equal(98, finished.Energy);
        Assert.Equal(4, await store.Read(game => game.Trades.Count));
    }

    [Fact]
    public async Task Repeated_trade_ID_commits_once_even_after_reopening_and_launching()
    {
        using var store = Store();
        var clock = new FixedClock(Now);
        var navigation = new NavigationService(store, clock);
        var trading = new TradingService(store, clock, OfferCodec(clock));
        var state = await LandAtStart(navigation);
        var quote = await trading.Quote(new QuoteRequest(state.GameId, 1, "equipment", "buy", 10), default);
        var request = Accept(quote);
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => trading.Trade(request, default))));
        using var reopened = Store();
        var reloaded = await new NavigationService(reopened, clock).State(default);
        Assert.Equal(10, reloaded.UsedHolds);
        Assert.Equal(state.Credits - quote.Total, reloaded.Credits);
        Assert.Equal(190, Assert.Single(reloaded.Markets, x => x.Commodity == "equipment").Stock);
        Assert.Equal(1, await reopened.Read(game => game.Trades.Count));
        await navigation.Launch(new FlightRequest(state.GameId, Guid.NewGuid(), 1), default);
        Assert.False((await trading.Trade(request, default)).Landed);
        Assert.Equal("request_reused", (await Assert.ThrowsAsync<GameRuleException>(() => trading.Trade(request with { Quantity = 9 }, default))).Code);
        Assert.Equal("request_reused", (await Assert.ThrowsAsync<GameRuleException>(() => navigation.Land(new FlightRequest(state.GameId, request.RequestId, 1), default))).Code);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1001)]
    [InlineData(int.MaxValue)]
    public async Task Invalid_trade_quantities_do_not_change_credits_or_cargo(int quantity)
    {
        using var store = Store();
        var state = await LandAtStart(new NavigationService(store, new FixedClock(Now)));
        var trading = new TradingService(store, new FixedClock(Now), OfferCodec(new FixedClock(Now)));
        await Assert.ThrowsAsync<GameRuleException>(() => trading.Quote(new QuoteRequest(state.GameId, 1, "equipment", "buy", quantity), default));
        await Assert.ThrowsAsync<GameRuleException>(() => trading.Trade(new TradeRequest(state.GameId, Guid.NewGuid(), 1, "equipment", "buy", quantity, 0, 0), default));
        Assert.Equal(10_000, await store.Read(game => game.Player.Credits));
        Assert.Equal(0, await store.Read(game => game.Player.UsedHolds));
    }

    [Fact]
    public async Task Landing_is_required_for_both_quotes_and_trade_execution()
    {
        using var store = Store();
        var clock = new FixedClock(Now);
        var navigation = new NavigationService(store, clock);
        var trading = new TradingService(store, clock, OfferCodec(clock));
        var state = await navigation.State(default);
        Assert.Empty(state.Markets);
        Assert.Equal("landing_required", (await Assert.ThrowsAsync<GameRuleException>(() => trading.Quote(new QuoteRequest(state.GameId, 1, "equipment", "buy", 1), default))).Code);
        await LandAtStart(navigation);
        var quote = await trading.Quote(new QuoteRequest(state.GameId, 1, "equipment", "buy", 1), default);
        await navigation.Launch(new FlightRequest(state.GameId, Guid.NewGuid(), 1), default);
        Assert.Equal("landing_required", (await Assert.ThrowsAsync<GameRuleException>(() => trading.Trade(Accept(quote), default))).Code);
        Assert.Equal(10_000, (await navigation.State(default)).Credits);
    }

    [Fact]
    public async Task Capacity_funds_cargo_and_planet_direction_are_enforced()
    {
        using var store = Store();
        var state = await LandAtStart(new NavigationService(store, new FixedClock(Now)));
        var trading = new TradingService(store, new FixedClock(Now), OfferCodec(new FixedClock(Now)));
        Task<TradeQuote> Quote(string commodity, string side, int quantity) => trading.Quote(new QuoteRequest(state.GameId, 1, commodity, side, quantity), default);
        Assert.Equal("cargo_full", (await Assert.ThrowsAsync<GameRuleException>(() => Quote("equipment", "buy", 21))).Code);
        Assert.Equal("insufficient_cargo", (await Assert.ThrowsAsync<GameRuleException>(() => Quote("ore", "sell", 1))).Code);
        Assert.Equal("wrong_direction", (await Assert.ThrowsAsync<GameRuleException>(() => Quote("ore", "buy", 1))).Code);
        Assert.Equal("invalid_commodity", (await Assert.ThrowsAsync<GameRuleException>(() => Quote("gold", "buy", 1))).Code);
        await store.Update(game => { game.Player.Credits = 1; return true; });
        Assert.Equal("insufficient_credits", (await Assert.ThrowsAsync<GameRuleException>(() => Quote("equipment", "buy", 1))).Code);
        var forged = new TradeRequest(state.GameId, Guid.NewGuid(), 1, "equipment", "buy", 1, 60, 0);
        Assert.Equal("insufficient_credits", (await Assert.ThrowsAsync<GameRuleException>(() => trading.Trade(forged, default))).Code);
        Assert.Empty(await store.Read(game => game.Trades));
    }

    [Fact]
    public async Task Depleted_stock_is_rejected_without_partial_purchase()
    {
        using var store = Store();
        var state = await LandAtStart(new NavigationService(store, new FixedClock(Now)));
        var trading = new TradingService(store, new FixedClock(Now), OfferCodec(new FixedClock(Now)));
        await store.Update(game => { game.Markets["equipment"] = game.Markets["equipment"] with { Stock = 2 }; return true; });
        Assert.Equal("market_empty", (await Assert.ThrowsAsync<GameRuleException>(() => trading.Quote(new QuoteRequest(state.GameId, 1, "equipment", "buy", 3), default))).Code);
        Assert.Equal(0, await store.Read(game => game.Player.UsedHolds));
        Assert.Equal(2, await store.Read(game => game.Markets["equipment"].Stock));
    }

    [Fact]
    public async Task Stale_quote_and_forged_price_cannot_charge_extra_or_create_cargo()
    {
        using var store = Store();
        var clock = new FixedClock(Now);
        var navigation = new NavigationService(store, clock);
        var trading = new TradingService(store, clock, OfferCodec(clock));
        var state = await LandAtStart(navigation);
        var old = await trading.Quote(new QuoteRequest(state.GameId, 1, "equipment", "buy", 1), default);
        var purchase = await trading.Quote(new QuoteRequest(state.GameId, 1, "equipment", "buy", 2), default);
        var bought = await trading.Trade(Accept(purchase), default);
        Assert.Equal("quote_changed", (await Assert.ThrowsAsync<GameRuleException>(() => trading.Trade(Accept(old), default))).Code);
        var fresh = await trading.Quote(new QuoteRequest(state.GameId, 1, "equipment", "buy", 1), default);
        Assert.Equal("invalid_offer", (await Assert.ThrowsAsync<GameRuleException>(() => trading.Trade(Accept(fresh) with { ExpectedTotal = 1 }, default))).Code);
        Assert.Equal(bought.Credits, (await navigation.State(default)).Credits);
        Assert.Equal(2, (await navigation.State(default)).UsedHolds);
    }

    [Fact]
    public async Task Competing_full_hold_purchases_cannot_overfill_a_ship()
    {
        using var store = Store();
        var clock = new FixedClock(Now);
        var navigation = new NavigationService(store, clock);
        var trading = new TradingService(store, clock, OfferCodec(clock));
        var state = await LandAtStart(navigation);
        var quote = await trading.Quote(new QuoteRequest(state.GameId, 1, "equipment", "buy", 20), default);
        using var secondConnectionStore = Store();
        await secondConnectionStore.Read(game => game.Universe.Id);
        var otherTrading = new TradingService(secondConnectionStore, clock, OfferCodec(clock));
        async Task<bool> TryPurchase(TradingService target)
        {
            try { await target.Trade(Accept(quote), default); return true; }
            catch (GameRuleException error) when (error.Code == "quote_changed") { return false; }
        }
        // Separate repository gates and worker threads exercise SQLite's actual write reservation.
        var results = await Task.WhenAll(Task.Run(() => TryPurchase(trading)), Task.Run(() => TryPurchase(otherTrading)));
        Assert.Single(results, x => x);
        var after = await navigation.State(default);
        Assert.Equal(20, after.UsedHolds);
        Assert.Equal(state.Credits - quote.Total, after.Credits);
        Assert.Equal(1, await store.Read(game => game.Trades.Count));
    }

    [Fact]
    public async Task Replenishment_preserves_partial_minutes_and_invalidates_quotes()
    {
        // Independent domain check for recovery bounds and fractional intervals.
        var market = MarketRules.Create(new Planet("Terra", [new("equipment", true)]), Now)["equipment"] with { Stock = 190, Revision = 1 };
        var recovered = market.At(Now.AddSeconds(90));
        Assert.Equal(191, recovered.Stock);
        Assert.Equal(2, recovered.Revision);
        Assert.Equal(Now.AddMinutes(1), recovered.UpdatedAt);
        Assert.Equal(200, recovered.At(Now.AddDays(1)).Stock);
        Assert.Equal(recovered, recovered.At(Now.AddMinutes(-1)));

        var clock = new AdvancingClock(Now);
        using var timedStore = new SqliteGameStore(Path.Combine(directory, "timed.db"), 250, 1992, clock);
        var navigation = new NavigationService(timedStore, clock);
        var trading = new TradingService(timedStore, clock, OfferCodec(clock));
        var state = await LandAtStart(navigation);
        var buy = await trading.Quote(new QuoteRequest(state.GameId, 1, "equipment", "buy", 4), default);
        await trading.Trade(Accept(buy), default);
        // Generation-5 machinery can replenish only when actual factory inputs exist.
        await timedStore.Update(game =>
        {
            foreach (var id in new[] { "metals", "electronics" })
            {
                var input = game.Markets[id];
                game.Markets[id] = input with { Stock = input.SellsToPlayer ? 10 : input.Capacity - 10 };
            }
            return 0;
        });
        var stale = await trading.Quote(new QuoteRequest(state.GameId, 1, "equipment", "buy", 1), default);
        clock.Now = Now.AddSeconds(90);
        Assert.Equal("quote_changed", (await Assert.ThrowsAsync<GameRuleException>(() => trading.Trade(Accept(stale), default))).Code);
        Assert.Equal(200, Assert.Single((await navigation.State(default)).Markets, x => x.Commodity == "equipment").Stock);
    }

    [Fact]
    public async Task Failed_transaction_rolls_back_cargo_market_credits_and_ledger_together()
    {
        using var store = Store();
        var state = await LandAtStart(new NavigationService(store, new FixedClock(Now)));
        await Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(() => store.Update<bool>(game =>
        {
            var market = game.Markets["equipment"].At(Now);
            game.Markets["equipment"] = MarketRules.Execute(game.Player, game.Universe, market, "buy", 1);
            // Force a ledger constraint failure after player, cargo, and markets have been written.
            game.Player.AddEvent(Now, "Must roll back after SQL writes");
            ProgressionRules.RecordTrade(game, "equipment", "buy");
            game.Trades.Add(new TradeRecord(Guid.NewGuid(), 1, "equipment", "buy", 0, 60, game.Player.Credits, Now));
            return true;
        }));
        Assert.Equal(10_000, await store.Read(game => game.Player.Credits));
        Assert.Equal(200, await store.Read(game => game.Markets["equipment"].Stock));
        Assert.Equal(0, await store.Read(game => game.Player.UsedHolds));
        Assert.Empty(await store.Read(game => game.Trades));
        Assert.Equal(1, await store.Read(game => game.Player.TutorialFlags));
        Assert.Equal(2, (await store.Events(state.GameId, null, 100)).Items.Length);
    }

    [Fact]
    public async Task Reset_clears_cargo_and_markets_and_rejects_old_quotes_and_trades()
    {
        using var store = Store();
        var clock = new FixedClock(Now);
        var navigation = new NavigationService(store, clock);
        var trading = new TradingService(store, clock, OfferCodec(clock));
        var state = await LandAtStart(navigation);
        var quote = await trading.Quote(new QuoteRequest(state.GameId, 1, "equipment", "buy", 10), default);
        var request = Accept(quote);
        await trading.Trade(request, default);
        var reset = await store.Reset(new ResetRequest(state.GameId, 250, "RESET"), Now, default);
        Assert.Empty(reset.Cargo);
        Assert.Equal(10_000, reset.Credits);
        Assert.Equal("game_changed", (await Assert.ThrowsAsync<GameRuleException>(() => trading.Trade(request, default))).Code);
        Assert.Equal("game_changed", (await Assert.ThrowsAsync<GameRuleException>(() => trading.Quote(new QuoteRequest(state.GameId, 1, "equipment", "buy", 1), default))).Code);
        var landed = await LandAtStart(navigation);
        Assert.Equal(200, Assert.Single(landed.Markets, x => x.Commodity == "equipment").Stock);
    }

    private sealed class AdvancingClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
