using Microsoft.Data.Sqlite;
using StarTours.Application;
using StarTours.Domain;
using StarTours.Infrastructure;
using Xunit;

namespace StarTours.Tests;

public sealed partial class NavigationTests
{
    private string Database => Path.Combine(directory, "game.db");
    private AccountService Accounts(TimeProvider? clock = null) => new(Database, clock ?? new FixedClock(Now));
    private SqliteGameStore Pilot(string id) => new(Database, 250, 1992, new FixedClock(Now), id);

    [Fact]
    public async Task Bootstrap_adopts_local_progress_and_never_overwrites_an_existing_account()
    {
        using var store = Store();
        await store.Update(game => { game.Player.Credits = 15_123; game.Player.Cargo["ore"] = 8; return 0; });
        var service = Accounts(); var owner = service.Bootstrap("Captain");
        Assert.Equal("local", owner.Account.Id);
        Assert.True(owner.Account.IsAdmin);
        Assert.True(owner.Account.MustChangePassword);
        Assert.NotNull(service.Login("captain", owner.Password));
        Assert.Throws<GameRuleException>(() => service.Bootstrap("Another"));
        Assert.Equal(15_123, await store.Read(game => game.Player.Credits));
        Assert.Equal(8, await store.Read(game => game.Player.UsedHolds));
        using var connection = new SqliteConnection($"Data Source={Database};Pooling=False"); connection.Open();
        using var query = connection.CreateCommand(); query.CommandText = "SELECT password_hash FROM accounts";
        Assert.NotEqual(owner.Password, query.ExecuteScalar());
    }

    [Fact]
    public async Task Invitations_are_hashed_single_use_and_registration_collision_does_not_consume_them()
    {
        using var store = Store(); await store.Read(game => game.Universe.Id);
        var service = Accounts(); service.Bootstrap("Captain");
        var invitation = service.Invite();
        using (var connection = new SqliteConnection($"Data Source={Database};Pooling=False"))
        {
            connection.Open(); using var query = connection.CreateCommand(); query.CommandText = "SELECT token_hash FROM invitations";
            Assert.NotEqual(invitation.Token, query.ExecuteScalar());
        }
        Assert.Throws<GameRuleException>(() => service.Register("captain", "A strong passphrase 123", invitation.Token));
        var pilot = service.Register("TraderOne", "A strong passphrase 123", invitation.Token);
        Assert.False(pilot.Account.IsAdmin);
        Assert.False(pilot.Account.MustChangePassword);
        Assert.NotEqual("local", pilot.Account.Id);
        Assert.NotNull(service.Login("TRADERONE", "A strong passphrase 123"));
        Assert.Throws<GameRuleException>(() => service.Register("TraderTwo", "A strong passphrase 123", invitation.Token));
        Assert.True(Assert.Single(service.Invitations()).Used);
    }

    [Fact]
    public async Task Concurrent_invitation_claims_create_exactly_one_account()
    {
        using var store = Store(); await store.Read(game => game.Universe.Id);
        var service = Accounts(); service.Bootstrap("Captain"); var invitation = service.Invite();
        var results = await Task.WhenAll(Enumerable.Range(1, 2).Select(i => Task.Run(() =>
        {
            try { return service.Register($"Trader{i}", "A strong passphrase 123", invitation.Token).Account.Id; }
            catch (GameRuleException) { return null; }
        })));
        Assert.Single(results, result => result is not null);
        Assert.Equal(2, service.Accounts().Length);
    }

    [Fact]
    public async Task Revoked_expired_and_invalid_invitations_cannot_register()
    {
        using var store = Store(); await store.Read(game => game.Universe.Id);
        var clock = new AdvancingClock(Now); var service = Accounts(clock); service.Bootstrap("Captain");
        var revoked = service.Invite(); service.Revoke(revoked.Invitation.Id);
        var expired = service.Invite(1); clock.Now = Now.AddHours(1);
        foreach (var token in new[] { revoked.Token, expired.Token, "invalid" })
            Assert.Throws<GameRuleException>(() => service.Register("Trader", "A strong passphrase 123", token));
        Assert.Single(service.Accounts());
    }

