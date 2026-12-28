using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using KidsPc.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;

[assembly: InternalsVisibleTo("KidsPc.Web.Tests")]

namespace KidsPc.Web;

/// <summary>The control page and its API, over a <see cref="Controller"/>.</summary>
public static class WebApp
{
    private const int LargestBody = 64 * 1024;
    private const string TimeFormat = "HH:mm";
    private const string ThisPc = "web:this-pc";
    private static readonly string Version = typeof(WebApp).Assembly.GetName().Version!.ToString(3);

    // A missing field must never be read as a default, which could unlock for longer than asked.
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        NumberHandling = JsonNumberHandling.Strict,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    private record LoginBody(string Pin);
    private record UnlockBody(int? Minutes);
    private record TimerBody(int Minutes);
    private record BreakBody(string Day, string Start, string End);
    private record InternetBody(bool On);
    private record AppBody(string Name, string ProcessName);
    private record BlockedBody(bool Blocked);
    private record PinBody(string Current, string Next);

    /// <summary>Marks the one API route that needs no session.</summary>
    private sealed class Anonymous;

    public static void Map(WebApplication app, Controller c, Func<string[]> runningApps)
    {
        app.Use((context, next) => Guard(context, next, c, app.Logger));

        var files = new EmbeddedFileProvider(typeof(WebApp).Assembly, "KidsPc.Web.wwwroot");
        app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files });
        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = files,
            // Always checked again, so that an update never leaves a phone with a mix of old and new files.
            OnPrepareResponse = file => file.Context.Response.Headers.CacheControl = "no-cache",
        });

        var api = app.MapGroup("/api");
        api.MapPost("/login", (HttpContext context) => Login(context, c)).WithMetadata(new Anonymous());
        api.MapGet("/state", () => State(c));
        api.MapPost("/lock", () => Done(c.LockNow));
        api.MapPost("/unlock", (HttpContext context) =>
        {
            var body = Body<UnlockBody>(context);
            return Done(() => c.Unlock(body.Minutes));
        });
        api.MapPost("/timer", (HttpContext context) =>
            c.LockIn(Body<TimerBody>(context).Minutes)
                ? Results.NoContent()
                : Error(StatusCodes.Status409Conflict, "The PC is already locked."));
        api.MapDelete("/timer", () => c.CancelTimer()
            ? Results.NoContent()
            : Error(StatusCodes.Status409Conflict, "The timer has already locked the PC."));
        api.MapPut("/breaks", (HttpContext context) =>
        {
            var breaks = Body<BreakBody[]>(context).Select(ToBreak).ToArray();
            return Done(() => c.SetBreaks(breaks));
        });
        api.MapPut("/internet", (HttpContext context) =>
        {
            var body = Body<InternetBody>(context);
            return Done(() => c.SetInternet(body.On));
        });
        api.MapGet("/running-apps", () => Results.Json(runningApps(), Json));
        api.MapPost("/apps", (HttpContext context) =>
        {
            var body = Body<AppBody>(context);
            return Done(() => c.AddApp(body.Name, body.ProcessName));
        });
        api.MapPut("/apps/{id}", (string id, HttpContext context) =>
        {
            var body = Body<BlockedBody>(context);
            return Done(() => c.SetAppBlocked(id, body.Blocked));
        });
        api.MapDelete("/apps/{id}", (string id) => Done(() => c.RemoveApp(id)));
        api.MapPut("/pin", (HttpContext context) => ChangePin(context, c));

        // Unknown requests under /api get an error as JSON, never anything from the page.
        app.MapFallback("/api/{**path}", () => Error(StatusCodes.Status404NotFound, "There is no such request."));
    }

    /// <summary>
    /// Who a PIN try counts against. The PC can call from any of millions of loopback addresses, so all of
    /// its addresses are one source. An IPv6 device can change address within its /64, so that is one too.
    /// </summary>
    /// <param name="address">The caller's address, if known.</param>
    /// <param name="own">The addresses of this PC.</param>
    internal static string PinSource(IPAddress? address, IEnumerable<IPAddress> own)
    {
        if (address is null)
            return ThisPc;
        address = Unmapped(address);
        // Compared as bytes, to ignore which network interface an IPv6 address was seen on.
        var bytes = address.GetAddressBytes();
        if (IPAddress.IsLoopback(address) || bytes.All(b => b == 0)
            || own.Any(a => Unmapped(a).GetAddressBytes().SequenceEqual(bytes)))
            return ThisPc;
        if (address.AddressFamily != AddressFamily.InterNetworkV6)
            return $"web:{address}";

        Array.Clear(bytes, 8, 8);
        return $"web:{new IPAddress(bytes)}/64";
    }

    private static IPAddress Unmapped(IPAddress address) =>
        address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

    private static string Source(HttpContext context) =>
        PinSource(context.Connection.RemoteIpAddress, NetworkInterface.GetAllNetworkInterfaces()
            .SelectMany(i => i.GetIPProperties().UnicastAddresses)
            .Select(a => a.Address));

    /// <summary>
    /// Runs before every request: sets the security headers, and for the API checks the session and the
    /// body and turns exceptions into error responses.
    /// </summary>
    private static async Task Guard(HttpContext context, RequestDelegate next, Controller c, ILogger logger)
    {
        var (request, response) = (context.Request, context.Response);
        response.Headers.XContentTypeOptions = "nosniff";
        response.Headers["Referrer-Policy"] = "no-referrer";
        response.Headers.XFrameOptions = "DENY";
        response.Headers.ContentSecurityPolicy =
            "default-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";

        if (!request.Path.StartsWithSegments("/api"))
        {
            await next(context);
            return;
        }

        response.Headers.CacheControl = "no-store";
        var changes = !HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method);
        try
        {
            if (context.GetEndpoint()?.Metadata.GetMetadata<Anonymous>() is null && !Sessions.IsSignedIn(context, c))
            {
                await Error(StatusCodes.Status401Unauthorized, "Sign in first.").ExecuteAsync(context);
                return;
            }

            if (changes)
            {
                var body = await ReadBody(request);
                if (body is null)
                {
                    await Error(StatusCodes.Status413PayloadTooLarge, "The request is too large.")
                        .ExecuteAsync(context);
                    return;
                }
                if (body.Length > 0 && !IsJson(request.ContentType))
                {
                    await Error(StatusCodes.Status415UnsupportedMediaType, "The request must be JSON.")
                        .ExecuteAsync(context);
                    return;
                }
                request.Body = new MemoryStream(body);
            }

            await next(context);
        }
        catch (Exception e) when (!response.HasStarted && !context.RequestAborted.IsCancellationRequested)
        {
            var error = e switch
            {
                // Derives from IOException, so it must come before the failure to save.
                BadHttpRequestException b => Error(b.StatusCode, "The request was not understood."),
                JsonException => Error(StatusCodes.Status400BadRequest, "The request was not understood."),
                ArgumentException a when changes => Error(StatusCodes.Status400BadRequest, SafeMessage(a)),
                KeyNotFoundException => Error(StatusCodes.Status404NotFound, e.Message),
                IOException or UnauthorizedAccessException when changes => Error(
                    StatusCodes.Status503ServiceUnavailable,
                    "This could not be saved, so it may be lost when the PC restarts."),
                _ => null,
            };
            if (error is null or IStatusCodeHttpResult { StatusCode: StatusCodes.Status503ServiceUnavailable })
                logger.LogError(e, "{Method} {Path} failed.", request.Method, request.Path);
            error ??= Error(StatusCodes.Status500InternalServerError, "Something went wrong.");
            await error.ExecuteAsync(context);
        }
    }

    /// <summary>Returns null if the body is larger than allowed.</summary>
    private static async Task<byte[]?> ReadBody(HttpRequest request)
    {
        var buffer = new byte[LargestBody + 1];
        var length = await request.Body.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false,
            request.HttpContext.RequestAborted);
        return length > LargestBody ? null : buffer[..length];
    }

    private static bool IsJson(string? contentType) =>
        MediaTypeHeaderValue.TryParse(contentType, out var type)
            && type.MediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase);

    /// <summary>Reads the body that <see cref="Guard"/> has buffered.</summary>
    /// <exception cref="JsonException">It is not what was expected.</exception>
    private static T Body<T>(HttpContext context) where T : class =>
        JsonSerializer.Deserialize<T>(((MemoryStream)context.Request.Body).ToArray(), Json)
            ?? throw new JsonException();

    // The exception adds the parameter's name, which means nothing to a parent.
    private static string SafeMessage(ArgumentException e) =>
        e.ParamName is null ? e.Message : e.Message.Replace($" (Parameter '{e.ParamName}')", "");

    private static IResult Error(int status, string message) =>
        Results.Json(new { error = message }, Json, statusCode: status);

    private static IResult Done(Action action)
    {
        action();
        return Results.NoContent();
    }

    // With the PC's time and zone, as someone who is not signed in cannot read them from the state.
    private static IResult Paused(Controller c, string source)
    {
        var now = c.Now;
        return Results.Json(
            new { pausedUntil = c.PausedUntil(source) ?? now, now, timeZone = c.Settings.TimeZoneId },
            Json, statusCode: StatusCodes.Status429TooManyRequests);
    }

    private static IResult WrongPin() => Error(StatusCodes.Status401Unauthorized, "Wrong PIN.");

    private static IResult Login(HttpContext context, Controller c)
    {
        var pin = Body<LoginBody>(context).Pin;
        var source = Source(context);
        var (token, session) = Sessions.New(c);
        switch (c.SignIn(pin, source, session))
        {
            case PinResult.Ok:
                Sessions.SetCookie(context, token);
                return Results.NoContent();
            case PinResult.Paused:
                return Paused(c, source);
            default:
                return WrongPin();
        }
    }

    private static IResult ChangePin(HttpContext context, Controller c)
    {
        var body = Body<PinBody>(context);
        var source = Source(context);
        if (c.PausedUntil(source) is not null)
            return Paused(c, source);

        // Changing the PIN signs everyone out, so the caller needs a new session.
        var (token, session) = Sessions.New(c);
        try
        {
            if (!c.ChangePin(body.Current, body.Next, source, session))
                return WrongPin();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException
            && c.HasSession(session.TokenHash))
        {
            // The new PIN applies but is not saved. The caller stays signed in to be told so.
            Sessions.SetCookie(context, token);
            throw;
        }
        Sessions.SetCookie(context, token);
        return Results.NoContent();
    }

    private static Break ToBreak(BreakBody? b)
    {
        // Only the names, as Enum.Parse would also take numbers and lists.
        var day = Array.FindIndex(Enum.GetNames<DayOfWeek>(),
            name => name.Equals(b?.Day, StringComparison.OrdinalIgnoreCase));
        if (day < 0 || !TryTime(b!.Start, out var start) || !TryTime(b.End, out var end))
            throw new ArgumentException("A break needs a day such as Monday, and times such as 13:00.");
        return new((DayOfWeek)day, start, end);
    }

    private static bool TryTime(string text, out TimeOnly time) =>
        TimeOnly.TryParseExact(text, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    private static IResult State(Controller c)
    {
        var (settings, state, decision, now) = c.Snapshot();
        var unlocked = !decision.Locked && state.Action == ActionKind.Unlock && now < state.UnlockUntil;
        return Results.Json(new
        {
            now,
            decision.Locked,
            reason = JsonNamingPolicy.CamelCase.ConvertName(decision.Reason.ToString()),
            decision.Until,
            unlockUntil = unlocked ? state.UnlockUntil : null,
            state.TimerAt,
            nextBreak = RuleEngine.NextBreakStart(settings, now),
            settings.InternetOn,
            apps = settings.Apps.Select(a => new { a.Id, a.Name, a.ProcessNames, a.Blocked }),
            breaks = settings.Breaks.Select(b => new
            {
                day = b.Day.ToString(),
                start = b.Start.ToString(TimeFormat, CultureInfo.InvariantCulture),
                end = b.End.ToString(TimeFormat, CultureInfo.InvariantCulture),
            }),
            timeZone = settings.TimeZoneId,
            version = Version,
        }, Json);
    }
}
