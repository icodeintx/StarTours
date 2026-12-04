using StarTours.Application;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using StarTours.Infrastructure;

namespace StarTours.Web;

public sealed record LiveLocation(Guid GameId, int Sector);
public sealed record LiveHint(Guid GameId, string Kind);
public sealed record LivePresence(Guid GameId, int Sector, string[] Pilots);

[Authorize]
public sealed class GameHub(LiveGameConnections live) : Hub
{
    // Clients cannot choose groups, sectors, or another pilot's location.
    public Task<LivePresence> Watch(string pilotId, Guid gameId) => live.Watch(
        Context.ConnectionId, Context.User!, pilotId, gameId, Context.Abort);
    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        await live.Remove(Context.ConnectionId);
        await base.OnDisconnectedAsync(exception);
    }
}

public sealed class LiveGameConnections(IHubContext<GameHub> hub, AccountService accounts,
    Func<string, SqliteGameStore> stores, TimeProvider clock) : IGameNotifications
{
    private sealed record Connection(string PilotId, string Name, string Stamp, Guid GameId, int Sector,
        DateTimeOffset SeenAt, Action Abort);
    private readonly Dictionary<string, Connection> connections = [];
    private readonly SemaphoreSlim gate = new(1, 1);
    public static string PilotGroup(Guid gameId, string pilotId) => $"game:{gameId:N}:pilot:{pilotId}";
    public static string SectorGroup(Guid gameId, int sector) => $"game:{gameId:N}:sector:{sector}";

    public async Task<LivePresence> Watch(string connectionId, ClaimsPrincipal principal, string pilotId, Guid gameId, Action abort)
    {
        await gate.WaitAsync();
        try
        {
            var id = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            var stamp = principal.FindFirstValue("security_stamp");
            var account = id is null || stamp is null ? null : accounts.ValidateSession(id, stamp);
            if (account is null || account.MustChangePassword || id != pilotId)
            { abort(); throw new HubException("session_expired"); }
            using var store = stores(id!);
            var snapshot = await store.Read(game => (Location: new LiveLocation(game.Universe.Id, game.Player.Sector),
                Visible: game.Contacts.Where(c => FleetService.Visible(game, c.Key, c.Value, clock.GetUtcNow())).Select(c => c.Key).ToHashSet()));
            var location = snapshot.Location;
            if (location.GameId != gameId) { abort(); throw new HubException("game_changed"); }
            var next = new Connection(id!, account.Username, stamp!, gameId, location.Sector, clock.GetUtcNow(), abort);
            connections.TryGetValue(connectionId, out var previous);
            await SetLocation(connectionId, previous, next);
            return new(gameId, location.Sector, connections.Values.Where(c => c.GameId == gameId && c.Sector == location.Sector &&
                c.SeenAt > clock.GetUtcNow().AddSeconds(-45) && (c.PilotId == id || snapshot.Visible.Contains(c.PilotId))).Select(c => c.Name).Distinct().Order(StringComparer.OrdinalIgnoreCase).ToArray());
        }
        finally { gate.Release(); }
    }

    private async Task SetLocation(string id, Connection? previous, Connection next)
    {
        var changed = previous is null || previous.GameId != next.GameId || previous.Sector != next.Sector;
        if (previous is not null && changed)
        {
            await hub.Groups.RemoveFromGroupAsync(id, PilotGroup(previous.GameId, previous.PilotId));
            await hub.Groups.RemoveFromGroupAsync(id, SectorGroup(previous.GameId, previous.Sector));
        }
        connections[id] = next;
        if (!changed) return;
        await hub.Groups.AddToGroupAsync(id, PilotGroup(next.GameId, next.PilotId));
        await hub.Groups.AddToGroupAsync(id, SectorGroup(next.GameId, next.Sector));
        if (previous is not null) await Hint(SectorGroup(previous.GameId, previous.Sector), previous.GameId, "presence");
        await Hint(SectorGroup(next.GameId, next.Sector), next.GameId, "presence");
    }

    private Task Hint(string group, Guid gameId, string kind) => hub.Clients.Group(group).SendAsync("Changed", new LiveHint(gameId, kind));
    public async Task Committed(CommitNotice notice)
    {
        await gate.WaitAsync();
        try
        {
            foreach (var affected in notice.AffectedPilots ?? [])
                await Hint(PilotGroup(notice.GameId, affected), notice.GameId, "pilot");
            await Hint(SectorGroup(notice.GameId, notice.Sector), notice.GameId, "presence");
            // Read current committed location: another request may have committed since this hint.
            using var store = stores(notice.PilotId);
            var location = await store.Read(game => new LiveLocation(game.Universe.Id, game.Player.Sector));
            foreach (var pair in connections.Where(p => p.Value.PilotId == notice.PilotId).ToArray())
                await SetLocation(pair.Key, pair.Value, pair.Value with { GameId = location.GameId, Sector = location.Sector });
            await Hint(PilotGroup(notice.GameId, notice.PilotId), notice.GameId, "pilot");
            if (notice.MarketChanged) await Hint(SectorGroup(notice.GameId, notice.Sector), notice.GameId, "market");
        }
        finally { gate.Release(); }
    }

    public async Task Remove(string id)
    {
        await gate.WaitAsync();
        try { await RemoveCore(id); }
        finally { gate.Release(); }
    }
    private async Task RemoveCore(string id)
    {
        if (!connections.Remove(id, out var previous)) return;
        previous.Abort();
        await hub.Groups.RemoveFromGroupAsync(id, PilotGroup(previous.GameId, previous.PilotId));
        await hub.Groups.RemoveFromGroupAsync(id, SectorGroup(previous.GameId, previous.Sector));
        await Hint(SectorGroup(previous.GameId, previous.Sector), previous.GameId, "presence");
    }
    public async Task Expire()
    {
        await gate.WaitAsync();
        try
        {
            foreach (var pair in connections.ToArray())
            {
                var c = pair.Value;
                var account = accounts.ValidateSession(c.PilotId, c.Stamp);
                if (c.SeenAt <= clock.GetUtcNow().AddSeconds(-45) || account is null || account.MustChangePassword)
                    await RemoveCore(pair.Key);
            }
        }
        finally { gate.Release(); }
    }
    public async Task DisconnectPilot(string pilotId)
    {
        await gate.WaitAsync();
        try { foreach (var pair in connections.Where(p => p.Value.PilotId == pilotId).ToArray()) await RemoveCore(pair.Key); }
        finally { gate.Release(); }
    }
}

public sealed class PresenceExpiryService(LiveGameConnections live, ILogger<PresenceExpiryService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try { await live.Expire(); }
            catch (Exception error) { logger.LogWarning(error, "Live presence expiry failed"); }
        }
    }
}
