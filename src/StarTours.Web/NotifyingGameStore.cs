using StarTours.Application;

namespace StarTours.Web;

// Notification delivery is deliberately outside the store transaction. A failed hint must
// never turn a committed purchase into an HTTP error or cause the caller to replay it.
public sealed record CommitNotice(Guid GameId, string PilotId, int Sector, bool MarketChanged, string[]? AffectedPilots = null);
public interface IGameNotifications { Task Committed(CommitNotice notice); }

public sealed class NotifyingGameStore(IGameStore inner, IGameNotifications notifications,
    ILogger<NotifyingGameStore> logger) : IGameStore, IDisposable
{
    public Task<T> Read<T>(Func<GameDocument, T> read, CancellationToken ct = default) => inner.Read(read, ct);
    public Task<MarketNotePage> MarketNotes(Guid gameId, string commodity, int afterSector = 0, int limit = 50, CancellationToken ct = default) =>
        inner.MarketNotes(gameId, commodity, afterSector, limit, ct);
    public async Task<T> Update<T>(Func<GameDocument, T> update, CancellationToken ct = default)
    {
        CommitNotice? notice = null;
        var result = await inner.Update(game =>
        {
            var receipts = game.CommandReceipts.Count;
            var trades = game.Trades.Count;
            var dismissed = game.Player.TutorialDismissed;
            var settings = (game.Player.ShipName, game.Player.CenterMapOnArrival);
            var vessel = System.Text.Json.JsonSerializer.Serialize(game.Player.Vessel);
            var value = update(game);
            if (receipts != game.CommandReceipts.Count || trades != game.Trades.Count || dismissed != game.Player.TutorialDismissed ||
                settings != (game.Player.ShipName, game.Player.CenterMapOnArrival) || vessel != System.Text.Json.JsonSerializer.Serialize(game.Player.Vessel) || game.ChangedContacts.Count > 0)
                notice = new(game.Universe.Id, game.PlayerId, game.Player.Sector, trades != game.Trades.Count,
                    game.ChangedContacts.Where(id => !id.StartsWith("npc:", StringComparison.Ordinal)).ToArray());
            return value;
        }, ct);
        if (notice is not null)
        {
            try { await notifications.Committed(notice); }
            catch (Exception error) { logger.LogWarning(error, "Live update delivery failed after game commit"); }
        }
        return result;
    }
    public Task<GameView> Reset(ResetRequest request, DateTimeOffset now, CancellationToken ct = default) => inner.Reset(request, now, ct);
    public Task<EventPage> Events(Guid gameId, long? before, int limit, CancellationToken ct = default) => inner.Events(gameId, before, limit, ct);
    public Task<StandingsView> Standings(Guid? gameId = null, CancellationToken ct = default) => inner.Standings(gameId, ct);
    public void Dispose() => (inner as IDisposable)?.Dispose();
}