    [Fact]
    public async Task Lockout_password_changes_recovery_and_suspension_invalidate_access_correctly()
    {
        using var store = Store(); await store.Read(game => game.Universe.Id);
        var clock = new AdvancingClock(Now); var service = Accounts(clock); var owner = service.Bootstrap("Captain");
        var original = service.Login("Captain", owner.Password)!;
        var changed = service.ChangePassword("local", owner.Password, "A replacement passphrase 123");
        Assert.False(changed.Account.MustChangePassword);
        Assert.Null(service.ValidateSession("local", original.SecurityStamp));
        Assert.Null(service.Login("Captain", owner.Password));
        for (var i = 0; i < 5; i++) Assert.Null(service.Login("Captain", "Incorrect password"));
        Assert.Null(service.Login("Captain", "A replacement passphrase 123"));
        clock.Now = Now.AddMinutes(16);
        Assert.NotNull(service.Login("Captain", "A replacement passphrase 123"));
        var invite = service.Invite(); var trader = service.Register("Trader", "A strong passphrase 123", invite.Token);
        service.Suspend("Trader", true);
        Assert.Null(service.ValidateSession(trader.Account.Id, trader.SecurityStamp));
        Assert.Null(service.Login("Trader", "A strong passphrase 123"));
        service.Suspend("Trader", false);
        Assert.Null(service.ValidateSession(trader.Account.Id, trader.SecurityStamp));
        var restored = service.Login("Trader", "A strong passphrase 123")!;
        var recovered = service.Recover("Trader");
        Assert.Null(service.ValidateSession(trader.Account.Id, restored.SecurityStamp));
        Assert.Null(service.Login("Trader", "A strong passphrase 123"));
        Assert.True(service.Login("Trader", recovered.Password)!.Account.MustChangePassword);
    }

    [Theory]
    [InlineData("ab", "A strong passphrase 123")]
    [InlineData("Invalid Name", "A strong passphrase 123")]
    [InlineData("ValidName", "short")]
    public async Task Invalid_registration_does_not_consume_an_invitation(string username, string password)
    {
        using var store = Store(); await store.Read(game => game.Universe.Id);
        var service = Accounts(); service.Bootstrap("Captain"); var invite = service.Invite();
        Assert.Throws<GameRuleException>(() => service.Register(username, password, invite.Token));
        Assert.False(Assert.Single(service.Invitations()).Used);
    }

    [Fact]
    public async Task Account_CLI_bootstrap_invite_and_recovery_are_offline_and_do_not_reset_progress()
    {
        using var store = Store(); var id = await store.Read(game => game.Universe.Id);
        var output = new StringWriter(); var error = new StringWriter();
        Assert.Equal(0, await StarTours.Admin.AdminCommand.Run(["account", "bootstrap", "--username", "Captain"], output, error, Database));
        Assert.Contains("Initial password", output.ToString());
        Assert.Equal(id, await store.Read(game => game.Universe.Id));
        using (var lease = GameDatabaseLease.Acquire(Database))
            Assert.Equal(1, await StarTours.Admin.AdminCommand.Run(["invite", "create"], new StringWriter(), new StringWriter(), Database));
        Assert.Equal(0, await StarTours.Admin.AdminCommand.Run(["invite", "create"], new StringWriter(), error, Database));
        Assert.Equal(0, await StarTours.Admin.AdminCommand.Run(["account", "recover", "--username", "Captain"], new StringWriter(), error, Database));
        Assert.Single(Accounts().Invitations());
    }

