using System.Globalization;
using System.Security.Cryptography;
using StarTours.Domain;

namespace StarTours.Application;

public sealed record QuoteRequest(Guid GameId, int Sector, string Commodity, string Side, int Quantity);
public sealed record TradeQuote(Guid GameId, int Sector, string Commodity, string Side, int Quantity, long Total, long Revision,
    string OfferToken = "", int RoundsRemaining = 3, string? NegotiationMessage = null,
    bool DealerRefused = false, DateTimeOffset? BargainingPausedUntil = null);
public sealed record TradeRequest(Guid GameId, Guid RequestId, int Sector, string Commodity, string Side, int Quantity, long ExpectedTotal, long ExpectedRevision,
    string? OfferToken = null);
public sealed record CargoView(string Commodity, int Quantity);
public sealed record MarketView(string Commodity, string Side, int Stock, int UnitPrice, int MaximumQuantity,
    int Capacity = 200, int Rate = 1, string Activity = "Legacy exchange", ProductionInput[]? Inputs = null);

public sealed class TradingService(IGameStore store, TimeProvider clock, ITradeOfferCodec offers)
{
    public Task<TradeQuote> Quote(QuoteRequest request, CancellationToken cancellationToken) => store.Update(game =>
    {
        RequireGame(game, request.GameId);
        RequireLocation(game, request.Sector);
        var now = clock.GetUtcNow();
        var market = GetMarket(game, request.Commodity).At(now);
        var total = MarketRules.Validate(game.Player, game.Universe, market, request.Side, request.Quantity);
        var dealer = Dealer(game, request.Sector, request.Commodity, now);
        var paused = dealer.PausedUntil > now;
        var offer = new TradeOffer(game.Universe.Id, request.Sector, request.Commodity, request.Side, request.Quantity,
            total, total, market.Revision, 0, now.AddMinutes(5), game.PlayerId,
            BargainingRules.ForMarket(BargainingRules.CreateTerms(game.Universe.Id, request.Sector, RandomNumberGenerator.GetInt32(151)), market),
            Guid.NewGuid(), Final: paused);
        var message = paused ? "Bargaining on this product is paused for five minutes after two refusals. You can still trade at the quoted price or choose another product." : null;
        dealer = dealer with { Offer = offer, RequestRound = null, ProposedTotal = null, Message = message };
        game.Bargaining[(request.Sector, request.Commodity)] = dealer;
        return Present(offer, message, dealer.PausedUntil);
    }, cancellationToken);

    public Task<TradeQuote> Counteroffer(CounterofferRequest request, CancellationToken cancellationToken) => store.Update(game =>
    {
        RequireGame(game, request.GameId);
        RequireLocation(game, request.Sector);
        var offer = offers.Unprotect(request.OfferToken);
        if (offer.GameId != request.GameId || offer.Sector != request.Sector)
            throw new GameRuleException("invalid_offer", "This offer belongs to another planet or universe.");
        var market = GetMarket(game, offer.Commodity).At(clock.GetUtcNow());
        ValidateOffer(offer, game, market, offer.Side, offer.Quantity, offer.Total);
        var dealer = Dealer(game, request.Sector, offer.Commodity, clock.GetUtcNow());
        if (offer.NegotiationId == Guid.Empty || dealer.Offer?.NegotiationId != offer.NegotiationId)
            throw new GameRuleException("invalid_offer", "A newer negotiation replaced this offer. Request a fresh offer.");
        // A retry returns the previous decision without another refusal or a longer pause.
        if (dealer.RequestRound == offer.Round && dealer.ProposedTotal == request.ProposedTotal && dealer.Offer.Round == offer.Round + 1)
            return Present(dealer.Offer, dealer.Message, dealer.PausedUntil);
        if (dealer.PausedUntil > clock.GetUtcNow())
            throw new GameRuleException("bargaining_paused", "Bargaining on this product is paused. You can still request an offer and trade at the quoted price.");
        if (dealer.Offer != offer)
            throw new GameRuleException("invalid_offer", "This negotiation has moved on. Request a fresh offer.");
        var response = BargainingRules.Respond(offer, request.ProposedTotal);
        MarketRules.Validate(game.Player, game.Universe, market, offer.Side, offer.Quantity, response.Total);
        var refused = !response.Accepted && offer.Round + 1 == BargainingRules.MaximumRounds;
        var next = offer with { Total = response.Total, Round = offer.Round + 1, Final = response.Accepted || refused, DealerRefused = refused };
        var message = response.Accepted
            ? $"Your offer of {response.Total} CR is accepted. Confirm the trade to complete it."
            : refused ? $"The dealer refuses further bargaining. That's my final price: {response.Total} CR. Accept it or walk away."
            : offer.Terms?.CounterStepPercent <= 44 ? $"The trader holds firm and counters at {response.Total} CR."
            : offer.Terms?.CounterStepPercent >= 56 ? $"The trader makes a concession: {response.Total} CR."
            : $"The trader offers a compromise of {response.Total} CR.";
        if (refused)
        {
            var count = dealer.Refusals + 1;
            dealer = dealer with { Refusals = count, PausedUntil = count >= 2 ? clock.GetUtcNow().AddMinutes(5) : null };
            message += count >= 2
                ? " After two refusals, bargaining on this product is paused for five minutes. Quoted-price trading and other products remain available."
                : " You may request one fresh negotiation on this product.";
        }
        dealer = dealer with { Offer = next, RequestRound = offer.Round, ProposedTotal = request.ProposedTotal, Message = message };
        game.Bargaining[(offer.Sector, offer.Commodity)] = dealer;
        return Present(next, message, dealer.PausedUntil);
    }, cancellationToken);

