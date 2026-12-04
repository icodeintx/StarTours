using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using System.Text;
using System.Text.Json;
using StarTours.Infrastructure;
using StarTours.Web;
using Xunit;

namespace StarTours.Tests;

public sealed partial class NavigationTests
{
    [Theory]
    [InlineData("", 409, false)]
    [InlineData("other-pilot", 409, false)]
    [InlineData("pilot-1", 200, true)]
    public async Task Pilot_guard_blocks_missing_or_cross_account_browser_context(string header, int status, bool expectedNext)
    {
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        context.Response.Body = new MemoryStream(); context.Request.Path = "/api/game/state";
        context.Items["account"] = new AccountInfo("pilot-1", "Trader", false, false, false);
        if (header.Length > 0) context.Request.Headers["X-Pilot-ID"] = header;
        var next = false;
        await PilotSessionGuard.Invoke(context, _ => { next = true; return Task.CompletedTask; });
        Assert.Equal(status, context.Response.StatusCode); Assert.Equal(expectedNext, next);
    }

    [Fact]
    public async Task Pilot_guard_requires_initial_password_change_before_game_access()
    {
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        context.Response.Body = new MemoryStream(); context.Request.Path = "/api/game/jumps";
        context.Items["account"] = new AccountInfo("local", "Captain", true, false, true);
        context.Request.Headers["X-Pilot-ID"] = "local";
        var next = false;
        await PilotSessionGuard.Invoke(context, _ => { next = true; return Task.CompletedTask; });
        Assert.Equal(403, context.Response.StatusCode); Assert.False(next);
    }

