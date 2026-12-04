using Microsoft.AspNetCore.DataProtection;
using StarTours.Application;
using StarTours.Domain;
using StarTours.Infrastructure;
using Xunit;

namespace StarTours.Tests;

public sealed partial class NavigationTests
{
    private readonly IDataProtectionProvider offerProvider = new EphemeralDataProtectionProvider();
    private ITradeOfferCodec OfferCodec(TimeProvider clock) => new ProtectedTradeOfferCodec(offerProvider, clock);

    [Fact]
    public void Legacy_offer_retains_its_original_acceptance_terms_until_expiry()
    {
        var offer = new TradeOffer(Guid.NewGuid(), 1, "equipment", "buy", 5, 375, 375, 0, 0, Now.AddMinutes(5));
        var accepted = BargainingRules.Respond(offer, 365);
        Assert.True(accepted.Accepted);
        Assert.Equal(365, accepted.Total);
        var counter = BargainingRules.Respond(offer, 1);
        Assert.False(counter.Accepted);
        Assert.InRange(counter.Total, 357, 374);
        var selling = BargainingRules.Respond(offer with { Side = "sell" }, 385);
        Assert.True(selling.Accepted);
        Assert.Equal(385, selling.Total);
    }

    [Fact]
    public async Task Negotiated_buy_charges_agreed_price_once_and_saves_it_in_ledger()
    {
        using var store = Store();
        var clock = new FixedClock(Now);
        var navigation = new NavigationService(store, clock);
        var trading = new TradingService(store, clock, OfferCodec(clock));
        var state = await LandAtStart(navigation);
        var quote = await trading.Quote(new QuoteRequest(state.GameId, 1, "equipment", "buy", 10), default);
        var proposal = quote.Total - 1;
        var agreement = await trading.Counteroffer(new CounterofferRequest(state.GameId, 1, quote.OfferToken, proposal), default);
        Assert.Equal(proposal, agreement.Total);
        Assert.Contains("accepted", agreement.NegotiationMessage);
        Assert.Equal(10_000, (await navigation.State(default)).Credits);
        Assert.Equal(0, (await navigation.State(default)).UsedHolds);
        var request = Accept(agreement);
        await trading.Trade(request, default);
        await trading.Trade(request, default);
        using var reopened = Store();
        var after = await new NavigationService(reopened, clock).State(default);
        Assert.Equal(10_000 - proposal, after.Credits);
        Assert.Equal(10, after.UsedHolds);
        Assert.Equal(proposal, await reopened.Read(game => Assert.Single(game.Trades).Total));
    }

    [Fact]
    public async Task Negotiated_sale_pays_agreed_higher_amount()
    {
        using var store = Store();
        var clock = new FixedClock(Now);
        var navigation = new NavigationService(store, clock);
        var trading = new TradingService(store, clock, OfferCodec(clock));
        var state = await LandAtStart(navigation);
        await store.Update(game => { game.Player.Cargo["ore"] = 10; return true; });
        var quote = await trading.Quote(new QuoteRequest(state.GameId, 1, "ore", "sell", 10), default);
        var agreement = await trading.Counteroffer(new CounterofferRequest(state.GameId, 1, quote.OfferToken, quote.Total + 1), default);
        Assert.Equal(quote.Total + 1, agreement.Total);
        var after = await trading.Trade(Accept(agreement), default);
        Assert.Equal(10_000 + agreement.Total, after.Credits);
        Assert.Equal(0, after.UsedHolds);
    }

