using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using StarTours.Application;
using StarTours.Infrastructure;

namespace StarTours.Admin;

public static class AdminCommand
{
    public static async Task<int> Run(string[] args, TextWriter output, TextWriter error,
        string? defaultDatabasePath = null, CancellationToken cancellationToken = default)
    {
        try
        {
            if (args.Length == 0 || args.Contains("--help") || args[0] == "help")
            { await output.WriteLineAsync(Help); return 0; }
            var command = args[0];
            if (command is "account" or "invite") return await AccountAdmin.Run(args, output, defaultDatabasePath, cancellationToken);
            if (command is not ("status" or "init" or "reset" or "reset-universe")) throw new ArgumentException("Choose status, init, reset, or reset-universe. Use --help for examples.");
            var quickReset = command == "reset-universe";
            if (quickReset && args.Length < 2) throw new ArgumentException("Usage: reset-universe 250|1000|10000 [--database <path>].");
            var options = ParseOptions(args[(quickReset ? 2 : 1)..]);
            if (quickReset && !options.TryAdd("--sectors", args[1])) throw new ArgumentException("Specify the sector count once, immediately after reset-universe.");
            var allowed = command switch
            {
                "status" => new[] { "--database" },
                "init" => ["--database", "--sectors", "--seed"],
                "reset-universe" => ["--database", "--sectors"],
                _ => ["--database", "--sectors", "--confirm"]
            };
            foreach (var key in options.Keys)
                if (!allowed.Contains(key)) throw new ArgumentException($"{key} is not valid for {command}.");
            var database = GameStorage.ResolveDatabasePath(options.GetValueOrDefault("--database") ?? defaultDatabasePath
                ?? Environment.GetEnvironmentVariable("Game__SavePath"));
            var count = options.TryGetValue("--sectors", out var countText) ? ReadInt(countText, "--sectors") : (int?)null;
            if (count.HasValue && count is not (250 or 1000 or 10000)) throw new ArgumentException("--sectors must be 250, 1000, or 10000.");
            cancellationToken.ThrowIfCancellationRequested();

            if (command == "init")
            {
                var seed = options.TryGetValue("--seed", out var seedText) ? ReadInt(seedText, "--seed") : RandomNumberGenerator.GetInt32(int.MaxValue);
                if (File.Exists(database)) throw new InvalidOperationException("A database already exists at this path. Use status to inspect it or reset to start a new game.");
                using var lease = GameDatabaseLease.Acquire(database);
                if (File.Exists(database)) throw new InvalidOperationException("A database was created at this path. Inspect it before proceeding.");
                using var store = new SqliteGameStore(database, count ?? 250, seed, TimeProvider.System);
                await store.Read(game => game.Universe.Id, cancellationToken);
                await output.WriteLineAsync("Universe initialized.");
                await PrintStatus(output, database, ReadStatus(database));
                return 0;
            }

            var status = ReadStatus(database);
            await PrintStatus(output, database, status);
            if (command == "status") return 0;
            var targetCount = count ?? status.Sectors;
            var confirmation = quickReset ? status.GameId.ToString() : options.GetValueOrDefault("--confirm");
            if (confirmation is null)
            {
                await output.WriteLineAsync($"Reset preview: generate {targetCount:N0} sectors with a fresh seed and new connections.");
                await output.WriteLineAsync("This starts player credits, ships, cargo, and discoveries over. The old game remains archived and a verified database backup is created first.");
                await output.WriteLineAsync("Stop the game server, then repeat this command with:");
                await output.WriteLineAsync($"  --confirm {status.GameId}");
                await output.WriteLineAsync("Preview only: no game data was changed.");
                return 0;
            }
            if (!Guid.TryParse(confirmation, out var expected) || expected == Guid.Empty)
                throw new ArgumentException("--confirm must be the current game ID shown by status or reset preview.");
            if (quickReset) await output.WriteLineAsync($"Resetting this universe to {targetCount:N0} sectors. A verified backup is created first; accounts are preserved.");
            using (var lease = GameDatabaseLease.Acquire(database))
            {
                var current = ReadStatus(database);
                if (expected != current.GameId) throw new InvalidOperationException("The confirmed game ID does not match the current universe. Run status and review the reset again.");
                using var store = new SqliteGameStore(database, current.Sectors, current.Seed, TimeProvider.System);
                var next = await store.Reset(new ResetRequest(expected, count ?? current.Sectors, "RESET"), DateTimeOffset.UtcNow, cancellationToken);
                await output.WriteLineAsync($"Reset complete. New game: {next.GameId}");
                await output.WriteLineAsync($"Sectors: {next.SectorCount:N0}; seed: {next.Seed}");
                await output.WriteLineAsync($"Verified pre-reset backup: {Path.Combine(Path.GetDirectoryName(database)!, "backups")}");
                await output.WriteLineAsync("Start the game server and refresh the browser.");
            }
            return 0;
        }
        catch (OperationCanceledException)
        { await error.WriteLineAsync("Admin operation cancelled."); return 130; }
        catch (Exception failure) when (failure is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException
            or SqliteException or StarTours.Domain.GameRuleException or FormatException)
        { await error.WriteLineAsync($"Error: {failure.Message}"); return failure is ArgumentException ? 2 : 1; }
    }

