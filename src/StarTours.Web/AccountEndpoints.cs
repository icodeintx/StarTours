using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.RateLimiting;
using StarTours.Infrastructure;

namespace StarTours.Web;

public sealed record LoginRequest(string Username, string Password);
public sealed record RegisterRequest(string Username, string Password, string Invitation);
public sealed record PasswordRequest(string CurrentPassword, string NewPassword);

public static class AccountEndpoints
{
    public static void AddGameAccounts(this IServiceCollection services, string database)
    {
        services.AddSingleton(sp => new AccountService(database, sp.GetRequiredService<TimeProvider>()));
        services.AddHttpContextAccessor();
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
        {
            options.Cookie.Name = "StarTours.Session";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            options.ExpireTimeSpan = TimeSpan.FromHours(8);
            options.SlidingExpiration = true;
            options.Events.OnRedirectToLogin = context => { context.Response.StatusCode = 401; return Task.CompletedTask; };
            options.Events.OnRedirectToAccessDenied = context => { context.Response.StatusCode = 403; return Task.CompletedTask; };
            options.Events.OnValidatePrincipal = async context =>
            {
                var id = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
                var stamp = context.Principal?.FindFirstValue("security_stamp");
                var service = context.HttpContext.RequestServices.GetRequiredService<AccountService>();
                var account = id is null || stamp is null ? null : service.ValidateSession(id, stamp);
                if (account is null)
                {
                    context.RejectPrincipal();
                    await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                }
                else context.HttpContext.Items["account"] = account;
            };
        });
        services.AddAuthorization();
        services.AddRateLimiter(options =>
        {
            options.OnRejected = async (context, ct) =>
            {
                context.HttpContext.Response.StatusCode = 429;
                await context.HttpContext.Response.WriteAsJsonAsync(new { code = "rate_limited", message = "Too many account requests. Wait a minute and try again." }, ct);
            };
            options.AddPolicy("accounts", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions
                { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0, AutoReplenishment = true }));
        });
    }

    private static Task SignIn(HttpContext context, AccountLogin login) => context.SignInAsync(
        CookieAuthenticationDefaults.AuthenticationScheme,
        new ClaimsPrincipal(new ClaimsIdentity([
            new(ClaimTypes.NameIdentifier, login.Account.Id), new(ClaimTypes.Name, login.Account.Username),
            new(ClaimTypes.Role, login.Account.IsAdmin ? "Admin" : "Player"), new("security_stamp", login.SecurityStamp)
        ], CookieAuthenticationDefaults.AuthenticationScheme)), new AuthenticationProperties { IsPersistent = false });

    public static void MapGameAccounts(this WebApplication app)
    {
        app.MapGet("/api/session", (HttpContext context, IAntiforgery antiforgery, AccountService accounts) =>
            new { token = antiforgery.GetAndStoreTokens(context).RequestToken, account = context.Items["account"] as AccountInfo,
                bootstrapRequired = !accounts.Accounts().Any(), mode = "local-multiplayer" });
        app.MapPost("/api/account/login", async (LoginRequest request, HttpContext context, IAntiforgery antiforgery, AccountService accounts) =>
        {
            await antiforgery.ValidateRequestAsync(context);
            var login = accounts.Login(request.Username, request.Password);
            if (login is null) return Results.Json(new { code = "login_failed", message = "Login failed. Check your credentials or wait if the account is locked." }, statusCode: 401);
            await SignIn(context, login);
            return Results.Ok(new { account = login.Account });
        }).RequireRateLimiting("accounts");
        app.MapPost("/api/account/register", async (RegisterRequest request, HttpContext context, IAntiforgery antiforgery, AccountService accounts) =>
        {
            await antiforgery.ValidateRequestAsync(context);
            var login = accounts.Register(request.Username, request.Password, request.Invitation);
            await SignIn(context, login);
            return Results.Ok(new { account = login.Account });
        }).RequireRateLimiting("accounts");
        app.MapPost("/api/account/logout", async (HttpContext context, IAntiforgery antiforgery, LiveGameConnections live) =>
        {
            await antiforgery.ValidateRequestAsync(context);
            await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            if (context.User.FindFirstValue(ClaimTypes.NameIdentifier) is { } pilotId) await live.DisconnectPilot(pilotId);
            return Results.Ok(new { loggedOut = true });
        });
        app.MapPost("/api/account/password", async (PasswordRequest request, HttpContext context, IAntiforgery antiforgery, AccountService accounts) =>
        {
            await antiforgery.ValidateRequestAsync(context);
            var login = accounts.ChangePassword(context.User.FindFirstValue(ClaimTypes.NameIdentifier)!, request.CurrentPassword, request.NewPassword);
            await SignIn(context, login);
            return Results.Ok(new { account = login.Account });
        }).RequireAuthorization().RequireRateLimiting("accounts");
    }
}
