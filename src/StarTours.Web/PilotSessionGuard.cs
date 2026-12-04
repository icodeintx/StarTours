using StarTours.Infrastructure;

namespace StarTours.Web;

public static class PilotSessionGuard
{
    public static async Task Invoke(HttpContext context, RequestDelegate next)
    {
        if (context.Request.Path.StartsWithSegments("/api/game") && context.Items["account"] is AccountInfo current)
        {
            if (context.Request.Headers["X-Pilot-ID"].ToString() != current.Id)
            {
                context.Response.StatusCode = 409;
                await context.Response.WriteAsJsonAsync(new { code = "pilot_changed", message = "The signed-in pilot changed in another tab. Refresh to load the active pilot." });
                return;
            }
            if (current.MustChangePassword)
            {
                context.Response.StatusCode = 403;
                await context.Response.WriteAsJsonAsync(new { code = "password_change_required", message = "Change your initial password before entering the universe." });
                return;
            }
        }
        await next(context);
    }
}
