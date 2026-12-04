namespace StarTours.Application;

public sealed record MarketNote(int Sector, string Planet, string Commodity, string Side, int UnitPrice, int Stock, int Capacity, DateTimeOffset RecordedAt);
public sealed record MarketNotePage(Guid GameId, string Commodity, MarketNote[] Notes, int? NextAfterSector);
public sealed record RecordMarketNotes(Guid GameId);
