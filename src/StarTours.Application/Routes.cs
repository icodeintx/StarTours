using StarTours.Domain;

namespace StarTours.Application;

public sealed record RouteRequest(Guid GameId, int Destination);
public sealed record RouteStepRequest(Guid GameId, Guid RequestId, int Origin, int Destination, string HullId);
public sealed record RoutePreview(Guid GameId, int Origin, int Destination, int[] Sectors, int JumpCount,
    int EnergyCost, int AvailableEnergy, bool RequiresLaunch, string HullId);

public static class RoutePlanner
{
    public static RoutePreview Preview(GameDocument game, RouteRequest request, DateTimeOffset now)
    {
        if (request.GameId != game.Universe.Id)
            throw new GameRuleException("game_changed", "A new universe has begun. Preview a new route.");
        var player = game.Player;
        if (!player.Discovered.Contains(request.Destination))
            throw new GameRuleException("unknown_destination", "Auto-navigation requires a discovered destination.");
        var parents = new Dictionary<int, int> { [player.Sector] = player.Sector };
        var queue = new Queue<int>();
        queue.Enqueue(player.Sector);
        while (queue.TryDequeue(out var sector) && !parents.ContainsKey(request.Destination))
        {
            foreach (var neighbor in game.Universe.GetSector(sector).Neighbors.Order())
            {
                if (!player.Discovered.Contains(neighbor) || !parents.TryAdd(neighbor, sector)) continue;
                queue.Enqueue(neighbor);
            }
        }
        if (!parents.ContainsKey(request.Destination))
            throw new GameRuleException("no_known_route", "No route exists through discovered sectors. Explore a connected path first.");
        var path = new List<int> { request.Destination };
        while (path[^1] != player.Sector) path.Add(parents[path[^1]]);
        path.Reverse();
        var energy = new Player { HullId = player.HullId, Energy = player.Energy, EnergyAt = player.EnergyAt };
        energy.RecoverEnergy(now);
        return new(game.Universe.Id, player.Sector, request.Destination, path.ToArray(), path.Count - 1,
            (path.Count - 1) * player.Hull.JumpEnergy, energy.Energy, player.Landed && path.Count > 1, player.HullId);
    }
}
