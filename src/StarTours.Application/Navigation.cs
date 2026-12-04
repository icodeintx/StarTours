using StarTours.Domain;

namespace StarTours.Application;

public sealed class GameDocument
{
    public string PlayerId { get; set; } = "local";
    public required Universe Universe { get; set; }
    public required Player Player { get; set; }
    public Dictionary<Guid, CommandReceipt> CommandReceipts { get; set; } = [];
    public Dictionary<string, Market> Markets { get; set; } = new(StringComparer.Ordinal);
    public List<TradeRecord> Trades { get; set; } = [];
    public Dictionary<(int Sector, string Commodity), DealerBargaining> Bargaining { get; set; } = [];
    public Dictionary<string, Player> Contacts { get; set; } = [];
    public HashSet<string> ChangedContacts { get; set; } = [];
    public static GameDocument Create(int sectors, int seed, DateTimeOffset now)
    {
        var player = new Player { EnergyAt = now, Vessel = new() { ProtectionUntil = now.AddHours(2) } };
        player.AddEvent(now, "Navigation online. Welcome to Sol Anchorage, Captain.");
        return new GameDocument { Universe = UniverseGenerator.Generate(sectors, seed, now), Player = player };
    }
}

public sealed record JumpRequest(Guid GameId, Guid RequestId, int Destination);
public sealed record FlightRequest(Guid GameId, Guid RequestId, int Sector);
public sealed record CommandReceipt(int Destination, string Action, string Fingerprint = "");
public sealed record ResetRequest(Guid GameId, int SectorCount, string Confirmation);
public sealed record MapSector(int Number, string? Name, Planet? Planet, bool Visited, bool Current, double X, double Y);
public sealed record MapEdge(int From, int To);
public sealed record MapView(MapSector[] Sectors, MapEdge[] Connections, bool Truncated);
public sealed record SectorView(int Number, string Name, Planet? Planet, int[] Neighbors);
public sealed record GameView(Guid GameId, DateTimeOffset StartedAt, int SectorCount, int Seed, SectorView Sector,
    long Credits, int Capacity, int Energy, DateTimeOffset? NextEnergyAt, int DiscoveredCount, bool Landed, bool CanTrade,
    int UsedHolds, CargoView[] Cargo, MarketView[] Markets, MapView Map, PlayerEvent[] Events, ShipView Ship, ShipyardView Shipyard, TutorialView Tutorial,
    IReadOnlyList<Commodity> Commodities, bool ProductionEconomy);

public interface IGameStore
{
    Task<T> Read<T>(Func<GameDocument, T> read, CancellationToken cancellationToken = default);
    Task<T> Update<T>(Func<GameDocument, T> update, CancellationToken cancellationToken = default);
    Task<GameView> Reset(ResetRequest request, DateTimeOffset now, CancellationToken cancellationToken = default);
    Task<EventPage> Events(Guid gameId, long? before, int limit, CancellationToken cancellationToken = default);
    Task<StandingsView> Standings(Guid? gameId = null, CancellationToken cancellationToken = default);
    Task<MarketNotePage> MarketNotes(Guid gameId, string commodity, int afterSector = 0, int limit = 50, CancellationToken cancellationToken = default);
}

public sealed class NavigationService(IGameStore store, TimeProvider clock)
{
    public Task<GameView> State(CancellationToken cancellationToken) => store.Read(game => View(game, clock.GetUtcNow()), cancellationToken);
    public Task<MapWindowView> MapWindow(MapWindow window, CancellationToken cancellationToken = default) =>
        store.Read(game => MapViewport.View(game, window), cancellationToken);
    public Task<RoutePreview> Route(RouteRequest request, CancellationToken cancellationToken = default) =>
        store.Read(game => RoutePlanner.Preview(game, request, clock.GetUtcNow()), cancellationToken);

    public Task<GameView> RouteStep(RouteStepRequest request, CancellationToken cancellationToken = default) => Execute(
        request.GameId, request.RequestId, request.Destination, "jump", game =>
        {
            if (game.Player.Sector != request.Origin || game.Player.HullId != request.HullId)
                throw new GameRuleException("route_changed", "Your ship or location changed. Preview a new route.");
            if (!game.Player.Discovered.Contains(request.Destination))
                throw new GameRuleException("unknown_destination", "Auto-navigation can only use discovered sectors.");
            game.Player.Jump(game.Universe, request.Destination, clock.GetUtcNow());
        }, cancellationToken, System.Text.Json.JsonSerializer.Serialize(new { request.Origin, request.Destination, request.HullId }));

    public Task<GameView> Jump(JumpRequest request, CancellationToken cancellationToken) => Execute(
        request.GameId, request.RequestId, request.Destination, "jump",
        game => game.Player.Jump(game.Universe, request.Destination, clock.GetUtcNow()), cancellationToken);

    public Task<GameView> Land(FlightRequest request, CancellationToken cancellationToken) => Execute(
        request.GameId, request.RequestId, request.Sector, "land", game =>
        {
            RequireCurrentSector(game, request.Sector);
            game.Player.Land(game.Universe, clock.GetUtcNow());
        }, cancellationToken);

    public Task<GameView> Launch(FlightRequest request, CancellationToken cancellationToken) => Execute(
        request.GameId, request.RequestId, request.Sector, "launch", game =>
        {
            RequireCurrentSector(game, request.Sector);
            game.Player.Launch(game.Universe, clock.GetUtcNow());
        }, cancellationToken);

