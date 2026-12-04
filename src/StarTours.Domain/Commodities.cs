namespace StarTours.Domain;

public sealed record ProductionInput(string Commodity, int Quantity = 1);
public sealed record Commodity(string Id, string Name, string Description, int ExportPrice, int ImportPrice,
    int Storage, bool ConsumerGood, ProductionInput[] Inputs, int OutputPerBatch = 1);

public static class CommodityCatalog
{
    // Existing IDs remain stable so old cargo, receipts, and ledgers retain their meaning.
    public static IReadOnlyList<Commodity> All { get; } = Array.AsReadOnly<Commodity>([
        new("ore", "Ore", "Raw minerals extracted for refining and industry.", 20, 35, 320, false, []),
        new("water", "Water", "Essential for settlements, agriculture, and chemical plants.", 12, 22, 400, true, []),
        new("provisions", "Food", "Food grown for residents and medical production.", 25, 40, 260, true, [new("water")], 2),
        new("chemicals", "Chemicals", "Industrial feedstock made from minerals and water.", 40, 65, 220, false, [new("ore"), new("water")], 2),
        new("fuel", "Fuel", "Refined fuel for planetary transport and industrial plants.", 35, 55, 240, true, [new("chemicals")], 3),
        new("metals", "Metals", "Refined metal for components and heavy machinery.", 45, 72, 240, false, [new("ore"), new("fuel")], 3),
        new("electronics", "Electronics", "Precision components used by advanced manufacturers.", 80, 120, 160, false, [new("metals"), new("chemicals")], 2),
        new("equipment", "Machinery", "Industrial machines used and replaced by planetary industry.", 60, 90, 180, true, [new("metals"), new("electronics")], 4),
        new("medicine", "Medicine", "Medical supplies manufactured for planetary populations.", 100, 150, 140, true, [new("chemicals"), new("provisions")], 2),
        new("luxuries", "Luxury goods", "High-value consumer products for prosperous settlements.", 150, 220, 100, true, [new("electronics"), new("provisions")], 2)
    ]);
    public static Commodity Get(string id) => All.FirstOrDefault(c => c.Id == id)
        ?? throw new GameRuleException("invalid_commodity", "Choose a product listed in this exchange.");
}
