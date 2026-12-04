using System.Text.Json;
using StarTours.Application;
using StarTours.Domain;
using Xunit;

namespace StarTours.Tests;

public sealed partial class NavigationTests
{
    private static readonly Guid PersonalityGame = Guid.Parse("bd35672d-612a-4cb9-a100-aa97a0ee4366");
    private static TradeOffer PersonalityOffer(string side, BargainingTerms terms) =>
        new(PersonalityGame, 1, "equipment", side, 10, 1_000, 1_000, 0, 0, Now.AddMinutes(5), Terms: terms);

    [Fact]
    public void Planet_temperaments_are_stable_varied_and_offer_mood_changes_hidden_terms()
    {
        var temperaments = Enumerable.Range(1, 250).Select(sector => BargainingRules.CreateTerms(PersonalityGame, sector, 75)).ToArray();
        Assert.Equal(4, temperaments.Select(t => t.MaximumConcessionBasisPoints).Distinct().Count());
        Assert.True(temperaments.Select(t => t.CounterStepPercent).Distinct().Count() > 10);
        foreach (var sector in Enumerable.Range(1, 250))
        {
            var baseline = BargainingRules.CreateTerms(PersonalityGame, sector, 75);
            Assert.Equal(baseline, BargainingRules.CreateTerms(PersonalityGame, sector, 75));
            var firmMood = BargainingRules.CreateTerms(PersonalityGame, sector, 0);
            var friendlyMood = BargainingRules.CreateTerms(PersonalityGame, sector, 150);
            Assert.InRange(firmMood.MaximumConcessionBasisPoints, 50, 500);
            Assert.InRange(friendlyMood.MaximumConcessionBasisPoints, 50, 500);
            Assert.True(friendlyMood.MaximumConcessionBasisPoints > firmMood.MaximumConcessionBasisPoints);
            Assert.Equal(firmMood.CounterStepPercent, friendlyMood.CounterStepPercent);
        }
    }

    [Theory]
    [InlineData("buy")]
    [InlineData("sell")]
    public void The_same_borderline_proposal_can_be_accepted_or_countered_as_a_planets_offer_mood_changes(string side)
    {
        var sector = Enumerable.Range(1, 250).First(n => BargainingRules.CreateTerms(PersonalityGame, n, 75).MaximumConcessionBasisPoints == 225);
        var firm = PersonalityOffer(side, BargainingRules.CreateTerms(PersonalityGame, sector, 0));
        var friendly = firm with { Terms = BargainingRules.CreateTerms(PersonalityGame, sector, 150) };
        var proposal = side == "buy" ? 975 : 1_025;
        var counter = BargainingRules.Respond(firm, proposal);
        var acceptance = BargainingRules.Respond(friendly, proposal);
        Assert.False(counter.Accepted);
        Assert.True(acceptance.Accepted);
        Assert.Equal(proposal, acceptance.Total);
        Assert.NotEqual(counter.Total, acceptance.Total);
    }

    [Theory]
    [InlineData("buy")]
    [InlineData("sell")]
    public void Good_proposals_are_accepted_and_extreme_proposals_are_countered_across_all_temperaments(string side)
    {
        foreach (var sector in Enumerable.Range(1, 40))
        foreach (var mood in new[] { 0, 75, 150 })
        {
            var offer = PersonalityOffer(side, BargainingRules.CreateTerms(PersonalityGame, sector, mood));
            var good = side == "buy" ? 999 : 1_001;
            Assert.Equal((good, true), BargainingRules.Respond(offer, good));
            Assert.False(BargainingRules.Respond(offer, side == "buy" ? 1 : 10_000).Accepted);
        }
    }

    [Theory]
    [InlineData("buy")]
    [InlineData("sell")]
    public void Counteroffers_progress_within_hidden_limits_and_repeating_the_same_offer_is_deterministic(string side)
    {
        foreach (var budget in new[] { 50, 175, 300, 500 })
        foreach (var pace in new[] { 35, 50, 65 })
        {
            var offer = PersonalityOffer(side, new(budget, pace));
            var limit = BargainingRules.ConcessionLimit(offer);
            for (var round = 0; round < 3; round++)
            {
                var proposal = side == "buy" ? 1 : 10_000;
                var response = BargainingRules.Respond(offer, proposal);
                Assert.Equal(response, BargainingRules.Respond(offer, proposal));
                Assert.InRange(response.Total, Math.Min(limit, offer.Total), Math.Max(limit, offer.Total));
                offer = offer with { Total = response.Total, Round = offer.Round + 1 };
            }
            Assert.Equal(limit, offer.Total);
            Assert.Equal("final_offer", Assert.Throws<GameRuleException>(() => BargainingRules.Respond(offer, side == "buy" ? 1 : 10_000)).Code);
        }
    }

