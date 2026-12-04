using System.Security.Claims;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging.Abstractions;
using StarTours.Application;
using StarTours.Domain;
using StarTours.Infrastructure;
using StarTours.Web;
using Xunit;

namespace StarTours.Tests;

public sealed partial class NavigationTests
{
    [Fact]
    public async Task Notifications_follow_commit_and_duplicate_commands_emit_no_extra_hint()
    {
        using var reader = Store();
        var state = await new NavigationService(reader, new FixedClock(Now)).State(default);
        var notices = new NoticeRecorder(async notice =>
        {
            // A separate connection observes the committed location before delivery.
            Assert.Equal(notice.Sector, await reader.Read(g => g.Player.Sector));
            await Task.CompletedTask;
        });
        using var writer = new NotifyingGameStore(Store(), notices, NullLogger<NotifyingGameStore>.Instance);
        var navigation = new NavigationService(writer, new FixedClock(Now));
        var request = new JumpRequest(state.GameId, Guid.NewGuid(), state.Sector.Neighbors[0]);
        await navigation.Jump(request, default);
        await navigation.Jump(request, default);
        var notice = Assert.Single(notices.Notices);
        Assert.Equal("local", notice.PilotId); Assert.False(notice.MarketChanged);
        await Assert.ThrowsAsync<GameRuleException>(() => writer.Update<int>(game =>
        {
            game.Player.Credits = 0; game.CommandReceipts.Add(Guid.NewGuid(), new(1, "test"));
            throw new GameRuleException("test", "rollback");
        }));
        Assert.Single(notices.Notices); Assert.Equal(state.Credits, await reader.Read(g => g.Player.Credits));
    }

    [Fact]
    public async Task Quotes_emit_no_hint_and_accepted_trades_emit_one_market_invalidation()
    {
        var clock = new FixedClock(Now);
        var notices = new NoticeRecorder(_ => Task.CompletedTask);
        using var store = new NotifyingGameStore(Store(), notices, NullLogger<NotifyingGameStore>.Instance);
        var navigation = new NavigationService(store, clock);
        var state = await LandAtStart(navigation);
        notices.Notices.Clear();
        var trading = new TradingService(store, clock, OfferCodec(clock));
        var quote = await trading.Quote(new(state.GameId, 1, "equipment", "buy", 1), default);
        Assert.Empty(notices.Notices);
        var request = Accept(quote);
        await trading.Trade(request, default);
        await trading.Trade(request, default);
        Assert.True(Assert.Single(notices.Notices).MarketChanged);
    }

    [Fact]
    public async Task Notification_failure_cannot_fail_or_undo_a_committed_command()
    {
        var notices = new NoticeRecorder(_ => throw new IOException("delivery unavailable"));
        using var store = new NotifyingGameStore(Store(), notices, NullLogger<NotifyingGameStore>.Instance);
        var navigation = new NavigationService(store, new FixedClock(Now));
        var state = await navigation.State(default);
        var landed = await navigation.Land(new(state.GameId, Guid.NewGuid(), 1), default);
        Assert.True(landed.Landed);
        using var reader = Store(); Assert.True(await reader.Read(g => g.Player.Landed));
    }

    [Fact]
    public async Task Live_groups_are_server_scoped_and_market_hints_reach_only_the_local_sector()
    {
        var f = await LiveFixture();
        await f.Live.Watch("owner", Principal(f.Owner), f.Owner.Account.Id, f.Game, () => { });
        await f.Live.Watch("guest", Principal(f.Guest), f.Guest.Account.Id, f.Game, () => { });
        f.Hub.Messages.Clear();
        await f.Live.Committed(new(f.Game, f.Owner.Account.Id, 1, true));
        Assert.Contains(f.Hub.Messages, m => m.Connection == "owner" && m.Hint.Kind == "pilot");
        Assert.DoesNotContain(f.Hub.Messages, m => m.Connection == "guest" && m.Hint.Kind == "pilot");
        Assert.Contains(f.Hub.Messages, m => m.Connection == "guest" && m.Hint.Kind == "market");
        using var guestStore = new SqliteGameStore(Database, 250, 1992, f.Clock, f.Guest.Account.Id);
        var navigation = new NavigationService(guestStore, f.Clock);
        var guestState = await navigation.State(default);
        var next = guestState.Sector.Neighbors[0];
        await navigation.Jump(new(f.Game, Guid.NewGuid(), next), default);
        await f.Live.Committed(new(f.Game, f.Guest.Account.Id, next, false));
        var movedPresence = await f.Live.Watch("guest", Principal(f.Guest), f.Guest.Account.Id, f.Game, () => { });
        Assert.Equal(next, movedPresence.Sector); Assert.Equal(new[] { "Guest" }, movedPresence.Pilots);
        f.Hub.Messages.Clear();
        await f.Live.Committed(new(f.Game, f.Owner.Account.Id, 1, true));
        Assert.DoesNotContain(f.Hub.Messages, m => m.Connection == "guest");
        // Payloads carry invalidation hints only; no cargo, balances, location, or map.
        var json = System.Text.Json.JsonSerializer.Serialize(f.Hub.Messages.Select(m => m.Hint));
        Assert.DoesNotContain("Sector", json); Assert.DoesNotContain("Credits", json); Assert.DoesNotContain("Cargo", json);
    }

