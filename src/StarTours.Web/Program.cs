using System.Security.Claims;
using StarTours.Web;
using System.Net;
using Microsoft.AspNetCore.DataProtection;
using StarTours.Application;
using StarTours.Domain;
using StarTours.Infrastructure;

var builder = WebApplication.CreateBuilder(args);
// A local identity is permitted only in Development and on loopback. Never expose this build through a tunnel.
if (!builder.Environment.IsDevelopment())
    throw new InvalidOperationException("This build is local-development only. Public hosting requires the release hardening checklist.");

builder.Services.AddSingleton(TimeProvider.System);
var savePath = GameStorage.ResolveDatabasePath(builder.Configuration["Game:SavePath"]);
using var databaseLease = GameDatabaseLease.Acquire(savePath);
var keysPath = Path.Combine(Path.GetDirectoryName(savePath)!, "keys");
Directory.CreateDirectory(keysPath);
builder.Services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(keysPath));
builder.Services.AddGameAccounts(savePath);
builder.Services.AddSingleton<UniverseCache>();
builder.Services.AddSingleton<Func<string, SqliteGameStore>>(services => pilotId => new SqliteGameStore(
    savePath,
    builder.Configuration.GetValue("Game:SectorCount", 250), builder.Configuration.GetValue("Game:Seed", 1992),
    services.GetRequiredService<TimeProvider>(), pilotId, services.GetRequiredService<UniverseCache>()));
builder.Services.AddSignalR(options => options.MaximumReceiveMessageSize = 4096);
builder.Services.AddSingleton<LiveGameConnections>();
builder.Services.AddSingleton<IGameNotifications>(services => services.GetRequiredService<LiveGameConnections>());
builder.Services.AddHostedService<PresenceExpiryService>();
builder.Services.AddScoped<IGameStore>(services => new NotifyingGameStore(
    services.GetRequiredService<Func<string, SqliteGameStore>>()(
    services.GetRequiredService<IHttpContextAccessor>().HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier)
        ?? throw new InvalidOperationException("An authenticated pilot is required.")),
    services.GetRequiredService<IGameNotifications>(), services.GetRequiredService<ILogger<NotifyingGameStore>>()));
builder.Services.AddScoped<NavigationService>();
builder.Services.AddScoped<TradingService>();
builder.Services.AddScoped<ShipyardService>();
builder.Services.AddScoped<ShipSettingsService>();
builder.Services.AddScoped<FleetService>();
builder.Services.AddHostedService<RaiderService>();
builder.Services.AddScoped<ProgressionService>();
builder.Services.AddSingleton<ITradeOfferCodec, ProtectedTradeOfferCodec>();
builder.Services.AddAntiforgery(options => options.HeaderName = "X-CSRF-TOKEN");

// Perform migrations with the retained local pilot before accepting account requests.
using (var startupStore = new SqliteGameStore(savePath, builder.Configuration.GetValue("Game:SectorCount", 250),
    builder.Configuration.GetValue("Game:Seed", 1992), TimeProvider.System))
    await startupStore.Read(game => game.Universe.Id);
