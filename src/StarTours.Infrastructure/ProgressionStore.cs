using System.Globalization;
using System.Text.Json;
using StarTours.Application;
using StarTours.Domain;

namespace StarTours.Infrastructure;

public sealed partial class SqliteGameStore
{
    private Standing[] RankPilots(Microsoft.Data.Sqlite.SqliteConnection connection, Microsoft.Data.Sqlite.SqliteTransaction transaction, Guid gameId)
    {
        var pilots = new List<(string Id, string Name, Player Player)>();
        using (var query = Command(connection, transaction, """
            SELECT p.player_id,COALESCE(a.username,'Local Captain'),p.credits,p.capacity,p.hull_id
            FROM player_state p LEFT JOIN accounts a ON a.id=p.player_id WHERE p.game_id=$game
            """, ("$game", gameId.ToString())))
        using (var rows = query.ExecuteReader())
            while (rows.Read()) pilots.Add((rows.GetString(0), rows.GetString(1), new Player { Credits = rows.GetInt64(2), Capacity = rows.GetInt32(3), HullId = rows.GetString(4) }));
        var byId = pilots.ToDictionary(p => p.Id, p => p.Player, StringComparer.Ordinal);
        using (var query = Command(connection, transaction, "SELECT player_id,commodity,quantity FROM cargo WHERE game_id=$game", ("$game", gameId.ToString())))
        using (var rows = query.ExecuteReader())
            while (rows.Read()) byId[rows.GetString(0)].Cargo.Add(rows.GetString(1), rows.GetInt32(2));
        using (var query = Command(connection, transaction, "SELECT player_id,state FROM vessel_state WHERE game_id=$game", ("$game", gameId.ToString())))
        using (var rows = query.ExecuteReader())
            while (rows.Read()) if (byId.TryGetValue(rows.GetString(0), out var owner))
                owner.Vessel = JsonSerializer.Deserialize<VesselState>(rows.GetString(1)) ?? throw new InvalidDataException("Invalid vessel state.");
        return pilots.Select(p => ProgressionRules.Value(p.Player) with { Pilot = p.Name, PilotId = p.Id })
            .OrderByDescending(p => p.NetWorth).ThenBy(p => p.Pilot, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.PilotId, StringComparer.Ordinal)
            .Select((p, index) => p with { Rank = index + 1 }).ToArray();
    }

    public async Task<EventPage> Events(Guid gameId, long? before, int limit, CancellationToken cancellationToken = default)
    {
        if (limit is < 1 or > 100 || before is <= 0)
            throw new GameRuleException("invalid_page", "Choose 1 to 100 events and a positive cursor.");
        await gate.WaitAsync(cancellationToken);
        try
        {
            using var connection = Open();
            Initialize(connection);
            using var transaction = connection.BeginTransaction(deferred: true);
            using var active = Command(connection, transaction, "SELECT game_id FROM active_game WHERE singleton=1");
            if (active.ExecuteScalar()?.ToString() != gameId.ToString())
                throw new GameRuleException("game_changed", "A new universe has begun. Refresh the log.");
            using var select = Command(connection, transaction, """
                SELECT sequence,happened_at,message FROM event_history
                WHERE game_id=$game AND player_id=$pilot AND ($before IS NULL OR sequence < $before)
                ORDER BY sequence DESC LIMIT $limit
                """, ("$game", gameId.ToString()), ("$before", (object?)before ?? DBNull.Value), ("$limit", limit + 1));
            using var rows = select.ExecuteReader();
            var items = new List<HistoryItem>();
            while (rows.Read()) items.Add(new(rows.GetInt64(0), DateTimeOffset.Parse(rows.GetString(1), CultureInfo.InvariantCulture), rows.GetString(2)));
            rows.Close();
            var hasMore = items.Count > limit;
            if (hasMore) items.RemoveAt(items.Count - 1);
            cancellationToken.ThrowIfCancellationRequested();
            transaction.Commit();
            return new(gameId, items.ToArray(), hasMore ? items[^1].Sequence : null);
        }
        finally { gate.Release(); }
    }

    public async Task<StandingsView> Standings(Guid? gameId = null, CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            using var connection = Open();
            Initialize(connection);
            using var transaction = connection.BeginTransaction(deferred: true);
            var game = Load(connection, transaction);
            StandingsView result;
            if (gameId is null || gameId == game.Universe.Id)
                result = new(game.Universe.Id, false, clock.GetUtcNow(), RankPilots(connection, transaction, game.Universe.Id));
            else
            {
                using var select = Command(connection, transaction, "SELECT snapshot FROM final_standings WHERE game_id=$game", ("$game", gameId.Value.ToString()));
                var json = select.ExecuteScalar()?.ToString()
                    ?? throw new GameRuleException("standings_not_found", "No archived standings exist for that game.");
                result = JsonSerializer.Deserialize<StandingsView>(json) ?? throw new InvalidDataException("Invalid standings snapshot.");
            }
            cancellationToken.ThrowIfCancellationRequested();
            transaction.Commit();
            return result;
        }
        finally { gate.Release(); }
    }
}
