using StarTours.Domain;
using StarTours.Infrastructure;
using Xunit;

namespace StarTours.Tests;

public sealed partial class NavigationTests
{
    [Theory]
    [InlineData(250)]
    [InlineData(1_000)]
    [InlineData(10_000)]
    public async Task Reset_universe_shortcut_resets_the_selected_size_and_keeps_a_restorable_backup(int count)
    {
        using var store = Store();
        var oldId = await store.Update(game => { game.Player.Credits = 4321; return game.Universe.Id; });
        var accounts = Accounts();
        var owner = accounts.Bootstrap("Captain");
        var result = await RunAdmin("reset-universe", count.ToString());
        Assert.Equal(0, result.Code);
        Assert.Contains("Reset complete", result.Output);
        Assert.NotEqual(oldId, await store.Read(game => game.Universe.Id));
        Assert.Equal(count, await store.Read(game => game.Universe.Sectors.Length));
        Assert.Equal(UniverseGenerator.Version, await store.Read(game => game.Universe.GenerationVersion));
        Assert.Equal(10_000, await store.Read(game => game.Player.Credits));
        Assert.Equal(owner.Account.Id, accounts.Login("Captain", owner.Password)!.Account.Id);
        var backup = Assert.Single(Directory.GetFiles(Path.Combine(directory, "backups"), "*.db"));
        using var previous = new SqliteGameStore(backup, 250, 0, new FixedClock(Now));
        Assert.Equal(oldId, await previous.Read(game => game.Universe.Id));
        Assert.Equal(4321, await previous.Read(game => game.Player.Credits));
    }

    [Theory]
    [InlineData("999")]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("abc")]
    [InlineData("2147483648")]
    public async Task Invalid_shortcut_sizes_do_not_create_or_change_a_database(string count)
    {
        Assert.Equal(2, (await RunAdmin("reset-universe", count)).Code);
        Assert.False(Directory.Exists(directory));
        using var store = Store();
        var id = await store.Read(game => game.Universe.Id);
        Assert.Equal(2, (await RunAdmin("reset-universe", count)).Code);
        Assert.Equal(id, await store.Read(game => game.Universe.Id));
    }

    [Fact]
    public async Task Shortcut_refuses_a_running_host_and_targets_only_the_database_override()
    {
        using var defaultStore = Store();
        var defaultId = await defaultStore.Read(game => game.Universe.Id);
        var otherPath = Path.Combine(directory, "other game.db");
        Assert.Equal(0, (await RunAdmin("init", "--database", otherPath)).Code);
        using var otherStore = new SqliteGameStore(otherPath, 250, 0, new FixedClock(Now));
        var otherId = await otherStore.Read(game => game.Universe.Id);
        using (var lease = GameDatabaseLease.Acquire(otherPath))
        {
            var blocked = await RunAdmin("reset-universe", "1000", "--database", otherPath);
            Assert.Equal(1, blocked.Code);
            Assert.Contains("Stop the server", blocked.Error);
            Assert.Equal(otherId, await otherStore.Read(game => game.Universe.Id));
        }
        Assert.Equal(0, (await RunAdmin("reset-universe", "1000", "--database", otherPath)).Code);
        Assert.NotEqual(otherId, await otherStore.Read(game => game.Universe.Id));
        Assert.Equal(defaultId, await defaultStore.Read(game => game.Universe.Id));
    }

    [Fact]
    public async Task Shortcut_requires_a_size_and_an_existing_database_and_rejects_extra_reset_options()
    {
        Assert.Equal(2, (await RunAdmin("reset-universe")).Code);
        Assert.Equal(2, (await RunAdmin("reset-universe", "1000", "--confirm", Guid.NewGuid().ToString())).Code);
        Assert.Equal(2, (await RunAdmin("reset-universe", "1000", "--sectors", "250")).Code);
        Assert.Equal(2, (await RunAdmin("reset-universe", "1000", "--seed", "1992")).Code);
        Assert.Equal(1, (await RunAdmin("reset-universe", "1000")).Code);
        Assert.False(Directory.Exists(directory));
    }
}