var app = builder.Build();
app.Use(async (context, next) =>
{
    var address = context.Connection.RemoteIpAddress;
    var host = context.Request.Host.Host;
    // Do not enable forwarded headers: a proxy/tunnel is not a substitute for authentication.
    if (address is null || !IPAddress.IsLoopback(address) ||
        !(host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
          IPAddress.TryParse(host.Trim('[', ']'), out var hostAddress) && IPAddress.IsLoopback(hostAddress)) ||
        context.Request.Headers.ContainsKey("Forwarded") || context.Request.Headers.ContainsKey("X-Forwarded-For"))
    { context.Response.StatusCode = 403; return; }
    if (context.Request.Path.StartsWithSegments("/hubs") && context.Request.Headers.TryGetValue("Origin", out var origin) &&
        (!Uri.TryCreate(origin.ToString(), UriKind.Absolute, out var originUri) ||
         !string.Equals(originUri.GetLeftPart(UriPartial.Authority), $"{context.Request.Scheme}://{context.Request.Host}", StringComparison.OrdinalIgnoreCase)))
    { context.Response.StatusCode = 403; return; }
    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "same-origin";
    if (context.Request.Path.StartsWithSegments("/api")) context.Response.Headers.CacheControl = "no-store";
    try { await next(); }
    catch (GameRuleException error)
    {
        context.Response.StatusCode = 409;
        await context.Response.WriteAsJsonAsync(new { code = error.Code, message = error.Message });
    }
    catch (Microsoft.AspNetCore.Antiforgery.AntiforgeryValidationException)
    {
        context.Response.StatusCode = 400;
        await context.Response.WriteAsJsonAsync(new { code = "session_expired", message = "Refresh the page to renew your local session." });
    }
});
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.Use(PilotSessionGuard.Invoke);
app.MapGameAccounts();
app.MapHub<GameHub>("/hubs/game", options => options.CloseOnAuthenticationExpiration = true).RequireAuthorization();
var gameApi = app.MapGroup("/api/game").RequireAuthorization();
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapGet("/health/live", () => Results.Ok(new { status = "alive", milestone = "navigation" }));
app.MapGet("/health/ready", async (CancellationToken ct) =>
{
    using var store = new SqliteGameStore(savePath, 250, 1992, TimeProvider.System);
    await store.Read(game => game.Universe.Id, ct);
    return Results.Ok(new { status = "ready", persistence = "sqlite" });
});
gameApi.MapGet("/state", (NavigationService game, CancellationToken ct) => game.State(ct));
gameApi.MapGet("/fleet", (FleetService fleet, CancellationToken ct) => fleet.State(ct));
gameApi.MapPost("/fleet", async (FleetRequest request, FleetService fleet, HttpContext context,
    Microsoft.AspNetCore.Antiforgery.IAntiforgery antiforgery, CancellationToken ct) =>
{
    await antiforgery.ValidateRequestAsync(context);
    return await fleet.Execute(request, ct);
});
gameApi.MapGet("/map", (Guid gameId, double x, double y, double width, double height, NavigationService game, CancellationToken ct) =>
    game.MapWindow(new(gameId, x, y, width, height), ct));
gameApi.MapPost("/routes", async (RouteRequest request, NavigationService game, HttpContext context,
    Microsoft.AspNetCore.Antiforgery.IAntiforgery antiforgery, CancellationToken ct) =>
{
    await antiforgery.ValidateRequestAsync(context);
    return await game.Route(request, ct);
});
gameApi.MapPost("/route-steps", async (RouteStepRequest request, NavigationService game, HttpContext context,
    Microsoft.AspNetCore.Antiforgery.IAntiforgery antiforgery, CancellationToken ct) =>
{
    await antiforgery.ValidateRequestAsync(context);
    return await game.RouteStep(request, ct);
});
gameApi.MapGet("/events", (Guid gameId, long? before, int? limit, IGameStore store, CancellationToken ct) =>
    store.Events(gameId, before, limit ?? 20, ct));
gameApi.MapGet("/leaderboard", (Guid? gameId, IGameStore store, CancellationToken ct) => store.Standings(gameId, ct));
gameApi.MapGet("/market-notes", (Guid gameId, string commodity, int? afterSector, IGameStore store, CancellationToken ct) =>
    store.MarketNotes(gameId, commodity, afterSector ?? 0, 50, ct));
