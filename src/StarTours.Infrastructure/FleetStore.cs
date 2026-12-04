using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using StarTours.Application;
using StarTours.Domain;

namespace StarTours.Infrastructure;

public sealed partial class SqliteGameStore
{
    private void EnsureVessels(SqliteConnection connection, SqliteTransaction transaction)
    {
        var missing = new List<(string Game, string Pilot)>();
        using (var query = Command(connection, transaction, "SELECT p.game_id,p.player_id FROM player_state p LEFT JOIN vessel_state v ON p.game_id=v.game_id AND p.player_id=v.player_id WHERE v.player_id IS NULL"))
        using (var rows = query.ExecuteReader()) while (rows.Read()) missing.Add((rows.GetString(0), rows.GetString(1)));
        foreach (var item in missing)
            Execute(connection, transaction, "INSERT INTO vessel_state VALUES($game,$owner,$state)", ("$game", item.Game), ("$owner", item.Pilot),
                ("$state", JsonSerializer.Serialize(new VesselState { ProtectionUntil = clock.GetUtcNow().AddHours(2) })));
    }

    private void LoadFleet(SqliteConnection connection, SqliteTransaction transaction, GameDocument document, bool contacts)
    {
        using (var query = Command(connection, transaction, "SELECT state FROM vessel_state WHERE game_id=$game AND player_id=$pilot", ("$game", document.Universe.Id.ToString())))
            document.Player.Vessel = JsonSerializer.Deserialize<VesselState>((string)(query.ExecuteScalar() ?? throw new InvalidDataException("Vessel state is missing.")))
                ?? throw new InvalidDataException("Vessel state is invalid.");
        if (!contacts) return;
        var ids = new List<string>();
        using (var query = Command(connection, transaction, "SELECT player_id FROM player_state WHERE game_id=$game AND sector=$sector AND player_id<>$pilot ORDER BY player_id", ("$game", document.Universe.Id.ToString()), ("$sector", document.Player.Sector)))
        using (var rows = query.ExecuteReader()) while (rows.Read()) ids.Add(rows.GetString(0));
        foreach (var id in ids)
        {
            using var other = new SqliteGameStore(filePath, sectorCount, seed, clock, id, universeCache);
            document.Contacts[id] = other.Load(connection, transaction, false).Player;
        }
        var sector = document.Player.Sector;
        // Quiet starter route; encounters are local, never a galaxy-wide target directory.
        if (sector == 1 || sector == document.Universe.GetSector(1).Neighbors.Min() || sector % 7 != 0) return;
        var pirate = sector % 14 == 0;
        var npcId = $"npc:{(pirate ? "pirate" : "trader")}:{sector}";
        Player? npc = null;
        using (var query = Command(connection, transaction, "SELECT state FROM npc_vessels WHERE game_id=$game AND npc_id=$npc", ("$game", document.Universe.Id.ToString()), ("$npc", npcId)))
            if (query.ExecuteScalar() is string json) npc = JsonSerializer.Deserialize<Player>(json);
        if (npc is null || npc.Vessel.Destroyed && npc.Vessel.LastAttackAt <= clock.GetUtcNow().AddHours(-6))
        {
            var generation = clock.GetUtcNow().ToUnixTimeSeconds() / (6 * 3600);
            npc = new Player { Sector = sector, HullId = "hauler", Capacity = 60, Credits = 2_000 + sector % 100 * 30,
                ShipName = pirate ? $"Corsair {sector}" : $"Free Trader {sector}", ShipNameAssigned = true, EnergyAt = clock.GetUtcNow(),
                Vessel = new VesselState { Id = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes($"{document.Universe.Id}:{npcId}:{generation}"))[..16]),
                    Fighters = pirate ? 8 + sector % 23 : 4 + sector % 12, Marines = 3 + sector % 8,
                    Shields = 1, Armor = 1, Sensors = pirate ? 1 : 0, Order = pirate ? "hold" : "surrender" } };
            npc.Cargo["ore"] = 15; npc.Cargo["provisions"] = 10;
        }
        document.Contacts[npcId] = npc;
    }

    private void SaveVessel(SqliteConnection connection, SqliteTransaction transaction, GameDocument game) =>
        Execute(connection, transaction, "INSERT INTO vessel_state VALUES($game,$pilot,$state) ON CONFLICT(game_id,player_id) DO UPDATE SET state=$state",
            ("$game", game.Universe.Id.ToString()), ("$state", JsonSerializer.Serialize(game.Player.Vessel)));

    private void SaveContacts(SqliteConnection connection, SqliteTransaction transaction, GameDocument game)
    {
        foreach (var id in game.ChangedContacts)
        {
            var player = game.Contacts[id];
            if (id.StartsWith("npc:", StringComparison.Ordinal))
                Execute(connection, transaction, "INSERT INTO npc_vessels VALUES($game,$npc,$state) ON CONFLICT(game_id,npc_id) DO UPDATE SET state=$state",
                    ("$game", game.Universe.Id.ToString()), ("$npc", id), ("$state", JsonSerializer.Serialize(player)));
            else
            {
                using var other = new SqliteGameStore(filePath, sectorCount, seed, clock, id, universeCache);
                other.SavePlayer(connection, transaction, new GameDocument { Universe = game.Universe, Player = player, PlayerId = id });
            }
        }
    }

    public async Task<string[]> ActivePilots(CancellationToken ct = default)
    {
        await gate.WaitAsync(ct);
        try
        {
            using var connection = Open(); Initialize(connection);
            using var transaction = connection.BeginTransaction();
            var ids = new List<string>();
            using var query = Command(connection, transaction, "SELECT player_id FROM player_state WHERE game_id=(SELECT game_id FROM active_game WHERE singleton=1) AND sector<>1");
            using var rows = query.ExecuteReader(); while (rows.Read()) ids.Add(rows.GetString(0));
            return ids.ToArray();
        }
        finally { gate.Release(); }
    }
}
