namespace Audorix.Ruentis.Api.Identity;

/// <summary>
/// Holds the secret of a device a person signed in on (Phase 157). Each person has their own on a shared
/// browser. It stays after signing out, and is only sent when signing in.
/// </summary>
internal static class DeviceCookie
{
    private const string Prefix = "chatx.device.";
    private const string Path = "/api/v1/auth";

    public static string? Read(HttpContext context, Guid userId) => context.Request.Cookies[Name(userId)];

    public static void Write(HttpContext context, Guid userId, string secret) =>
        context.Response.Cookies.Append(Name(userId), secret, new CookieOptions
        {
            HttpOnly = true,
            IsEssential = true,
            SameSite = SameSiteMode.Lax,
            // As for the session cookie: development allows plain-http localhost.
            Secure = context.Request.IsHttps || !context.RequestServices.GetRequiredService<IHostEnvironment>().IsDevelopment(),
            Path = context.Request.PathBase.Add(Path),
            MaxAge = Application.Sessions.DeviceService.KeptFor,
        });

    private static string Name(Guid userId) => Prefix + userId.ToString("N")[^12..];
}
