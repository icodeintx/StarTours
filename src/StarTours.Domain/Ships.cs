namespace StarTours.Domain;

public sealed record ShipHull(string Id, string Name, int StartingHolds, int MaximumHolds,
    long Price, int HoldPrice, int JumpEnergy, int RecoveryMinutes,
    string Role = "", string Description = "")
{
    public int FighterCapacity => Id switch { "courier" => 20, "pathfinder" => 35, "hauler" => 60, "voyager" => 50, "merchant" => 120, "argosy" => 240, "leviathan" => 450, "atlas" => 800, _ => 0 };
    public int MarineCapacity => FighterCapacity / 2;
    public int EquipmentSlots => Id switch { "courier" => 4, "pathfinder" => 6, "hauler" => 5, "voyager" => 8, "merchant" => 8, "argosy" => 10, "leviathan" => 12, "atlas" => 14, _ => 0 };
    public int Signature => Id switch { "courier" => 1, "pathfinder" => 1, "hauler" => 3, "voyager" => 2, "merchant" => 4, "argosy" => 5, "leviathan" => 7, "atlas" => 9, _ => 10 };
}

public static class ShipCatalog
{
    public static IReadOnlyList<ShipHull> Hulls { get; } = Array.AsReadOnly<ShipHull>([
        new("courier", "Courier", 20, 40, 2_500, 250, 1, 5,
            "Light courier", "A compact independent trader. Low jump costs leave room to learn the trade."),
        new("pathfinder", "Pathfinder", 30, 60, 15_000, 400, 1, 3,
            "Exploration ship", "A slender long-range scout that recovers travel energy quickly."),
        new("hauler", "Hauler", 60, 120, 20_000, 300, 2, 5,
            "Cargo transport", "A dependable twin-pod transport built for a captain's first serious trading runs."),
        new("voyager", "Voyager", 45, 90, 35_000, 500, 1, 2,
            "Fast expedition ship", "Premium drives and a light frame favor frequent travel over bulk cargo."),
        new("merchant", "Merchant", 90, 180, 55_000, 350, 2, 4,
            "Medium freighter", "A balanced merchant vessel with a broad cargo deck and efficient cruising drives."),
        new("argosy", "Argosy", 140, 280, 110_000, 400, 3, 4,
            "Heavy freighter", "A modular freight carrier for established captains moving substantial loads."),
        new("leviathan", "Leviathan", 240, 480, 250_000, 450, 4, 5,
            "Bulk carrier", "A massive industrial hull with deep cargo bays and a substantial appetite for energy."),
        new("atlas", "Atlas", 400, 800, 600_000, 550, 5, 6,
            "Superfreighter", "A towering freight platform. Exceptional carrying capacity demands deliberate travel planning.")
    ]);

    public static ShipHull Get(string id) => Hulls.FirstOrDefault(h => h.Id == id)
        ?? throw new GameRuleException("unknown_hull", "Choose a hull from Terra's shipyard catalog.");
}