    private static DealerBargaining Dealer(GameDocument game, int sector, string commodity, DateTimeOffset now)
    {
        if (!game.Bargaining.TryGetValue((sector, commodity), out var dealer) || dealer.PausedUntil <= now)
            return new(sector, commodity);
        return dealer;
    }

    private TradeQuote Present(TradeOffer offer, string? message = null, DateTimeOffset? pausedUntil = null) => new(offer.GameId, offer.Sector, offer.Commodity,
        offer.Side, offer.Quantity, offer.Total, offer.Revision, offers.Protect(offer), offer.Final ? 0 : BargainingRules.MaximumRounds - offer.Round,
        message, offer.DealerRefused, pausedUntil);

    private static void ValidateOffer(TradeOffer offer, GameDocument game, Market market, string side, int quantity, long total)
    {
        if (offer.PlayerId != game.PlayerId || offer.GameId != game.Universe.Id || offer.Sector != game.Player.Sector || offer.Commodity != market.Commodity ||
            offer.Side != side || offer.Quantity != quantity || offer.Total != total)
            throw new GameRuleException("invalid_offer", "The trade does not match the planet's verified offer.");
        if (offer.Revision != market.Revision || offer.OpeningTotal != market.Total(quantity))
            throw new GameRuleException("quote_changed", "Prices or availability have changed. Request a fresh offer; this is not a dealer refusal.");
        var limit = BargainingRules.ConcessionLimit(offer);
        var minimum = side == "buy" ? limit : offer.OpeningTotal;
        var maximum = side == "sell" ? limit : offer.OpeningTotal;
        if (offer.Total < minimum || offer.Total > maximum || offer.Round is < 0 or > BargainingRules.MaximumRounds)
            throw new GameRuleException("invalid_offer", "This offer is outside the planet's trading terms.");
    }

    public Task<GameView> Trade(TradeRequest request, CancellationToken cancellationToken) => store.Update(game =>
    {
        RequireGame(game, request.GameId);
        if (request.RequestId == Guid.Empty) throw new GameRuleException("invalid_request", "A request ID is required.");
        if (request.Commodity is null || !MarketRules.Commodities.Contains(request.Commodity) || request.Side is not ("buy" or "sell") || request.Quantity is < 1 or > 1000)
            throw new GameRuleException("invalid_trade", "Choose a valid commodity, buy or sell, and a quantity from 1 to 1,000.");
        if (request.OfferToken?.Length > 4096) throw new GameRuleException("invalid_offer", "Request a new offer.");
        var fingerprint = string.Create(CultureInfo.InvariantCulture, $"{request.Commodity}|{request.Side}|{request.Quantity}|{request.ExpectedTotal}|{request.ExpectedRevision}")
            + (string.IsNullOrEmpty(request.OfferToken) ? "" : "|" + request.OfferToken);
        if (game.CommandReceipts.TryGetValue(request.RequestId, out var receipt))
        {
            if (receipt.Action != "trade" || receipt.Destination != request.Sector || receipt.Fingerprint != fingerprint)
                throw new GameRuleException("request_reused", "That request ID was already used for another command.");
            return NavigationService.View(game, clock.GetUtcNow());
        }
        if (game.CommandReceipts.Count >= 50_000) throw new GameRuleException("receipt_limit", "This development game's command limit is reached. Start a new game.");
        RequireLocation(game, request.Sector);
        var now = clock.GetUtcNow();
        var market = GetMarket(game, request.Commodity).At(now);
        game.Player.RequireTradeAccess(game.Universe);
        if (market.Revision != request.ExpectedRevision)
            throw new GameRuleException("quote_changed", "This market has changed. Request a new quote before accepting.");
        var total = market.Total(request.Quantity);
        if (!string.IsNullOrEmpty(request.OfferToken))
        {
            var offer = offers.Unprotect(request.OfferToken);
            ValidateOffer(offer, game, market, request.Side, request.Quantity, request.ExpectedTotal);
            total = offer.Total;
        }
        else if (total != request.ExpectedTotal) throw new GameRuleException("quote_changed", "The price has changed. Request a new quote before accepting.");
        MarketRules.Validate(game.Player, game.Universe, market, request.Side, request.Quantity, total);
        game.Markets[request.Commodity] = MarketRules.Execute(game.Player, game.Universe, market, request.Side, request.Quantity, total);
        game.Player.AddEvent(now, $"{(request.Side == "buy" ? "Bought" : "Sold")} {request.Quantity} {CommodityCatalog.Get(request.Commodity).Name} for {total} CR on {game.Universe.GetSector(request.Sector).Planet!.Name}.");
        game.Trades.Add(new TradeRecord(request.RequestId, request.Sector, request.Commodity, request.Side, request.Quantity, total, game.Player.Credits, now));
        ProgressionRules.RecordTrade(game, request.Commodity, request.Side);
        game.CommandReceipts.Add(request.RequestId, new CommandReceipt(request.Sector, "trade", fingerprint));
        return NavigationService.View(game, now);
    }, cancellationToken);

    private static Market GetMarket(GameDocument game, string commodity)
    {
        game.Player.RequireTradeAccess(game.Universe);
        if (commodity is null || !game.Markets.TryGetValue(commodity, out var market))
                throw new GameRuleException("invalid_commodity", "This planet does not trade that product. Choose an item listed in its exchange.");
        return market;
    }

    private static void RequireGame(GameDocument game, Guid id)
    {
        if (id != game.Universe.Id) throw new GameRuleException("game_changed", "A new universe has begun. Refresh your navigation.");
    }

    private static void RequireLocation(GameDocument game, int sector)
    {
        if (game.Player.Sector != sector) throw new GameRuleException("location_changed", "Your ship has moved. Request a quote from your current planet.");
    }
}