    [Fact]
    public async Task Presence_deduplicates_tabs_and_expires_without_database_heartbeats()
    {
        var f = await LiveFixture(); var aborted = 0;
        await f.Live.Watch("one", Principal(f.Owner), f.Owner.Account.Id, f.Game, () => aborted++);
        var presence = await f.Live.Watch("two", Principal(f.Owner), f.Owner.Account.Id, f.Game, () => aborted++);
        Assert.Equal(f.Game, presence.GameId); Assert.Equal(1, presence.Sector);
        Assert.Equal(new[] { "Captain" }, presence.Pilots);
        await f.Live.Remove("one");
        presence = await f.Live.Watch("two", Principal(f.Owner), f.Owner.Account.Id, f.Game, () => aborted++);
        Assert.Single(presence.Pilots);
        f.Clock.Now = Now.AddSeconds(46); await f.Live.Expire();
        Assert.Equal(2, aborted); Assert.Empty(f.Hub.Memberships);
    }

    [Fact]
    public async Task Hub_refuses_other_pilots_old_games_and_initial_password_sessions()
    {
        var f = await LiveFixture(); var aborted = false;
        await Assert.ThrowsAsync<HubException>(() => f.Live.Watch("bad", Principal(f.Owner), f.Guest.Account.Id, f.Game, () => aborted = true));
        Assert.True(aborted); Assert.Empty(f.Hub.Memberships);
        await Assert.ThrowsAsync<HubException>(() => f.Live.Watch("old", Principal(f.Owner), f.Owner.Account.Id, Guid.NewGuid(), () => { }));
        Assert.Empty(f.Hub.Memberships);
        var recovery = f.Accounts.Recover("Captain");
        var login = f.Accounts.Login("Captain", recovery.Password)!;
        await Assert.ThrowsAsync<HubException>(() => f.Live.Watch("initial", Principal(login), login.Account.Id, f.Game, () => { }));
    }

    [Fact]
    public async Task Revoked_live_sessions_are_aborted_and_removed_from_all_groups()
    {
        var f = await LiveFixture(); var aborted = false;
        await f.Live.Watch("guest", Principal(f.Guest), f.Guest.Account.Id, f.Game, () => aborted = true);
        f.Accounts.Suspend("Guest", true); await f.Live.Expire();
        Assert.True(aborted); Assert.Empty(f.Hub.Memberships);
        await Assert.ThrowsAsync<HubException>(() => f.Live.Watch("revoked", Principal(f.Guest), f.Guest.Account.Id, f.Game, () => { }));
    }

    private async Task<(LiveGameConnections Live, RecordingHub Hub, AccountService Accounts, AccountLogin Owner,
        AccountLogin Guest, Guid Game, LiveClock Clock)> LiveFixture()
    {
        using var store = Store(); var game = await store.Read(g => g.Universe.Id);
        var clock = new LiveClock { Now = Now }; var accounts = new AccountService(Database, clock);
        var owner = accounts.Bootstrap("Captain");
        var login = accounts.ChangePassword(owner.Account.Id, owner.Password, "A safe new password 123");
        var guest = accounts.Register("Guest", "Another safe password 123", accounts.Invite().Token);
        var hub = new RecordingHub();
        return (new LiveGameConnections(hub, accounts, id => new SqliteGameStore(Database, 250, 1992, clock, id), clock), hub, accounts, login, guest, game, clock);
    }
    private static ClaimsPrincipal Principal(AccountLogin account) => new(new ClaimsIdentity([
        new(ClaimTypes.NameIdentifier, account.Account.Id), new("security_stamp", account.SecurityStamp)
    ], "test"));
    private sealed class LiveClock : TimeProvider { public DateTimeOffset Now { get; set; } public override DateTimeOffset GetUtcNow() => Now; }
    private sealed class NoticeRecorder(Func<CommitNotice, Task> send) : IGameNotifications
    {
        public List<CommitNotice> Notices { get; } = [];
        public async Task Committed(CommitNotice notice) { Notices.Add(notice); await send(notice); }
    }
    private sealed class RecordingHub : IHubContext<GameHub>, IGroupManager, IHubClients
    {
        public readonly Dictionary<string, HashSet<string>> Memberships = [];
        public readonly List<(string Connection, LiveHint Hint)> Messages = [];
        IHubClients IHubContext<GameHub>.Clients => this;
        IGroupManager IHubContext<GameHub>.Groups => this;
        public Task AddToGroupAsync(string connectionId, string groupName, CancellationToken ct = default)
        { if (!Memberships.TryGetValue(groupName, out var members)) Memberships[groupName] = members = []; members.Add(connectionId); return Task.CompletedTask; }
        public Task RemoveFromGroupAsync(string connectionId, string groupName, CancellationToken ct = default)
        { if (Memberships.TryGetValue(groupName, out var members)) { members.Remove(connectionId); if (members.Count == 0) Memberships.Remove(groupName); } return Task.CompletedTask; }
        public IClientProxy Group(string groupName) => new RecordingProxy(hint =>
        { if (Memberships.TryGetValue(groupName, out var members)) foreach (var member in members) Messages.Add((member, hint)); });
        public IClientProxy All => throw new NotSupportedException();
        public IClientProxy AllExcept(IReadOnlyList<string> ids) => throw new NotSupportedException();
        public IClientProxy Client(string id) => throw new NotSupportedException();
        public IClientProxy Clients(IReadOnlyList<string> ids) => throw new NotSupportedException();
        public IClientProxy GroupExcept(string group, IReadOnlyList<string> ids) => throw new NotSupportedException();
        public IClientProxy Groups(IReadOnlyList<string> groups) => throw new NotSupportedException();
        public IClientProxy User(string id) => throw new NotSupportedException();
        public IClientProxy Users(IReadOnlyList<string> ids) => throw new NotSupportedException();
    }
    private sealed class RecordingProxy(Action<LiveHint> send) : IClientProxy
    {
        public Task SendCoreAsync(string method, object?[] args, CancellationToken ct = default)
        { Assert.Equal("Changed", method); send(Assert.IsType<LiveHint>(Assert.Single(args))); return Task.CompletedTask; }
    }
}
