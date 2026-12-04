namespace StarTours.Infrastructure;

public static class GameStorage
{
    public static string ResolveDatabasePath(string? configuredPath = null) => Path.GetFullPath(
        !string.IsNullOrWhiteSpace(configuredPath) ? configuredPath : Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StarTours", "game.db"));
}

public static class SqliteRuntime
{
    private static readonly Lazy<bool> Native = new(() => { SQLitePCL.Batteries_V2.Init(); return true; });
    public static void Initialize() => _ = Native.Value;
}

/// <summary>Lifetime lease shared by the web host and administrative writers. The file may remain after exit;
/// its open handle, not its existence, indicates ownership. OS cleanup releases it after a crash.</summary>
public sealed class GameDatabaseLease : IDisposable
{
    private readonly FileStream handle;
    private GameDatabaseLease(FileStream handle) => this.handle = handle;

    public static GameDatabaseLease Acquire(string databasePath)
    {
        var path = Path.GetFullPath(databasePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try
        {
            return new GameDatabaseLease(new FileStream(path + ".instance.lock", FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None));
        }
        catch (IOException error)
        {
            throw new InvalidOperationException("The database is in use by the game server or another admin command. Stop the server before initializing or resetting this universe.", error);
        }
    }

    public void Dispose() => handle.Dispose();
}
