using StarTours.Domain;

namespace StarTours.Application;

public sealed record MapWindow(Guid GameId, double X, double Y, double Width, double Height);
public sealed record MapWindowView(Guid GameId, MapView Map);

public static class MapViewport
{
    public const int Limit = 200;

    public static MapWindowView View(GameDocument game, MapWindow window)
    {
        if (window.GameId != game.Universe.Id)
            throw new GameRuleException("game_changed", "A new universe has begun. Refresh your navigation.");
        if (!double.IsFinite(window.X) || !double.IsFinite(window.Y) ||
            !double.IsFinite(window.Width) || !double.IsFinite(window.Height) ||
            Math.Abs(window.X) > 100_000 || Math.Abs(window.Y) > 100_000 ||
            window.Width is <= 0 or > 100_000 || window.Height is <= 0 or > 100_000)
            throw new GameRuleException("invalid_map_window", "Choose a finite, positive map window.");

        // Only discoveries and their immediate frontier belong to this pilot's map.
        var known = game.Player.Discovered.SelectMany(n => game.Universe.GetSector(n).Neighbors.Append(n)).Distinct();
        // Reserve space for the ship and every legal jump, even outside the requested window.
        var pinned = game.Universe.GetSector(game.Player.Sector).Neighbors.Append(game.Player.Sector).ToHashSet();
        var remaining = Limit - pinned.Count;
        var candidates = known.Where(n => !pinned.Contains(n)).Select(game.Universe.GetSector)
            .Where(s => Math.Abs(s.X - window.X) <= window.Width / 2 && Math.Abs(s.Y - window.Y) <= window.Height / 2)
            .OrderBy(s => Math.Pow(s.X - window.X, 2) + Math.Pow(s.Y - window.Y, 2)).ThenBy(s => s.Number)
            .Take(remaining + 1).ToArray();
        var sectors = pinned.Select(game.Universe.GetSector).Concat(candidates.Take(remaining)).Select(s => new MapSector(s.Number,
            game.Player.Discovered.Contains(s.Number) ? s.Name : null, null,
            game.Player.Discovered.Contains(s.Number), s.Number == game.Player.Sector, s.X, s.Y)).ToArray();
        var visible = sectors.Select(s => s.Number).ToHashSet();
        var edges = sectors.Where(s => s.Visited).SelectMany(s => game.Universe.GetSector(s.Number).Neighbors
            .Where(visible.Contains).Select(n => new MapEdge(Math.Min(s.Number, n), Math.Max(s.Number, n))))
            .Distinct().ToArray();
        return new(game.Universe.Id, new(sectors, edges, candidates.Length > remaining));
    }
}