    private static Dictionary<string, string> ParseOptions(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < args.Length; i += 2)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal) || i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                throw new ArgumentException($"Expected a value after {args[i]}.");
            if (!options.TryAdd(args[i], args[i + 1])) throw new ArgumentException($"Duplicate option: {args[i]}.");
        }
        return options;
    }

    private static int ReadInt(string text, string option) => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result)
        ? result : throw new ArgumentException($"{option} must be a whole number within the 32-bit integer range.");

    private static UniverseStatus ReadStatus(string database)
    {
        if (!File.Exists(database)) throw new FileNotFoundException("No game database exists at this path. Use init to create one.", database);
        SqliteRuntime.Initialize();
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        { DataSource = database, Mode = SqliteOpenMode.ReadOnly, Pooling = false, DefaultTimeout = 10 }.ToString());
        connection.Open();
        using var query = connection.CreateCommand();
        query.CommandText = "SELECT g.id,g.sector_count,g.seed,g.started_at FROM games g JOIN active_game a ON a.game_id=g.id WHERE a.singleton=1";
        using var reader = query.ExecuteReader();
        if (!reader.Read()) throw new InvalidDataException("This database does not contain an active universe.");
        return new UniverseStatus(Guid.Parse(reader.GetString(0)), reader.GetInt32(1), reader.GetInt32(2),
            DateTimeOffset.Parse(reader.GetString(3), CultureInfo.InvariantCulture));
    }

    private static async Task PrintStatus(TextWriter output, string database, UniverseStatus status)
    {
        await output.WriteLineAsync($"Database: {database}");
        await output.WriteLineAsync($"Game ID: {status.GameId}");
        await output.WriteLineAsync($"Sectors: {status.Sectors:N0}");
        await output.WriteLineAsync($"Seed: {status.Seed}");
        await output.WriteLineAsync($"Started (UTC): {status.StartedAt:O}");
    }

    private sealed record UniverseStatus(Guid GameId, int Sectors, int Seed, DateTimeOffset StartedAt);

    private const string Help = """
        Star Tours Admin - separate local/server-side administration

          status [--database <absolute-path>]
          init [--sectors 250|1000|10000] [--seed <integer>] [--database <absolute-path>]
          reset [--sectors 250|1000|10000] [--database <absolute-path>]
          reset [--sectors 250|1000|10000] --confirm <current-game-id> [--database <absolute-path>]
          reset-universe 250|1000|10000 [--database <absolute-path>]
          account bootstrap --username <pilot-name> [--database <absolute-path>]
          account list [--database <absolute-path>]
          account suspend|restore|recover --username <pilot-name> [--database <absolute-path>]
          invite create [--hours 72] [--database <absolute-path>]
          invite list [--database <absolute-path>]
          invite revoke --id <invitation-id> [--database <absolute-path>]

        Reset without --confirm is a read-only preview. Confirmation must identify the current game.
        reset-universe immediately resets the selected database without a separate confirmation command.
        Stop the game server before init/reset. Status and preview work while the server is running.
        Database default: Game__SavePath, otherwise LOCALAPPDATA/StarTours/game.db.
        Init refuses to overwrite an existing database. Reset creates a verified backup before activation.
        Stop the server for account/invite commands. Bootstrap is allowed once and adopts local progress.
        Bootstrap/recover print a generated initial password once; login requires changing it.
        Example from the repository root:
          dotnet run --project src/StarTours.Admin -- status
          dotnet run --project src/StarTours.Admin -- reset --sectors 1000
        """;
}
