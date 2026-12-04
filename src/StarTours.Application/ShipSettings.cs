using StarTours.Domain;

namespace StarTours.Application;

public sealed record ShipSettingsRequest(Guid GameId, string? Name, bool CenterMapOnArrival);

public sealed class ShipSettingsService(IGameStore store, TimeProvider clock)
{
    public Task<GameView> Save(ShipSettingsRequest request, CancellationToken ct = default) => store.Update(game =>
    {
        if (request.GameId != game.Universe.Id)
            throw new GameRuleException("game_changed", "A new universe has begun. Refresh before saving ship settings.");
        if (request.Name is null && game.Player.ShipNameAssigned)
        {
            game.Player.CenterMapOnArrival = request.CenterMapOnArrival;
            return NavigationService.View(game, clock.GetUtcNow());
        }
        if (request.Name is null || request.Name.Length > 128 || request.Name.Any(char.IsControl))
            throw new GameRuleException("invalid_ship_name", "Use a ship name of up to 32 characters without control characters.");
        var name = string.Join(' ', request.Name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (name.Length is < 1 or > 32)
            throw new GameRuleException("invalid_ship_name", "Choose a ship name of 1 to 32 characters.");
        if (game.Player.ShipNameAssigned && name != game.Player.ShipName)
            throw new GameRuleException("ship_name_locked", "Your ship name is permanent for this game. It can only be chosen again after a universe reset.");
        game.Player.ShipName = name;
        game.Player.ShipNameAssigned = true;
        game.Player.CenterMapOnArrival = request.CenterMapOnArrival;
        return NavigationService.View(game, clock.GetUtcNow());
    }, ct);
}
