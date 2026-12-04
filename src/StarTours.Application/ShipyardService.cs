using StarTours.Domain;

namespace StarTours.Application;

public sealed record ShipyardQuoteRequest(Guid GameId, string Action, string HullId, int Quantity);
public sealed record ShipyardQuote(Guid GameId, string Action, string HullId, int Quantity,
    string ExpectedHull, int ExpectedCapacity, long ExpectedTotal, int ResultingCapacity);
public sealed record ShipyardRequest(Guid GameId, Guid RequestId, string Action, string HullId, int Quantity,
    string ExpectedHull, int ExpectedCapacity, long ExpectedTotal);
public sealed record ShipView(string HullId, string Name, int MaximumHolds, int JumpEnergy, int RecoveryMinutes,
    string CustomName = "", bool CenterMapOnArrival = true, bool NameAssigned = false);
public sealed record ShipyardView(bool Available, IReadOnlyList<ShipHull> Hulls);

public sealed class ShipyardService(IGameStore store, TimeProvider clock)
{
    public Task<ShipyardQuote> Quote(ShipyardQuoteRequest request, CancellationToken ct = default) =>
        store.Read(game => Preview(game, request), ct);

    private static ShipyardQuote Preview(GameDocument game, ShipyardQuoteRequest request)
    {
        if (request.GameId != game.Universe.Id)
            throw new GameRuleException("game_changed", "A new universe has begun. Refresh your shipyard.");
        var player = game.Player;
        if (!player.Landed || player.Sector != 1)
            throw new GameRuleException("shipyard_required", "Land on Terra in sector 1 to visit the shipyard.");
        var hull = ShipCatalog.Get(request.HullId);
        int capacity;
        long total;
        if (request.Action == "upgrade")
        {
            if (hull.Id != player.HullId || request.Quantity < 1 || request.Quantity > hull.MaximumHolds - player.Capacity)
                throw new GameRuleException("invalid_upgrade", "Choose an upgrade within your current hull's cargo limit.");
            capacity = player.Capacity + request.Quantity;
            total = (long)request.Quantity * hull.HoldPrice;
        }
        else if (request.Action == "purchase")
        {
            if (request.Quantity != 1 || player.HullId == hull.Id)
                throw new GameRuleException("invalid_purchase", "Choose a different hull to purchase.");
            capacity = hull.StartingHolds;
            total = hull.Price;
        }
        else throw new GameRuleException("invalid_action", "Choose a ship purchase or cargo upgrade.");
        if (player.UsedHolds > capacity)
            throw new GameRuleException("cargo_would_not_fit", "Sell enough cargo before switching to this ship. Cargo cannot be discarded by a ship purchase.");
        if (player.Credits < total)
            throw new GameRuleException("insufficient_credits", "You do not have enough credits for this shipyard order.");
        return new(game.Universe.Id, request.Action, hull.Id, request.Quantity, player.HullId, player.Capacity, total, capacity);
    }

    public Task<GameView> Buy(ShipyardRequest request, CancellationToken ct = default) => store.Update(game =>
    {
        if (request.GameId != game.Universe.Id)
            throw new GameRuleException("game_changed", "A new universe has begun. Refresh your shipyard.");
        if (request.RequestId == Guid.Empty) throw new GameRuleException("invalid_request", "A request ID is required.");
        var fingerprint = System.Text.Json.JsonSerializer.Serialize(request with { RequestId = Guid.Empty });
        if (game.CommandReceipts.TryGetValue(request.RequestId, out var receipt))
        {
            if (receipt.Action != "shipyard" || receipt.Fingerprint != fingerprint)
                throw new GameRuleException("request_reused", "That request ID was already used for another command.");
            return NavigationService.View(game, clock.GetUtcNow());
        }
        if (game.CommandReceipts.Count >= 50_000)
            throw new GameRuleException("receipt_limit", "This development game's command limit is reached. Start a new game.");
        if (game.Player.HullId != request.ExpectedHull || game.Player.Capacity != request.ExpectedCapacity)
            throw new GameRuleException("ship_changed", "Your ship has changed. Request a new shipyard preview.");
        var quote = Preview(game, new(request.GameId, request.Action, request.HullId, request.Quantity));
        if (quote.ExpectedTotal != request.ExpectedTotal)
            throw new GameRuleException("price_changed", "The price has changed. Request a new shipyard preview.");
        var now = clock.GetUtcNow();
        // Settle recovery at the old hull's rate; a change cannot retroactively earn energy.
        game.Player.RecoverEnergy(now);
        if (game.Player.HullId != quote.HullId) game.Player.EnergyAt = now;
        game.Player.HullId = quote.HullId;
        game.Player.Capacity = quote.ResultingCapacity;
        game.Player.Credits -= quote.ExpectedTotal;
        if (game.Player.TutorialFlags == 31) game.Player.TutorialFlags = 63;
        game.Player.AddEvent(now, $"Terra shipyard: {game.Player.Hull.Name}, {quote.ResultingCapacity} holds. Paid {quote.ExpectedTotal:N0} CR.");
        game.CommandReceipts.Add(request.RequestId, new(1, "shipyard", fingerprint));
        return NavigationService.View(game, now);
    }, ct);
}