    [Fact]
    public async Task Real_cookie_handler_validates_account_stamp_and_rejects_revoked_sessions()
    {
        using var store = Store(); await store.Read(game => game.Universe.Id);
        var services = new ServiceCollection(); services.AddLogging(); services.AddDataProtection();
        services.AddSingleton<Microsoft.AspNetCore.DataProtection.IDataProtectionProvider>(new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider());
        services.AddSingleton<TimeProvider>(new FixedClock(Now)); services.AddGameAccounts(Database);
        await using var provider = services.BuildServiceProvider();
        var accounts = provider.GetRequiredService<AccountService>(); var owner = accounts.Bootstrap("Captain");
        var login = accounts.Login("Captain", owner.Password)!;
        await using var signInScope = provider.CreateAsyncScope();
        var signIn = new DefaultHttpContext { RequestServices = signInScope.ServiceProvider };
        signIn.Request.Scheme = "http"; signIn.Request.Host = new HostString("localhost");
        await signIn.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(new ClaimsIdentity([
            new(ClaimTypes.NameIdentifier, login.Account.Id), new(ClaimTypes.Name, login.Account.Username), new("security_stamp", login.SecurityStamp)
        ], CookieAuthenticationDefaults.AuthenticationScheme)));
        var setCookie = Assert.Single(signIn.Response.Headers.SetCookie)!;
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", setCookie, StringComparison.OrdinalIgnoreCase);
        var cookie = setCookie.Split(';')[0];
        async Task<bool> Authenticate()
        {
            await using var scope = provider.CreateAsyncScope();
            var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
            context.Request.Scheme = "http"; context.Request.Host = new HostString("localhost"); context.Request.Headers.Cookie = cookie;
            var result = await context.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            if (result.Succeeded) Assert.Equal(login.Account.Id, Assert.IsType<AccountInfo>(context.Items["account"]).Id);
            return result.Succeeded;
        }
        Assert.True(await Authenticate());
        accounts.ChangePassword(login.Account.Id, owner.Password, "A replacement passphrase 123");
        Assert.False(await Authenticate());
    }

    [Fact]
    public async Task Login_and_initial_password_change_work_after_renewing_a_stale_browser_token()
    {
        using var store = Store(); await store.Read(game => game.Universe.Id);
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
        builder.Services.AddSingleton<TimeProvider>(new FixedClock(Now));
        builder.Services.AddGameAccounts(Database);
        builder.Services.AddSingleton<Microsoft.AspNetCore.DataProtection.IDataProtectionProvider>(new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider());
        builder.Services.AddAntiforgery(options => options.HeaderName = "X-CSRF-TOKEN");
        builder.Services.AddSingleton<LiveGameConnections>(services => new LiveGameConnections(new RecordingHub(),
            services.GetRequiredService<AccountService>(), id => new SqliteGameStore(Database, 250, 1992, new FixedClock(Now), id), new FixedClock(Now)));
        await using var app = builder.Build(); app.MapGameAccounts();
        var accounts = app.Services.GetRequiredService<AccountService>(); var owner = accounts.Bootstrap("Captain");
        var endpoints = ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints).OfType<RouteEndpoint>()
            .ToDictionary(endpoint => endpoint.RoutePattern.RawText!);
        var cookies = new Dictionary<string, string>();
        async Task<JsonElement> Send(string path, object? body = null, string? token = null)
        {
            await using var scope = app.Services.CreateAsyncScope();
            var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
            context.Request.Scheme = "http"; context.Request.Host = new HostString("localhost"); context.Request.Path = path;
            context.Request.Method = body is null ? "GET" : "POST";
            context.Request.Headers.Cookie = string.Join("; ", cookies.Select(pair => pair.Key + "=" + pair.Value));
            if (token is not null) context.Request.Headers["X-CSRF-TOKEN"] = token;
            if (body is not null)
            {
                var json = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(body));
                context.Request.Body = new MemoryStream(json); context.Request.ContentLength = json.Length;
                context.Request.ContentType = "application/json";
                context.Features.Set<Microsoft.AspNetCore.Http.Features.IHttpRequestBodyDetectionFeature>(new RequestHasBody());
            }
            context.Response.Body = new MemoryStream();
            var authentication = await context.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            if (authentication.Principal is not null) context.User = authentication.Principal;
            await endpoints[path].RequestDelegate!(context);
            Assert.Equal(200, context.Response.StatusCode);
            foreach (var header in context.Response.Headers.SetCookie)
            {
                var pair = header!.Split(';')[0].Split('=', 2); cookies[pair[0]] = pair[1];
            }
            context.Response.Body.Position = 0;
            using var document = await JsonDocument.ParseAsync(context.Response.Body);
            return document.RootElement.Clone();
        }
        var stale = (await Send("/api/session")).GetProperty("token").GetString()!;
        cookies.Clear(); // A replaced cookie or another tab makes the old form token unusable.
        var fresh = (await Send("/api/session")).GetProperty("token").GetString()!;
        var credentials = new { username = "Captain", password = owner.Password };
        await Assert.ThrowsAsync<AntiforgeryValidationException>(() => Send("/api/account/login", credentials, stale));
        var signedIn = await Send("/api/account/login", credentials, fresh);
        Assert.True(signedIn.GetProperty("account").GetProperty("mustChangePassword").GetBoolean());
        var authenticated = await Send("/api/session");
        Assert.Equal(owner.Account.Id, authenticated.GetProperty("account").GetProperty("id").GetString());
        var password = new { currentPassword = owner.Password, newPassword = "A replacement passphrase 123" };
        await Assert.ThrowsAsync<AntiforgeryValidationException>(() => Send("/api/account/password", password, fresh));
        await Send("/api/account/password", password, authenticated.GetProperty("token").GetString());
        var changed = await Send("/api/session");
        Assert.False(changed.GetProperty("account").GetProperty("mustChangePassword").GetBoolean());
        Assert.NotNull(accounts.Login("Captain", password.newPassword));
    }

    private sealed class RequestHasBody : Microsoft.AspNetCore.Http.Features.IHttpRequestBodyDetectionFeature
    { public bool CanHaveBody => true; }

    [Fact]
    public async Task Antiforgery_rejects_an_anonymous_request_token_after_login()
    {
        var services = new ServiceCollection(); services.AddLogging(); services.AddDataProtection();
        services.AddSingleton<Microsoft.AspNetCore.DataProtection.IDataProtectionProvider>(new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider());
        services.AddAntiforgery(options => options.HeaderName = "X-CSRF-TOKEN");
        await using var provider = services.BuildServiceProvider();
        var anti = provider.GetRequiredService<IAntiforgery>();
        var anonymous = new DefaultHttpContext { RequestServices = provider };
        anonymous.Request.Scheme = "http";
        var token = anti.GetAndStoreTokens(anonymous);
        var cookie = Assert.Single(anonymous.Response.Headers.SetCookie)!.Split(';')[0];
        var authenticated = new DefaultHttpContext { RequestServices = provider };
        authenticated.Request.Method = "POST"; authenticated.Request.Scheme = "http";
        authenticated.Request.Headers.Cookie = cookie; authenticated.Request.Headers["X-CSRF-TOKEN"] = token.RequestToken;
        authenticated.User = new ClaimsPrincipal(new ClaimsIdentity([new(ClaimTypes.NameIdentifier, "pilot-1")], "test"));
        await Assert.ThrowsAsync<AntiforgeryValidationException>(() => anti.ValidateRequestAsync(authenticated));
    }
}