    [Theory]
    [InlineData("buy", 19)]
    [InlineData("sell", 21)]
    public void Small_totals_do_not_force_a_one_credit_concession_beyond_the_hidden_limit(string side, int proposal)
    {
        var offer = PersonalityOffer(side, new(50, 35)) with { OpeningTotal = 20, Total = 20 };
        var response = BargainingRules.Respond(offer, proposal);
        Assert.False(response.Accepted);
        Assert.Equal(20, response.Total);
    }

    [Fact]
    public async Task Offer_terms_are_hidden_and_survive_counteroffer_retries_and_store_reopening()
    {
        using var store = Store();
        var clock = new AdvancingClock(Now);
        var navigation = new NavigationService(store, clock);
        var state = await LandAtStart(navigation);
        var codec = OfferCodec(clock);
        var trading = new TradingService(store, clock, codec);
        var quote = await trading.Quote(new(state.GameId, 1, "equipment", "buy", 10), default);
        var hidden = codec.Unprotect(quote.OfferToken);
        Assert.NotNull(hidden.Terms);
        Assert.DoesNotContain("\"Terms\":", JsonSerializer.Serialize(quote));
        Assert.DoesNotContain("\"MaximumConcessionBasisPoints\":", JsonSerializer.Serialize(quote));
        var request = new CounterofferRequest(state.GameId, 1, quote.OfferToken, 1);
        var first = await trading.Counteroffer(request, default);
        clock.Now = Now.AddSeconds(5);
        using var reopened = Store();
        var replay = await new TradingService(reopened, clock, codec).Counteroffer(request, default);
        Assert.Equal(first.Total, replay.Total);
        Assert.Equal(first.RoundsRemaining, replay.RoundsRemaining);
        var next = codec.Unprotect(replay.OfferToken);
        Assert.Equal(hidden.Terms, next.Terms);
        Assert.Equal(hidden.ExpiresAt, next.ExpiresAt);
        Assert.Equal(10_000, await reopened.Read(game => game.Player.Credits));
        Assert.Empty(await reopened.Read(game => game.Trades));
    }

    [Fact]
    public async Task New_quotes_have_fresh_hidden_tolerances_with_the_same_planet_temperament()
    {
        using var store = Store();
        var clock = new FixedClock(Now);
        var state = await LandAtStart(new NavigationService(store, clock));
        var codec = OfferCodec(clock);
        var trading = new TradingService(store, clock, codec);
        var samples = new List<BargainingTerms>();
        for (var i = 0; i < 24; i++)
        {
            var quote = await trading.Quote(new(state.GameId, 1, "equipment", "buy", 10), default);
            samples.Add(codec.Unprotect(quote.OfferToken).Terms!);
        }
        Assert.Single(samples.Select(t => t.CounterStepPercent).Distinct());
        Assert.True(samples.Select(t => t.MaximumConcessionBasisPoints).Distinct().Count() > 1);
    }

    [Fact]
    public async Task Signed_settlement_cannot_exceed_its_own_hidden_terms_even_inside_the_old_five_percent_ceiling()
    {
        using var store = Store();
        var clock = new FixedClock(Now);
        var state = await LandAtStart(new NavigationService(store, clock));
        var codec = OfferCodec(clock);
        var trading = new TradingService(store, clock, codec);
        var quote = await trading.Quote(new(state.GameId, 1, "equipment", "buy", 10), default);
        var offer = codec.Unprotect(quote.OfferToken);
        var invalid = offer with { Terms = new(100, 50), Round = 1, Total = offer.OpeningTotal * 95 / 100 };
        var token = codec.Protect(invalid);
        var error = await Assert.ThrowsAsync<GameRuleException>(() => trading.Trade(
            Accept(quote) with { ExpectedTotal = invalid.Total, OfferToken = token }, default));
        Assert.Equal("invalid_offer", error.Code);
        Assert.Equal(10_000, await store.Read(game => game.Player.Credits));
        Assert.Empty(await store.Read(game => game.Trades));
    }
}
