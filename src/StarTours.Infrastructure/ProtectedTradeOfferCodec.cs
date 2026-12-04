using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using StarTours.Application;
using StarTours.Domain;

namespace StarTours.Infrastructure;

public sealed class ProtectedTradeOfferCodec(IDataProtectionProvider provider, TimeProvider clock) : ITradeOfferCodec
{
    private readonly IDataProtector protector = provider.CreateProtector("StarTours.PlanetaryTradeOffer.v1");

    public string Protect(TradeOffer offer) => protector.Protect(JsonSerializer.Serialize(offer));

    public TradeOffer Unprotect(string token)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 4096)
            throw new GameRuleException("invalid_offer", "This offer is invalid. Request a new offer.");
        TradeOffer? offer;
        try { offer = JsonSerializer.Deserialize<TradeOffer>(protector.Unprotect(token)); }
        catch (Exception error) when (error is CryptographicException or JsonException or FormatException)
        { throw new GameRuleException("invalid_offer", "This offer could not be verified. Request a new offer."); }
        if (offer is null) throw new GameRuleException("invalid_offer", "This offer is invalid. Request a new offer.");
        if (clock.GetUtcNow() >= offer.ExpiresAt) throw new GameRuleException("offer_expired", "This offer has expired. Request a new offer.");
        return offer;
    }
}