    [Fact]
    public async Task Pilots_have_independent_progress_receipts_history_and_offer_ownership_but_share_markets()
    {
        using var local = Store(); await local.Read(game => game.Universe.Id);
        var accounts = Accounts(); accounts.Bootstrap("Captain"); var invite = accounts.Invite();
        var second = accounts.Register("Trader", "A strong passphrase 123", invite.Token);
        using var other = Pilot(second.Account.Id);
        var clock = new FixedClock(Now); var firstNav = new NavigationService(local, clock); var secondNav = new NavigationService(other, clock);
        var a = await LandAtStart(firstNav); var b = await LandAtStart(secondNav);
        var firstTrade = new TradingService(local, clock, OfferCodec(clock)); var secondTrade = new TradingService(other, clock, OfferCodec(clock));
        var quote = await firstTrade.Quote(new(a.GameId, 1, "equipment", "buy", 5), default);
        Assert.Equal("invalid_offer", (await Assert.ThrowsAsync<GameRuleException>(() => secondTrade.Trade(Accept(quote), default))).Code);
        Assert.Equal("invalid_offer", (await Assert.ThrowsAsync<GameRuleException>(() => secondTrade.Counteroffer(new(a.GameId, 1, quote.OfferToken, quote.Total - 1), default))).Code);
        var request = Accept(quote); var bought = await firstTrade.Trade(request, default);
        Assert.Equal(5, bought.UsedHolds);
        b = await secondNav.State(default);
        Assert.Equal(0, b.UsedHolds); Assert.Equal(10_000, b.Credits);
        Assert.Equal(195, b.Markets.Single(m => m.Commodity == "equipment").Stock);
        var secondQuote = await secondTrade.Quote(new(b.GameId, 1, "equipment", "buy", 5), default);
        await secondTrade.Trade(Accept(secondQuote, request.RequestId), default); // Same ID is scoped to each pilot.
        Assert.Equal(190, (await firstNav.State(default)).Markets.Single(m => m.Commodity == "equipment").Stock);
        await firstNav.Launch(new(a.GameId, Guid.NewGuid(), 1), default);
        await firstNav.Jump(new(a.GameId, Guid.NewGuid(), a.Sector.Neighbors.Min()), default);
        b = await secondNav.State(default);
        Assert.Equal(1, b.Sector.Number); Assert.Equal(1, b.DiscoveredCount); Assert.True(b.Landed);
        Assert.DoesNotContain((await other.Events(b.GameId, null, 100)).Items, item => item.Message.StartsWith("Jump complete", StringComparison.Ordinal));
        Assert.Equal(2, (await local.Standings()).Entries.Length);
    }

    [Fact]
    public async Task Concurrent_players_cannot_oversell_shared_stock_or_accept_each_others_stale_quotes()
    {
        using var first = Store(); await first.Read(game => game.Universe.Id);
        using var second = Pilot("other-pilot");
        var clock = new FixedClock(Now); var a = await LandAtStart(new NavigationService(first, clock));
        await LandAtStart(new NavigationService(second, clock));
        await first.Update(game => { game.Markets["equipment"] = game.Markets["equipment"] with { Stock = 10 }; return 0; });
        var t1 = new TradingService(first, clock, OfferCodec(clock)); var t2 = new TradingService(second, clock, OfferCodec(clock));
        var q1 = await t1.Quote(new(a.GameId, 1, "equipment", "buy", 10), default);
        var q2 = await t2.Quote(new(a.GameId, 1, "equipment", "buy", 10), default);
        var outcomes = await Task.WhenAll(new[] { (Service: t1, Quote: q1), (Service: t2, Quote: q2) }.Select(pair => Task.Run(async () =>
        {
            try { await pair.Service.Trade(Accept(pair.Quote), default); return "ok"; }
            catch (GameRuleException error) { return error.Code; }
        })));
        Assert.Single(outcomes, value => value == "ok");
        Assert.Single(outcomes, value => value == "quote_changed");
        Assert.Equal(10, await first.Read(game => game.Player.UsedHolds) + await second.Read(game => game.Player.UsedHolds));
        Assert.Equal(0, await first.Read(game => game.Markets["equipment"].Stock));
    }

    [Fact]
    public async Task Reset_preserves_accounts_invites_suspensions_and_archives_every_pilot()
    {
        using var first = Store(); var gameId = await first.Read(game => game.Universe.Id);
        var accounts = Accounts(); var owner = accounts.Bootstrap("Captain"); var used = accounts.Invite();
        var trader = accounts.Register("Trader", "A strong passphrase 123", used.Token); var unused = accounts.Invite();
        using var second = Pilot(trader.Account.Id);
        await second.Update(game => { game.Player.Credits = 20_000; game.Player.Cargo["ore"] = 7; return 0; });
        accounts.Suspend("Trader", true);
        var fresh = await first.Reset(new(gameId, 250, "RESET"), Now);
        Assert.NotNull(accounts.Login("Captain", owner.Password));
        Assert.Null(accounts.Login("Trader", "A strong passphrase 123"));
        Assert.Equal(2, (await first.Standings(gameId)).Entries.Length);
        var restartedPilot = await second.Read(game => NavigationService.View(game, Now));
        Assert.Equal(fresh.GameId, restartedPilot.GameId); Assert.Equal(10_000, restartedPilot.Credits); Assert.Empty(restartedPilot.Cargo);
        accounts.Register("Another", "Another strong passphrase", unused.Token);
        Assert.Equal(3, accounts.Accounts().Length);
    }
}