    private static void RequireCurrentSector(GameDocument game, int sector)
    {
        if (game.Player.Sector != sector)
            throw new GameRuleException("location_changed", "Your ship has moved. Refresh its location before landing or launching.");
    }

    private Task<GameView> Execute(Guid gameId, Guid requestId, int target, string action, Action<GameDocument> mutation,
        CancellationToken cancellationToken, string fingerprint = "") => store.Update(game =>
    {
        if (gameId != game.Universe.Id) throw new GameRuleException("game_changed", "A new universe has begun. Refresh your navigation.");
        if (requestId == Guid.Empty) throw new GameRuleException("invalid_request", "A request ID is required.");
        if (game.CommandReceipts.TryGetValue(requestId, out var receipt))
        {
            if (receipt.Destination != target || receipt.Action != action || receipt.Fingerprint != fingerprint)
                throw new GameRuleException("request_reused", "That request ID was already used for another command.");
            return View(game, clock.GetUtcNow());
        }
        // This first development store bounds receipts by rejecting additional commands, never by replaying evicted IDs.
        if (game.CommandReceipts.Count >= 50_000) throw new GameRuleException("receipt_limit", "This development game's command limit is reached. Start a new game.");
        var previousSector = game.Player.Sector;
        mutation(game);
        if (previousSector != game.Player.Sector)
        {
            // Markets belong to the destination; never carry the previous planet's stock into it.
            game.Markets.Clear();
        }
        game.CommandReceipts.Add(requestId, new CommandReceipt(target, action, fingerprint));
        return View(game, clock.GetUtcNow());
    }, cancellationToken);

    public static GameView View(GameDocument game, DateTimeOffset now)
    {
        // Views never mutate the stored document, even when calculating recovered energy.
        var energy = new Player { HullId = game.Player.HullId, Energy = game.Player.Energy, EnergyAt = game.Player.EnergyAt };
        energy.RecoverEnergy(now);
        var sector = game.Universe.GetSector(game.Player.Sector);
        return new GameView(game.Universe.Id, game.Universe.StartedAt, game.Universe.Sectors.Length, game.Universe.Seed,
            new SectorView(sector.Number, sector.Name, sector.Planet, sector.Neighbors), game.Player.Credits,
            game.Player.Capacity, energy.Energy, energy.Energy < 100 ? energy.EnergyAt.AddMinutes(game.Player.Hull.RecoveryMinutes) : null,
            game.Player.Discovered.Count, game.Player.Landed, game.Player.Landed && sector.Planet is not null,
            game.Player.UsedHolds, game.Player.Cargo.OrderBy(x => x.Key).Select(x => new CargoView(x.Key, x.Value)).ToArray(),
            game.Player.Landed && sector.Planet is not null ? game.Markets.Values.Select(x => x.At(now))
                .Select(x => new MarketView(x.Commodity, x.SellsToPlayer ? "buy" : "sell", x.Stock, x.PriceAt(x.Stock), MarketRules.Maximum(game.Player, x),
                    x.Capacity, x.Rate * (x.Managed && x.SellsToPlayer ? CommodityCatalog.Get(x.Commodity).OutputPerBatch : 1),
                    PlanetEconomy.Activity(x, game.Markets), x.SellsToPlayer ? CommodityCatalog.Get(x.Commodity).Inputs : [])).ToArray() : [],
            Map(game), game.Player.Events.TakeLast(12).Reverse().ToArray(),
            new(game.Player.HullId, game.Player.Hull.Name, game.Player.Hull.MaximumHolds, game.Player.Hull.JumpEnergy, game.Player.Hull.RecoveryMinutes,
                game.Player.ShipName, game.Player.CenterMapOnArrival, game.Player.ShipNameAssigned, game.Player.Vessel.Destroyed, game.Player.Vessel.Integrity),
            new(game.Player.Landed && game.Player.Sector == 1, ShipCatalog.Hulls), ProgressionRules.Tutorial(game, now),
            CommodityCatalog.All, game.Universe.GenerationVersion >= 5);
    }

    private static MapView Map(GameDocument game)
    {
        // Prioritize current-sector neighbors, then breadth-first known space. Cap response/rendering at 80 nodes.
        const int limit = 80;
        var seen = new HashSet<int>();
        var queue = new Queue<int>();
        queue.Enqueue(game.Player.Sector);
        while (queue.TryDequeue(out var number) && seen.Count < limit)
        {
            if (!seen.Add(number) || !game.Player.Discovered.Contains(number)) continue;
            foreach (var neighbor in game.Universe.GetSector(number).Neighbors)
                if (!seen.Contains(neighbor)) queue.Enqueue(neighbor);
        }
        var visible = seen.Order().Select(number =>
        {
            var item = game.Universe.GetSector(number);
            var visited = game.Player.Discovered.Contains(number);
            return new MapSector(number, visited ? item.Name : null, visited ? item.Planet : null, visited,
                number == game.Player.Sector, item.X, item.Y);
        }).ToArray();
        var edges = visible.Where(x => x.Visited).SelectMany(x => game.Universe.GetSector(x.Number).Neighbors
            .Where(seen.Contains).Select(n => new MapEdge(Math.Min(x.Number, n), Math.Max(x.Number, n))))
            .Distinct().ToArray();
        var knownCount = game.Player.Discovered.SelectMany(n => game.Universe.GetSector(n).Neighbors.Append(n)).Distinct().Count();
        return new MapView(visible, edges, knownCount > visible.Length);
    }
}
