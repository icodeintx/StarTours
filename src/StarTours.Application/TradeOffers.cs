using System.Security.Cryptography;
using System.Text;

namespace StarTours.Application;

public sealed record TradeOffer(Guid GameId, int Sector, string Commodity, string Side, int Quantity,
    long OpeningTotal, long Total, long Revision, int Round, DateTimeOffset ExpiresAt, string PlayerId = "local",
    BargainingTerms? Terms = null, Guid NegotiationId = default, bool Final = false, bool DealerRefused = false);

public sealed record DealerBargaining(int Sector, string Commodity, int Refusals = 0, DateTimeOffset? PausedUntil = null,
    TradeOffer? Offer = null, int? RequestRound = null, long? ProposedTotal = null, string? Message = null);

// These terms travel only inside the authenticated, encrypted offer token.
public sealed record BargainingTerms(int MaximumConcessionBasisPoints, int CounterStepPercent);

public interface ITradeOfferCodec
{
    string Protect(TradeOffer offer);
    TradeOffer Unprotect(string token);
}

public sealed record CounterofferRequest(Guid GameId, int Sector, string OfferToken, long ProposedTotal);

public static class BargainingRules
{
    public const int MaximumRounds = 3;

    public static BargainingTerms CreateTerms(Guid gameId, int sector, int mood)
    {
        if (mood is < 0 or > 150) throw new ArgumentOutOfRangeException(nameof(mood));
        // A stable planet temperament survives restarts; fresh offer mood prevents a fixed
        // percentage from working every time. Use explicit hashing rather than GetHashCode.
        var identity = FormattableString.Invariant($"bargaining-v1|{gameId:N}|{sector}");
        var temperament = SHA256.HashData(Encoding.UTF8.GetBytes(identity));
        var baseline = 125 + temperament[0] % 4 * 100;
        return new(baseline + mood - 75, 35 + temperament[1] % 31);
    }

    public static BargainingTerms ForMarket(BargainingTerms terms, StarTours.Domain.Market market) => !market.Managed ? terms
        : terms with { MaximumConcessionBasisPoints = 50 + (int)((long)(terms.MaximumConcessionBasisPoints - 50)
            * market.Stock * market.Stock / ((long)market.Capacity * market.Capacity)) };

    public static long ConcessionLimit(TradeOffer offer)
    {
        if (offer.Terms is { } terms && (terms.MaximumConcessionBasisPoints is < 50 or > 500 || terms.CounterStepPercent is < 30 or > 75))
            throw new StarTours.Domain.GameRuleException("invalid_offer", "This offer has invalid trading terms. Request a new offer.");
        var points = offer.Terms?.MaximumConcessionBasisPoints ?? 500; // Previously issued offers retain their original terms until expiry.
        return offer.Side == "buy"
            ? (long)decimal.Ceiling(offer.OpeningTotal * (10_000m - points) / 10_000m)
            : (long)Math.Min(long.MaxValue, decimal.Floor(offer.OpeningTotal * (10_000m + points) / 10_000m));
    }

    public static (long Total, bool Accepted) Respond(TradeOffer offer, long proposedTotal)
    {
        if (offer.Final || offer.Round >= MaximumRounds) throw new StarTours.Domain.GameRuleException("final_offer", "That's my final price. Accept this offer or request a fresh offer.");
        if (proposedTotal <= 0) throw new StarTours.Domain.GameRuleException("invalid_counteroffer", "Your proposed total must be a positive whole number of credits.");
        var buying = offer.Side == "buy";
        if (buying ? proposedTotal >= offer.Total : proposedTotal <= offer.Total)
            throw new StarTours.Domain.GameRuleException("invalid_counteroffer", buying ? "Offer a lower total when buying." : "Ask for a higher total when selling.");

        // A bounded concession prevents repeated negotiations from manufacturing arbitrary prices.
        var limit = ConcessionLimit(offer);
        if (buying ? proposedTotal >= limit : proposedTotal <= limit) return (proposedTotal, true);
        var nextRound = offer.Round + 1;
        if (nextRound == MaximumRounds) return (limit, false);
        var distance = Math.Abs(offer.Total - limit);
        var step = offer.Terms is null ? Math.Max(1, distance / 2)
            : Math.Max(1, (long)decimal.Ceiling(distance * (decimal)offer.Terms.CounterStepPercent / 100));
        return (buying ? Math.Max(limit, offer.Total - step) : Math.Min(limit, offer.Total + step), false);
    }
}