    [Fact]
    public async Task Three_low_bids_reach_a_bounded_final_offer_and_cannot_be_extended()
    {
        using var store = Store();
        var clock = new FixedClock(Now);
        var state = await LandAtStart(new NavigationService(store, clock));
        var trading = new TradingService(store, clock, OfferCodec(clock));
        var first = await trading.Quote(new QuoteRequest(state.GameId, 1, "equipment", "buy", 10), default);
        var current = first;
        for (var i = 0; i < 3; i++) current = await trading.Counteroffer(new CounterofferRequest(state.GameId, 1, current.OfferToken, 1), default);
        Assert.Equal(0, current.RoundsRemaining);
        Assert.Equal(BargainingRules.ConcessionLimit(OfferCodec(clock).Unprotect(first.OfferToken)), current.Total);
        Assert.Contains("final", current.NegotiationMessage);
        Assert.Equal("final_offer", (await Assert.ThrowsAsync<GameRuleException>(() => trading.Counteroffer(
            new CounterofferRequest(state.GameId, 1, current.OfferToken, 1), default))).Code);
        Assert.Equal(0, (await store.Read(game => game.Player.UsedHolds)));
        await trading.Trade(Accept(current), default);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(10000)]
    public async Task Invalid_buy_counteroffers_leave_money_and_cargo_unchanged(long proposed)
    {
        using var store = Store();
        var clock = new FixedClock(Now);
        var state = await LandAtStart(new NavigationService(store, clock));
        var trading = new TradingService(store, clock, OfferCodec(clock));
        var quote = await trading.Quote(new QuoteRequest(state.GameId, 1, "equipment", "buy", 10), default);
        Assert.Equal("invalid_counteroffer", (await Assert.ThrowsAsync<GameRuleException>(() => trading.Counteroffer(
            new CounterofferRequest(state.GameId, 1, quote.OfferToken, proposed), default))).Code);
        Assert.Equal(10_000, await store.Read(game => game.Player.Credits));
        Assert.Empty(await store.Read(game => game.Trades));
    }

    [Fact]
    public async Task Tampered_offer_or_amount_cannot_create_an_unapproved_discount()
    {
        using var store = Store();
        var clock = new FixedClock(Now);
        var state = await LandAtStart(new NavigationService(store, clock));
        var trading = new TradingService(store, clock, OfferCodec(clock));
        var quote = await trading.Quote(new QuoteRequest(state.GameId, 1, "equipment", "buy", 10), default);
        var agreement = await trading.Counteroffer(new CounterofferRequest(state.GameId, 1, quote.OfferToken, quote.Total - 10), default);
        var tampered = agreement.OfferToken[..10] + (agreement.OfferToken[10] == 'A' ? 'B' : 'A') + agreement.OfferToken[11..];
        Assert.Equal("invalid_offer", (await Assert.ThrowsAsync<GameRuleException>(() => trading.Trade(Accept(agreement) with { OfferToken = tampered }, default))).Code);
        Assert.Equal("invalid_offer", (await Assert.ThrowsAsync<GameRuleException>(() => trading.Trade(Accept(agreement) with { ExpectedTotal = 1 }, default))).Code);
        Assert.Equal("invalid_offer", (await Assert.ThrowsAsync<GameRuleException>(() => trading.Trade(Accept(agreement) with { Quantity = 1 }, default))).Code);
        Assert.Equal("quote_changed", (await Assert.ThrowsAsync<GameRuleException>(() => trading.Trade(Accept(agreement) with { OfferToken = null }, default))).Code);
        Assert.Equal(10_000, await store.Read(game => game.Player.Credits));
    }

    [Fact]
    public async Task Offers_expire_and_stale_markets_or_flight_status_prevent_bargaining()
    {
        var clock = new AdvancingClock(Now);
        using var store = new SqliteGameStore(Path.Combine(directory, "game.db"), 250, 1992, clock);
        var navigation = new NavigationService(store, clock);
        var trading = new TradingService(store, clock, OfferCodec(clock));
        var state = await LandAtStart(navigation);
        var quote = await trading.Quote(new QuoteRequest(state.GameId, 1, "equipment", "buy", 10), default);
        clock.Now = Now.AddMinutes(5);
        Assert.Equal("offer_expired", (await Assert.ThrowsAsync<GameRuleException>(() => trading.Counteroffer(new CounterofferRequest(state.GameId, 1, quote.OfferToken, quote.Total - 1), default))).Code);
        Assert.Equal("offer_expired", (await Assert.ThrowsAsync<GameRuleException>(() => trading.Trade(Accept(quote), default))).Code);
        var fresh = await trading.Quote(new QuoteRequest(state.GameId, 1, "equipment", "buy", 10), default);
        await trading.Trade(Accept(fresh), default);
        Assert.Equal("quote_changed", (await Assert.ThrowsAsync<GameRuleException>(() => trading.Counteroffer(new CounterofferRequest(state.GameId, 1, fresh.OfferToken, fresh.Total - 1), default))).Code);
        var another = await trading.Quote(new QuoteRequest(state.GameId, 1, "equipment", "buy", 1), default);
        await navigation.Launch(new FlightRequest(state.GameId, Guid.NewGuid(), 1), default);
        Assert.Equal("landing_required", (await Assert.ThrowsAsync<GameRuleException>(() => trading.Counteroffer(new CounterofferRequest(state.GameId, 1, another.OfferToken, another.Total - 1), default))).Code);
    }
}
