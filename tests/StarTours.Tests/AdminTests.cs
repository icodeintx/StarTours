using StarTours.Admin;
using StarTours.Infrastructure;
using Xunit;

namespace StarTours.Tests;

public sealed partial class NavigationTests
{
    private async Task<(int Code, string Output, string Error)> RunAdmin(params string[] arguments)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = await AdminCommand.Run(arguments, output, error, Path.Combine(directory, "game.db"));
        return (code, output.ToString(), error.ToString());
    }

    [Fact]
    public async Task Admin_help_and_missing_database_status_do_not_create_a_universe()
    {
        Assert.Equal(0, (await RunAdmin("--help")).Code);
        var missing = await RunAdmin("status");
        Assert.Equal(1, missing.Code);
        Assert.Contains("No game database", missing.Error);
        Assert.False(Directory.Exists(directory));
    }

    [Theory]
    [InlineData("reset", "--sectors", "999")]
    [InlineData("init", "--seed", "not-a-number")]
    [InlineData("status", "--sectors", "250")]
    [InlineData("init", "--unknown", "value")]
    public async Task Invalid_admin_options_do_not_touch_the_database(string command, string option, string value)
    {
        var result = await RunAdmin(command, option, value);
        Assert.Equal(2, result.Code);
        Assert.False(Directory.Exists(directory));
    }

    [Fact]
    public async Task Admin_initializes_requested_size_and_seed_and_refuses_to_overwrite_existing_progress()
    {
        var init = await RunAdmin("init", "--sectors", "1000", "--seed", "1992");
        Assert.Equal(0, init.Code);
        using var store = Store();
        var id = await store.Update(game => { game.Player.Credits = 4321; return game.Universe.Id; });
        Assert.Equal(1000, await store.Read(game => game.Universe.Sectors.Length));
        Assert.Equal(1992, await store.Read(game => game.Universe.Seed));
        var repeated = await RunAdmin("init", "--seed", "72");
        Assert.Equal(1, repeated.Code);
        Assert.Contains("already exists", repeated.Error);
        Assert.Equal(id, await store.Read(game => game.Universe.Id));
        Assert.Equal(4321, await store.Read(game => game.Player.Credits));
    }

    [Fact]
    public async Task Admin_status_and_reset_preview_are_read_only_even_while_server_lease_is_held()
    {
        using var store = Store();
        var id = await store.Read(game => game.Universe.Id);
        var path = Path.Combine(directory, "game.db");
        var before = await File.ReadAllBytesAsync(path);
        using var lease = GameDatabaseLease.Acquire(path);
        var status = await RunAdmin("status");
        var preview = await RunAdmin("reset", "--sectors", "1000");
        Assert.Equal(0, status.Code);
        Assert.Equal(0, preview.Code);
        Assert.Contains(id.ToString(), status.Output);
        Assert.Contains($"--confirm {id}", preview.Output);
        Assert.Contains("Preview only", preview.Output);
        Assert.Equal(before, await File.ReadAllBytesAsync(path));
        Assert.False(Directory.Exists(Path.Combine(directory, "backups")));
    }

    [Fact]
    public async Task Admin_confirmed_reset_refuses_a_running_server_or_stale_confirmation()
    {
        using var store = Store();
        var id = await store.Read(game => game.Universe.Id);
        using (var server = GameDatabaseLease.Acquire(Path.Combine(directory, "game.db")))
        {
            var blocked = await RunAdmin("reset", "--confirm", id.ToString());
            Assert.Equal(1, blocked.Code);
            Assert.Contains("Stop the server", blocked.Error);
        }
        var stale = await RunAdmin("reset", "--confirm", Guid.NewGuid().ToString());
        Assert.Equal(1, stale.Code);
        Assert.Contains("does not match", stale.Error);
        Assert.Equal(id, await store.Read(game => game.Universe.Id));
        Assert.False(Directory.Exists(Path.Combine(directory, "backups")));
    }

    [Fact]
    public async Task Admin_reset_changes_game_size_preserves_a_backup_and_starts_progress_fresh()
    {
        using var store = Store();
        var id = await store.Update(game =>
        {
            game.Player.Credits = 4321;
            game.Player.Cargo["ore"] = 5;
            game.Player.Landed = true;
            return game.Universe.Id;
        });
        var result = await RunAdmin("reset", "--sectors", "1000", "--confirm", id.ToString());
        Assert.Equal(0, result.Code);
        Assert.Contains("Reset complete", result.Output);
        Assert.NotEqual(id, await store.Read(game => game.Universe.Id));
        Assert.Equal(1000, await store.Read(game => game.Universe.Sectors.Length));
        Assert.Equal(10_000, await store.Read(game => game.Player.Credits));
        Assert.Equal(0, await store.Read(game => game.Player.UsedHolds));
        Assert.False(await store.Read(game => game.Player.Landed));
        var snapshot = Assert.Single(Directory.GetFiles(Path.Combine(directory, "backups"), "*.db"));
        using var restored = new SqliteGameStore(snapshot, 250, 1, new FixedClock(Now));
        Assert.Equal(id, await restored.Read(game => game.Universe.Id));
        Assert.Equal(4321, await restored.Read(game => game.Player.Credits));
        Assert.Equal(5, await restored.Read(game => game.Player.UsedHolds));
        Assert.Equal(1, (await RunAdmin("reset", "--confirm", id.ToString())).Code);
    }

    [Fact]
    public async Task Admin_database_override_targets_only_the_selected_database()
    {
        var path = Path.Combine(directory, "other.db");
        var result = await RunAdmin("init", "--database", path, "--seed", "72");
        Assert.Equal(0, result.Code);
        Assert.True(File.Exists(path));
        Assert.False(File.Exists(Path.Combine(directory, "game.db")));
        Assert.Contains(Path.GetFullPath(path), result.Output);
    }

    [Fact]
    public void Server_and_admin_leases_are_exclusive_and_released_without_removing_the_lock_file()
    {
        var path = Path.Combine(directory, "game.db");
        using (var first = GameDatabaseLease.Acquire(path))
            Assert.Throws<InvalidOperationException>(() => GameDatabaseLease.Acquire(path));
        Assert.True(File.Exists(path + ".instance.lock"));
        using var next = GameDatabaseLease.Acquire(path);
    }

    [Fact]
    public async Task Cancelled_admin_init_does_not_create_database_files()
    {
        using var shutdown = new CancellationTokenSource();
        shutdown.Cancel();
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = await AdminCommand.Run(["init"], output, error, Path.Combine(directory, "game.db"), shutdown.Token);
        Assert.Equal(130, code);
        Assert.False(Directory.Exists(directory));
    }
}