gameApi.MapPost("/market-notes", async (RecordMarketNotes request, IGameStore store, TimeProvider clock, HttpContext context,
    Microsoft.AspNetCore.Antiforgery.IAntiforgery antiforgery, CancellationToken ct) =>
{
    await antiforgery.ValidateRequestAsync(context);
    return await store.Update(game =>
    {
        if (game.Universe.Id != request.GameId) throw new GameRuleException("game_changed", "A new universe has begun. Refresh your navigation.");
        game.Player.RequireTradeAccess(game.Universe);
        return NavigationService.View(game, clock.GetUtcNow());
    }, ct);
});
gameApi.MapPost("/tutorial", async (TutorialPreference request, ProgressionService progression, HttpContext context,
    Microsoft.AspNetCore.Antiforgery.IAntiforgery antiforgery, CancellationToken ct) =>
{
    await antiforgery.ValidateRequestAsync(context);
    return await progression.SetTutorial(request, ct);
});
gameApi.MapPost("/jumps", async (JumpRequest request, NavigationService game, HttpContext context,
    Microsoft.AspNetCore.Antiforgery.IAntiforgery antiforgery, CancellationToken ct) =>
{
    await antiforgery.ValidateRequestAsync(context);
    return await game.Jump(request, ct);
});
gameApi.MapPost("/land", async (FlightRequest request, NavigationService game, HttpContext context,
    Microsoft.AspNetCore.Antiforgery.IAntiforgery antiforgery, CancellationToken ct) =>
{
    await antiforgery.ValidateRequestAsync(context);
    return await game.Land(request, ct);
});
gameApi.MapPost("/launch", async (FlightRequest request, NavigationService game, HttpContext context,
    Microsoft.AspNetCore.Antiforgery.IAntiforgery antiforgery, CancellationToken ct) =>
{
    await antiforgery.ValidateRequestAsync(context);
    return await game.Launch(request, ct);
});
gameApi.MapPost("/trade-quotes", async (QuoteRequest request, TradingService trading, HttpContext context,
    Microsoft.AspNetCore.Antiforgery.IAntiforgery antiforgery, CancellationToken ct) =>
{
    await antiforgery.ValidateRequestAsync(context);
    return await trading.Quote(request, ct);
});
gameApi.MapPost("/counteroffers", async (CounterofferRequest request, TradingService trading, HttpContext context,
    Microsoft.AspNetCore.Antiforgery.IAntiforgery antiforgery, CancellationToken ct) =>
{
    await antiforgery.ValidateRequestAsync(context);
    return await trading.Counteroffer(request, ct);
});
gameApi.MapPost("/trades", async (TradeRequest request, TradingService trading, HttpContext context,
    Microsoft.AspNetCore.Antiforgery.IAntiforgery antiforgery, CancellationToken ct) =>
{
    await antiforgery.ValidateRequestAsync(context);
    return await trading.Trade(request, ct);
});
gameApi.MapPost("/ship/settings", async (ShipSettingsRequest request, ShipSettingsService settings, HttpContext context,
    Microsoft.AspNetCore.Antiforgery.IAntiforgery antiforgery, CancellationToken ct) =>
{
    await antiforgery.ValidateRequestAsync(context);
    return await settings.Save(request, ct);
});
gameApi.MapPost("/shipyard/quotes", async (ShipyardQuoteRequest request, ShipyardService shipyard, HttpContext context,
    Microsoft.AspNetCore.Antiforgery.IAntiforgery antiforgery, CancellationToken ct) =>
{
    await antiforgery.ValidateRequestAsync(context);
    return await shipyard.Quote(request, ct);
});
gameApi.MapPost("/shipyard/purchases", async (ShipyardRequest request, ShipyardService shipyard, HttpContext context,
    Microsoft.AspNetCore.Antiforgery.IAntiforgery antiforgery, CancellationToken ct) =>
{
    await antiforgery.ValidateRequestAsync(context);
    return await shipyard.Buy(request, ct);
});
app.MapMethods("/api/{**path}", ["GET", "POST", "PUT", "PATCH", "DELETE", "HEAD", "OPTIONS"],
    () => Results.NotFound(new { code = "not_found", message = "This API endpoint does not exist." }));
app.MapFallbackToFile("index.html");
app.Run();

public partial class Program;
