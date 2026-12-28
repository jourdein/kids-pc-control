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

    /// <summary>
    /// A new session and its token. The caller is signed in once the controller has the session and the
    /// response has the cookie.
    /// </summary>
    internal static (string Token, Session Session) New(Controller c)
    {
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return (token, new(Hash(token), c.Now + Lifetime));
    }

    internal static bool IsSignedIn(HttpContext context, Controller c) =>
        context.Request.Cookies[Cookie] is { } token && c.HasSession(Hash(token));

    private static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    internal static void SetCookie(HttpContext context, string token) =>
        context.Response.Cookies.Append(Cookie, token, new()
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Strict,
            Path = "/",
            MaxAge = Lifetime,
        });
}
