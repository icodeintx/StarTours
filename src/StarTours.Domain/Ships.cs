namespace StarTours.Domain;

public sealed record ShipHull(string Id, string Name, int StartingHolds, int MaximumHolds,
    long Price, int HoldPrice, int JumpEnergy, int RecoveryMinutes);

public static class ShipCatalog
{
    public static IReadOnlyList<ShipHull> Hulls { get; } = Array.AsReadOnly<ShipHull>([
        new("courier", "Courier", 20, 40, 2_500, 250, 1, 5),
        new("hauler", "Hauler", 60, 120, 20_000, 300, 2, 5),
        new("pathfinder", "Pathfinder", 30, 60, 15_000, 400, 1, 3)
    ]);

    public static ShipHull Get(string id) => Hulls.FirstOrDefault(h => h.Id == id)
        ?? throw new GameRuleException("unknown_hull", "Choose a Courier, Hauler, or Pathfinder.");
}
