using System.Security.Cryptography;
using System.Text;
using KidsPc.Core;
using Microsoft.AspNetCore.Http;

namespace KidsPc.Web;

/// <summary>Signed-in devices. The cookie holds a random token; only its SHA-256 is saved.</summary>
internal static class Sessions
{
    private const string Cookie = "kidspc-session";
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(30);

    /// <summary>Signs the caller in.</summary>
    /// <exception cref="IOException">The session could not be saved, and no cookie was set.</exception>
    internal static void Start(HttpContext context, Controller c)
    {
        var token = NewToken();
        c.AddSession(new(Hash(token), c.Now + Lifetime));
        SetCookie(context, token);
    }

    /// <summary>
    /// Signs the caller in even if the session cannot be saved, for a caller who was signed in already.
    /// </summary>
    internal static void Renew(HttpContext context, Controller c)
    {
        var token = NewToken();
        try
        {
            c.AddSession(new(Hash(token), c.Now + Lifetime));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // It still works until the PC restarts, and losing it then only means signing in again.
        }
        SetCookie(context, token);
    }

    internal static bool IsSignedIn(HttpContext context, Controller c) =>
        context.Request.Cookies[Cookie] is { } token && c.HasSession(Hash(token));

    private static string NewToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static void SetCookie(HttpContext context, string token) =>
        context.Response.Cookies.Append(Cookie, token, new()
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Strict,
            Path = "/",
            MaxAge = Lifetime,
        });
}
