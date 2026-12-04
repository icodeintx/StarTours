using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using StarTours.Domain;

namespace StarTours.Infrastructure;

public sealed record AccountInfo(string Id, string Username, bool IsAdmin, bool Suspended, bool MustChangePassword);
public sealed record AccountLogin(AccountInfo Account, string SecurityStamp);
public sealed record AccountCredential(AccountInfo Account, string Password);
public sealed record InvitationInfo(string Id, DateTimeOffset ExpiresAt, bool Used, bool Revoked);
public sealed record InvitationCredential(InvitationInfo Invitation, string Token);

/// <summary>SQLite account persistence; passwords use ASP.NET Core Identity's versioned password hasher.</summary>
public sealed class AccountService(string database, TimeProvider clock)
{
    private readonly PasswordHasher<IdentityUser> hasher = new();
    private readonly IdentityUser hashUser = new();
    private readonly string dummyHash = new PasswordHasher<IdentityUser>().HashPassword(new IdentityUser(), Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));

    private SqliteConnection Open()
    {
        SqliteRuntime.Initialize();
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        { DataSource = database, Mode = SqliteOpenMode.ReadWrite, ForeignKeys = true, Pooling = false, DefaultTimeout = 10 }.ToString());
        connection.Open();
        return connection;
    }
    private T Write<T>(Func<SqliteConnection, SqliteTransaction, T> operation)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        var result = operation(connection, transaction);
        transaction.Commit();
        return result;
    }
    private static SqliteCommand Command(SqliteConnection connection, SqliteTransaction? transaction, string sql, params (string Key, object? Value)[] values)
    {
        var command = connection.CreateCommand(); command.Transaction = transaction; command.CommandText = sql;
        foreach (var (key, value) in values) command.Parameters.AddWithValue(key, value ?? DBNull.Value);
        return command;
    }
    private static void Execute(SqliteConnection connection, SqliteTransaction transaction, string sql, params (string Key, object? Value)[] values)
    { using var command = Command(connection, transaction, sql, values); command.ExecuteNonQuery(); }
    private static string Name(string username)
    {
        if (string.IsNullOrWhiteSpace(username) || !Regex.IsMatch(username.Trim(), "^[A-Za-z0-9_]{3,24}$", RegexOptions.CultureInvariant))
            throw new GameRuleException("invalid_username", "Use 3–24 letters, numbers, or underscores for your pilot name.");
        return username.Trim();
    }
    private static void Password(string password)
    {
        if (string.IsNullOrEmpty(password) || password.Length is < 12 or > 128)
            throw new GameRuleException("invalid_password", "Choose a password between 12 and 128 characters.");
    }
    private static string Secret() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private static string HashToken(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public AccountCredential Bootstrap(string username) => Write((connection, transaction) =>
    {
        username = Name(username);
        using var check = Command(connection, transaction, "SELECT COUNT(*) FROM accounts");
        if (Convert.ToInt32(check.ExecuteScalar(), CultureInfo.InvariantCulture) != 0)
            throw new GameRuleException("already_bootstrapped", "An account already exists. Bootstrap never replaces accounts; use recover if needed.");
        var password = Secret();
        Insert(connection, transaction, "local", username, password, true, true);
        return new AccountCredential(new("local", username, true, false, true), password);
    });
    private void Insert(SqliteConnection connection, SqliteTransaction transaction, string id, string username, string password, bool admin, bool change)
    {
        Execute(connection, transaction, """
            INSERT INTO accounts(id,username,normalized_name,password_hash,security_stamp,is_admin,must_change_password,created_at)
            VALUES($id,$name,$normalized,$hash,$stamp,$admin,$change,$at)
            """, ("$id", id), ("$name", username), ("$normalized", username.ToUpperInvariant()), ("$hash", hasher.HashPassword(hashUser, password)),
            ("$stamp", Secret()), ("$admin", admin ? 1 : 0), ("$change", change ? 1 : 0), ("$at", clock.GetUtcNow().ToString("O")));
    }
    public InvitationCredential Invite(int hours = 72)
    {
        if (hours is < 1 or > 720) throw new GameRuleException("invalid_expiry", "Invitation lifetime must be 1–720 hours.");
        return Write((connection, transaction) =>
        {
            using var check = Command(connection, transaction, "SELECT COUNT(*) FROM accounts WHERE is_admin=1 AND suspended=0");
            if (Convert.ToInt32(check.ExecuteScalar(), CultureInfo.InvariantCulture) == 0)
                throw new GameRuleException("bootstrap_required", "Bootstrap the first administrator before creating invitations.");
            var id = Guid.NewGuid().ToString(); var token = Secret(); var expires = clock.GetUtcNow().AddHours(hours);
            Execute(connection, transaction, "INSERT INTO invitations(id,token_hash,expires_at,created_at) VALUES($id,$hash,$expires,$at)",
                ("$id", id), ("$hash", HashToken(token)), ("$expires", expires.ToString("O")), ("$at", clock.GetUtcNow().ToString("O")));
            return new InvitationCredential(new(id, expires, false, false), token);
        });
    }
    public AccountLogin Register(string username, string password, string invitation)
    {
        username = Name(username); Password(password);
        if (invitation is null || invitation.Length != 64 || !invitation.All(Uri.IsHexDigit))
            throw new GameRuleException("invalid_invitation", "This invitation is invalid, expired, revoked, or already used.");
        try
        {
            return Write((connection, transaction) =>
            {
                using var lookup = Command(connection, transaction, "SELECT id,expires_at,used_by,revoked FROM invitations WHERE token_hash=$hash", ("$hash", HashToken(invitation.ToUpperInvariant())));
                using var row = lookup.ExecuteReader();
                if (!row.Read() || !row.IsDBNull(2) || row.GetInt32(3) != 0 || DateTimeOffset.Parse(row.GetString(1), CultureInfo.InvariantCulture) <= clock.GetUtcNow())
                    throw new GameRuleException("invalid_invitation", "This invitation is invalid, expired, revoked, or already used.");
                var inviteId = row.GetString(0); row.Close();
                var id = Guid.NewGuid().ToString(); Insert(connection, transaction, id, username, password, false, false);
                Execute(connection, transaction, "UPDATE invitations SET used_by=$user WHERE id=$id", ("$user", id), ("$id", inviteId));
                return ReadAccount(connection, transaction, "id", id)!.Login;
            });
        }
        catch (SqliteException error) when (error.SqliteErrorCode == 19)
        { throw new GameRuleException("account_unavailable", "That pilot name is unavailable. Choose another name."); }
    }
    private sealed record StoredAccount(AccountLogin Login, string PasswordHash, int Failed, DateTimeOffset? LockedUntil);
    private static StoredAccount? ReadAccount(SqliteConnection connection, SqliteTransaction? transaction, string column, string value)
    {
        // Column is selected by internal callers, never by a request.
        if (column is not ("id" or "normalized_name")) throw new ArgumentException("Invalid account lookup.");
        using var query = Command(connection, transaction, $"SELECT id,username,is_admin,suspended,must_change_password,security_stamp,password_hash,failed_attempts,locked_until FROM accounts WHERE {column}=$value", ("$value", value));
        using var row = query.ExecuteReader();
        return !row.Read() ? null : new(new(new(row.GetString(0), row.GetString(1), row.GetInt32(2) == 1, row.GetInt32(3) == 1, row.GetInt32(4) == 1), row.GetString(5)),
            row.GetString(6), row.GetInt32(7), row.IsDBNull(8) ? null : DateTimeOffset.Parse(row.GetString(8), CultureInfo.InvariantCulture));
    }
    public AccountLogin? Login(string username, string password)
    {
        if (string.IsNullOrWhiteSpace(username) || username.Length > 24 || string.IsNullOrEmpty(password) || password.Length > 128) return null;
        return Write((connection, transaction) =>
        {
            var account = ReadAccount(connection, transaction, "normalized_name", username.Trim().ToUpperInvariant());
            var verified = hasher.VerifyHashedPassword(hashUser, account?.PasswordHash ?? dummyHash, password);
            if (account is null || account.Login.Account.Suspended || account.LockedUntil > clock.GetUtcNow()) return null;
            if (verified == PasswordVerificationResult.Failed)
            {
                var failed = account.LockedUntil.HasValue ? 1 : account.Failed + 1;
                Execute(connection, transaction, "UPDATE accounts SET failed_attempts=$failed,locked_until=$until WHERE id=$id",
                    ("$failed", failed), ("$until", failed >= 5 ? clock.GetUtcNow().AddMinutes(15).ToString("O") : null), ("$id", account.Login.Account.Id));
                return null;
            }
            Execute(connection, transaction, "UPDATE accounts SET failed_attempts=0,locked_until=NULL,password_hash=$hash WHERE id=$id",
                ("$hash", verified == PasswordVerificationResult.SuccessRehashNeeded ? hasher.HashPassword(hashUser, password) : account.PasswordHash), ("$id", account.Login.Account.Id));
            return account.Login;
        });
    }
    public AccountInfo? ValidateSession(string id, string stamp)
    {
        using var connection = Open();
        var stored = ReadAccount(connection, null, "id", id);
        return stored is null || stored.Login.Account.Suspended || stored.Login.SecurityStamp != stamp ? null : stored.Login.Account;
    }
    public AccountLogin ChangePassword(string id, string currentPassword, string newPassword)
    {
        Password(newPassword);
        return Write((connection, transaction) =>
        {
            var stored = ReadAccount(connection, transaction, "id", id);
            if (stored is null || stored.Login.Account.Suspended || string.IsNullOrEmpty(currentPassword) || currentPassword.Length > 128 ||
                hasher.VerifyHashedPassword(hashUser, stored.PasswordHash, currentPassword) == PasswordVerificationResult.Failed)
                throw new GameRuleException("password_incorrect", "The current password is incorrect.");
            if (currentPassword == newPassword) throw new GameRuleException("password_unchanged", "Choose a different new password.");
            Execute(connection, transaction, "UPDATE accounts SET password_hash=$hash,security_stamp=$stamp,must_change_password=0,failed_attempts=0,locked_until=NULL WHERE id=$id",
                ("$hash", hasher.HashPassword(hashUser, newPassword)), ("$stamp", Secret()), ("$id", id));
            return ReadAccount(connection, transaction, "id", id)!.Login;
        });
    }
    public AccountCredential Recover(string username) => Write((connection, transaction) =>
    {
        var stored = ReadAccount(connection, transaction, "normalized_name", Name(username).ToUpperInvariant())
            ?? throw new GameRuleException("account_not_found", "That pilot account does not exist.");
        var password = Secret();
        Execute(connection, transaction, "UPDATE accounts SET password_hash=$hash,security_stamp=$stamp,must_change_password=1,failed_attempts=0,locked_until=NULL WHERE id=$id",
            ("$hash", hasher.HashPassword(hashUser, password)), ("$stamp", Secret()), ("$id", stored.Login.Account.Id));
        return new AccountCredential(stored.Login.Account with { MustChangePassword = true }, password);
    });
    public void Suspend(string username, bool suspended) => Write((connection, transaction) =>
    {
        var stored = ReadAccount(connection, transaction, "normalized_name", Name(username).ToUpperInvariant())
            ?? throw new GameRuleException("account_not_found", "That pilot account does not exist.");
        if (stored.Login.Account.IsAdmin && suspended) throw new GameRuleException("admin_protected", "The bootstrap administrator cannot be suspended through this command.");
        Execute(connection, transaction, "UPDATE accounts SET suspended=$suspended,security_stamp=$stamp WHERE id=$id", ("$suspended", suspended ? 1 : 0), ("$stamp", Secret()), ("$id", stored.Login.Account.Id));
        return 0;
    });
    public AccountInfo[] Accounts()
    {
        using var connection = Open();
        using var query = Command(connection, null, "SELECT id,username,is_admin,suspended,must_change_password FROM accounts ORDER BY normalized_name");
        using var rows = query.ExecuteReader(); var result = new List<AccountInfo>();
        while (rows.Read()) result.Add(new(rows.GetString(0), rows.GetString(1), rows.GetInt32(2) == 1, rows.GetInt32(3) == 1, rows.GetInt32(4) == 1));
        return result.ToArray();
    }
    public InvitationInfo[] Invitations()
    {
        using var connection = Open();
        using var query = Command(connection, null, "SELECT id,expires_at,used_by,revoked FROM invitations ORDER BY created_at DESC");
        using var rows = query.ExecuteReader(); var result = new List<InvitationInfo>();
        while (rows.Read()) result.Add(new(rows.GetString(0), DateTimeOffset.Parse(rows.GetString(1), CultureInfo.InvariantCulture), !rows.IsDBNull(2), rows.GetInt32(3) == 1));
        return result.ToArray();
    }
    public void Revoke(string id) => Write((connection, transaction) =>
    {
        using var command = Command(connection, transaction, "UPDATE invitations SET revoked=1 WHERE id=$id", ("$id", id));
        if (command.ExecuteNonQuery() != 1) throw new GameRuleException("invitation_not_found", "That invitation does not exist.");
        return 0;
    });
}
