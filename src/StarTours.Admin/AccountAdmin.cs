using System.Globalization;
using StarTours.Infrastructure;

namespace StarTours.Admin;

internal static class AccountAdmin
{
    internal static async Task<int> Run(string[] args, TextWriter output, string? defaultPath, CancellationToken ct)
    {
        if (args.Length < 2) throw new ArgumentException("Choose account bootstrap/list/suspend/restore/recover or invite create/list/revoke.");
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 2; i < args.Length; i += 2)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal) || i + 1 >= args.Length || !options.TryAdd(args[i], args[i + 1]))
                throw new ArgumentException("Use each option once with its value.");
        }
        var action = args[0] + " " + args[1];
        string[] allowed = action switch
        {
            "account bootstrap" or "account suspend" or "account restore" or "account recover" => ["--database", "--username"],
            "invite create" => ["--database", "--hours"],
            "invite revoke" => ["--database", "--id"],
            "account list" or "invite list" => ["--database"],
            _ => throw new ArgumentException("Unknown account/invitation command. Use --help.")
        };
        if (options.Keys.Any(key => !allowed.Contains(key))) throw new ArgumentException("An option is not valid for this command.");
        string Required(string option) => options.GetValueOrDefault(option) ?? throw new ArgumentException($"{option} is required.");
        var username = allowed.Contains("--username") ? Required("--username") : null;
        var id = action == "invite revoke" ? Required("--id") : null;
        var hours = 72;
        if (options.TryGetValue("--hours", out var raw) && !int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out hours))
            throw new ArgumentException("--hours must be a whole number from 1 to 720.");
        if (hours is < 1 or > 720) throw new ArgumentException("--hours must be from 1 to 720.");
        var database = GameStorage.ResolveDatabasePath(options.GetValueOrDefault("--database") ?? defaultPath ?? Environment.GetEnvironmentVariable("Game__SavePath"));
        if (!File.Exists(database)) throw new FileNotFoundException("Initialize the game database first.", database);
        ct.ThrowIfCancellationRequested();
        using var lease = GameDatabaseLease.Acquire(database);
        using var store = new SqliteGameStore(database, 250, 1992, TimeProvider.System);
        await store.Read(game => game.Universe.Id, ct);
        var accounts = new AccountService(database, TimeProvider.System);
        await output.WriteLineAsync($"Database: {database}");
        switch (action)
        {
            case "account bootstrap":
            case "account recover":
                var credential = action == "account bootstrap" ? accounts.Bootstrap(username!) : accounts.Recover(username!);
                await output.WriteLineAsync($"Pilot: {credential.Account.Username}");
                await output.WriteLineAsync($"Initial password (shown only now): {credential.Password}");
                await output.WriteLineAsync("A password change is required at the next login. Existing sessions were invalidated.");
                if (action == "account bootstrap") await output.WriteLineAsync("This administrator owns the existing local pilot progress.");
                break;
            case "account list":
                foreach (var account in accounts.Accounts()) await output.WriteLineAsync($"{account.Id} | {account.Username} | admin={account.IsAdmin} | suspended={account.Suspended} | password-change={account.MustChangePassword}");
                break;
            case "account suspend": case "account restore":
                accounts.Suspend(username!, action == "account suspend");
                await output.WriteLineAsync("Account updated; previous sessions were invalidated.");
                break;
            case "invite create":
                var invitation = accounts.Invite(hours);
                await output.WriteLineAsync($"Invitation ID: {invitation.Invitation.Id}");
                await output.WriteLineAsync($"Invitation token (shown only now): {invitation.Token}");
                await output.WriteLineAsync($"Expires (UTC): {invitation.Invitation.ExpiresAt:O}. Single use; share privately.");
                break;
            case "invite list":
                foreach (var invite in accounts.Invitations()) await output.WriteLineAsync($"{invite.Id} | expires={invite.ExpiresAt:O} | used={invite.Used} | revoked={invite.Revoked}");
                break;
            case "invite revoke":
                accounts.Revoke(id!); await output.WriteLineAsync("Invitation revoked."); break;
        }
        return 0;
    }
}
