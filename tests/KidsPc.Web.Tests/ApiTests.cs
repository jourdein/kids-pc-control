using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using KidsPc.Core;

namespace KidsPc.Web.Tests;

public sealed class ApiTests : IAsyncLifetime
{
    private TestApp _pc = null!;

    public async Task InitializeAsync() => _pc = await TestApp.Create();

    public Task DisposeAsync()
    {
        _pc.Dispose();
        return Task.CompletedTask;
    }

    private static readonly (string Method, string Path)[] Routes =
    [
        ("GET", "/api/state"), ("POST", "/api/lock"), ("POST", "/api/unlock"), ("POST", "/api/timer"),
        ("DELETE", "/api/timer"), ("PUT", "/api/breaks"), ("PUT", "/api/internet"), ("GET", "/api/running-apps"),
        ("POST", "/api/apps"), ("PUT", "/api/apps/roblox"), ("DELETE", "/api/apps/roblox"), ("PUT", "/api/pin"),
    ];

    [Fact]
    public async Task EveryRouteButLoginNeedsASession()
    {
        var unknown = new[] { ("GET", "/api"), ("GET", "/api/nothing"), ("GET", "/api/login"),
            ("GET", "/API/State"), ("GET", "/api/index.html") };
        foreach (var (method, path) in Routes.Concat(unknown))
            foreach (var cookie in new[] { null, "kidspc-session=forged" })
            {
                var response = await _pc.Send(new(method), path, cookie: cookie);
                Assert.True(response.StatusCode == HttpStatusCode.Unauthorized,
                    $"{method} {path}: {response.StatusCode}");
            }
        Assert.Equal(ActionKind.None, _pc.Controller.State.Action);
    }

    [Fact]
    public async Task UnknownApiRoutesAreNotFoundAndNeverThePage()
    {
        var cookie = await _pc.SignIn();
        foreach (var (method, path) in new[] { ("GET", "/api"), ("GET", "/api/nothing"), ("GET", "/api/lock"),
            ("GET", "/api/index.html") })
        {
            var response = await _pc.Send(new(method), path, cookie: cookie);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
            Assert.NotEmpty((await TestApp.Json(response)).GetProperty("error").GetString()!);
        }
    }

    [Fact]
    public async Task TheCookieIsLockedDownAndOnlyItsHashIsSaved()
    {
        var response = await _pc.Login();

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var header = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        var parts = header.Split(';').Select(p => p.Trim().ToLowerInvariant()).ToList();
        Assert.Contains("httponly", parts);
        Assert.Contains("secure", parts);
        Assert.Contains("samesite=strict", parts);
        Assert.Contains("path=/", parts);
        Assert.Contains($"max-age={30 * 24 * 60 * 60}", parts);

        var token = TestApp.CookieOf(response).Split('=', 2)[1];
        var bytes = Convert.FromBase64String(token.Replace('-', '+').Replace('_', '/') + "=");
        Assert.Equal(32, bytes.Length);
        var session = Assert.Single(_pc.Controller.State.Sessions);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))), session.TokenHash);
        Assert.Equal(TestApp.Start.AddDays(30), session.ExpiresAt);
    }

    [Fact]
    public async Task LockThenStateReportsLocked()
    {
        var cookie = await _pc.SignIn();

        Assert.Equal(HttpStatusCode.NoContent,
            (await _pc.Send(HttpMethod.Post, "/api/lock", cookie: cookie)).StatusCode);

        var state = await _pc.State(cookie);
        Assert.True(state.GetProperty("locked").GetBoolean());
        Assert.Equal("lockNow", state.GetProperty("reason").GetString());
        Assert.Equal(JsonValueKind.Null, state.GetProperty("until").ValueKind);
    }

    [Fact]
    public async Task StateHasExactlyTheListedFields()
    {
        var cookie = await _pc.SignIn();
        _pc.Controller.SetBreaks([new(DayOfWeek.Monday, new(13, 0), new(15, 30))]);

        var state = await _pc.State(cookie);

        Assert.Equal(["now", "locked", "reason", "until", "unlockUntil", "timerAt", "nextBreak", "internetOn",
            "apps", "breaks", "timeZone", "version"], state.EnumerateObject().Select(p => p.Name));
        Assert.Equal(TestApp.Start, state.GetProperty("now").GetDateTimeOffset());
        Assert.False(state.GetProperty("locked").GetBoolean());
        Assert.Equal("none", state.GetProperty("reason").GetString());
        Assert.Equal(JsonValueKind.Null, state.GetProperty("unlockUntil").ValueKind);
        Assert.Equal(JsonValueKind.Null, state.GetProperty("timerAt").ValueKind);
        Assert.Equal(TestApp.Start.AddHours(3), state.GetProperty("nextBreak").GetDateTimeOffset());
        Assert.Matches(@"T\d\d:\d\d:\d\d.*(Z|[+-]\d\d:\d\d)$", state.GetProperty("nextBreak").GetString());
        Assert.True(state.GetProperty("internetOn").GetBoolean());
        Assert.Equal("Asia/Kuala_Lumpur", state.GetProperty("timeZone").GetString());
        Assert.Matches(@"^\d+\.\d+\.\d+$", state.GetProperty("version").GetString());
        var app = Assert.Single(state.GetProperty("apps").EnumerateArray());
        Assert.Equal(["id", "name", "processNames", "blocked"], app.EnumerateObject().Select(p => p.Name));
        var rest = Assert.Single(state.GetProperty("breaks").EnumerateArray());
        Assert.Equal("""{"day":"Monday","start":"13:00","end":"15:30"}""", rest.GetRawText());
    }

    [Fact]
    public async Task StateHoldsNoSecrets()
    {
        await _pc.Login(TestApp.WrongPin, "192.168.1.9");
        var cookie = await _pc.SignIn();

        var text = await (await _pc.Send(HttpMethod.Get, "/api/state", cookie: cookie)).Content.ReadAsStringAsync();

        var secrets = TestApp.PinHash.Split('$')[2..]
            .Append(_pc.Controller.State.Sessions[0].TokenHash)
            .Append(cookie.Split('=', 2)[1])
            .Append("S-1-5-21-1000").Append("aa-bb-cc-dd-ee-ff").Append("192.168.1.9")
            .Append("pinHash").Append("sessions").Append("pathContains");
        foreach (var secret in secrets)
            Assert.DoesNotContain(secret, text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task StateDuringABreakAndUnlockingUntilTheNextOne()
    {
        var cookie = await _pc.SignIn();
        _pc.Controller.SetBreaks([new(DayOfWeek.Monday, new(9, 0), new(11, 0)),
            new(DayOfWeek.Monday, new(13, 0), new(15, 0))]);

        var state = await _pc.State(cookie);
        Assert.True(state.GetProperty("locked").GetBoolean());
        Assert.Equal("break", state.GetProperty("reason").GetString());
        Assert.Equal(TestApp.Start.AddHours(1), state.GetProperty("until").GetDateTimeOffset());
        Assert.Equal(TestApp.Start.AddHours(3), state.GetProperty("nextBreak").GetDateTimeOffset());

        await _pc.Send(HttpMethod.Post, "/api/unlock", """{"minutes":null}""", cookie);

        state = await _pc.State(cookie);
        Assert.False(state.GetProperty("locked").GetBoolean());
        Assert.Equal(TestApp.Start.AddHours(3), state.GetProperty("unlockUntil").GetDateTimeOffset());
    }

    [Fact]
    public async Task StateAwayFromHome()
    {
        var cookie = await _pc.SignIn();
        for (var i = 0; i <= 10; i++)
        {
            _pc.Controller.ObserveHome(false);
            _pc.Clock.Advance(TimeSpan.FromSeconds(30));
        }

        var state = await _pc.State(cookie);

        Assert.True(state.GetProperty("locked").GetBoolean());
        Assert.Equal("away", state.GetProperty("reason").GetString());
        Assert.Equal(JsonValueKind.Null, state.GetProperty("until").ValueKind);
    }

    [Fact]
    public async Task UnlockAndTimerShowInTheState()
    {
        var cookie = await _pc.SignIn();
        await _pc.Send(HttpMethod.Post, "/api/lock", cookie: cookie);

        var unlock = await _pc.Send(HttpMethod.Post, "/api/unlock", new { minutes = 15 }, cookie);
        Assert.Equal(HttpStatusCode.NoContent, unlock.StatusCode);
        var state = await _pc.State(cookie);
        Assert.False(state.GetProperty("locked").GetBoolean());
        Assert.Equal(TestApp.Start.AddMinutes(15), state.GetProperty("unlockUntil").GetDateTimeOffset());

        var timer = await _pc.Send(HttpMethod.Post, "/api/timer", new { minutes = 5 }, cookie);
        Assert.Equal(HttpStatusCode.NoContent, timer.StatusCode);
        Assert.Equal(TestApp.Start.AddMinutes(5),
            (await _pc.State(cookie)).GetProperty("timerAt").GetDateTimeOffset());

        _pc.Advance(5);
        state = await _pc.State(cookie);
        Assert.Equal("timer", state.GetProperty("reason").GetString());
        Assert.Equal(JsonValueKind.Null, state.GetProperty("unlockUntil").ValueKind);

        var late = await _pc.Send(HttpMethod.Post, "/api/timer", new { minutes = 5 }, cookie);
        Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);
    }

    [Fact]
    public async Task AnExpiredUnlockIsNotReported()
    {
        var cookie = await _pc.SignIn();
        await _pc.Send(HttpMethod.Post, "/api/unlock", new { minutes = 15 }, cookie);
        _pc.Advance(15);

        Assert.Equal(JsonValueKind.Null, (await _pc.State(cookie)).GetProperty("unlockUntil").ValueKind);
    }

    [Fact]
    public async Task UnlockWithNullMinutesLastsUntilTheNextBreak()
    {
        var cookie = await _pc.SignIn();

        var response = await _pc.Send(HttpMethod.Post, "/api/unlock", """{"minutes":null}""", cookie);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(TestApp.Start.AddHours(24), _pc.Controller.State.UnlockUntil);
    }

    [Fact]
    public async Task CancellingTheTimer()
    {
        var cookie = await _pc.SignIn();
        await _pc.Send(HttpMethod.Post, "/api/timer", new { minutes = 720 }, cookie);
        Assert.NotNull(_pc.Controller.State.TimerAt);

        var response = await _pc.Send(HttpMethod.Delete, "/api/timer", cookie: cookie);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Null(_pc.Controller.State.TimerAt);
    }

    [Fact]
    public async Task CancellingATimerThatHasLockedThePcIsRefused()
    {
        var cookie = await _pc.SignIn();
        await _pc.Send(HttpMethod.Post, "/api/timer", new { minutes = 15 }, cookie);
        _pc.Advance(15);

        var response = await _pc.Send(HttpMethod.Delete, "/api/timer", cookie: cookie);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("The timer has already locked the PC.",
            (await TestApp.Json(response)).GetProperty("error").GetString());
        Assert.Equal("timer", (await _pc.State(cookie)).GetProperty("reason").GetString());
    }

    [Fact]
    public async Task BreaksInternetAndAppsCanBeChanged()
    {
        var cookie = await _pc.SignIn();
        async Task Ok(HttpMethod method, string path, object? body = null) => Assert.Equal(
            HttpStatusCode.NoContent, (await _pc.Send(method, path, body, cookie)).StatusCode);

        await Ok(HttpMethod.Put, "/api/breaks", """[{"day":"friday","start":"22:00","end":"07:05"}]""");
        Assert.Equal(new Break(DayOfWeek.Friday, new(22, 0), new(7, 5)), Assert.Single(_pc.Controller.Settings.Breaks));
        await Ok(HttpMethod.Put, "/api/breaks", "[]");
        Assert.Empty(_pc.Controller.Settings.Breaks);

        await Ok(HttpMethod.Put, "/api/internet", new { on = false });
        Assert.False(_pc.Controller.Settings.InternetOn);

        await Ok(HttpMethod.Put, "/api/apps/roblox", new { blocked = false });
        Assert.False(_pc.Controller.Settings.Apps[0].Blocked);

        await Ok(HttpMethod.Post, "/api/apps", new { name = "Notepad", processName = "notepad.exe" });
        var added = _pc.Controller.Settings.Apps[1];
        Assert.Equal("notepad", Assert.Single(added.ProcessNames));

        await Ok(HttpMethod.Delete, $"/api/apps/{added.Id}");
        Assert.Single(_pc.Controller.Settings.Apps);
    }

    [Fact]
    public async Task RunningAppsListsProcessNames()
    {
        var cookie = await _pc.SignIn();

        var response = await _pc.Send(HttpMethod.Get, "/api/running-apps", cookie: cookie);

        Assert.Equal("""["notepad","RobloxPlayerBeta"]""", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task AnUnexpectedErrorGivesNothingAway()
    {
        var cookie = await _pc.SignIn();
        _pc.RunningApps = () => throw new ArgumentException("secret detail");

        var response = await _pc.Send(HttpMethod.Get, "/api/running-apps", cookie: cookie);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("""{"error":"Something went wrong."}""", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("POST", "/api/unlock", "{}")]
    [InlineData("POST", "/api/unlock", """{"minute":15}""")]
    [InlineData("POST", "/api/unlock", """{"minutes":"15"}""")]
    [InlineData("POST", "/api/unlock", """{"minutes":20}""")]
    [InlineData("POST", "/api/unlock", """{"minutes":15.5}""")]
    [InlineData("POST", "/api/unlock", "null")]
    [InlineData("POST", "/api/unlock", "not json")]
    [InlineData("POST", "/api/unlock", null)]
    [InlineData("POST", "/api/timer", "{}")]
    [InlineData("POST", "/api/timer", """{"minutes":null}""")]
    [InlineData("POST", "/api/timer", """{"minutes":0}""")]
    [InlineData("POST", "/api/timer", """{"minutes":721}""")]
    [InlineData("PUT", "/api/breaks", "{}")]
    [InlineData("PUT", "/api/breaks", "[null]")]
    [InlineData("PUT", "/api/breaks", """[{"start":"13:00","end":"15:00"}]""")]
    [InlineData("PUT", "/api/breaks", """[{"day":"Monday","end":"15:00"}]""")]
    [InlineData("PUT", "/api/breaks", """[{"day":"Monday","start":"13:00","end":null}]""")]
    [InlineData("PUT", "/api/breaks", """[{"day":"Mon","start":"13:00","end":"15:00"}]""")]
    [InlineData("PUT", "/api/breaks", """[{"day":"1","start":"13:00","end":"15:00"}]""")]
    [InlineData("PUT", "/api/breaks", """[{"day":"Monday","start":"1pm","end":"15:00"}]""")]
    [InlineData("PUT", "/api/breaks", """[{"day":"Monday","start":"13:00","end":"13:00"}]""")]
    [InlineData("PUT", "/api/internet", "{}")]
    [InlineData("PUT", "/api/internet", """{"on":null}""")]
    [InlineData("POST", "/api/apps", """{"name":"Notepad"}""")]
    [InlineData("POST", "/api/apps", """{"name":null,"processName":"notepad"}""")]
    [InlineData("POST", "/api/apps", """{"name":"Shell","processName":"explorer"}""")]
    [InlineData("PUT", "/api/apps/roblox", "{}")]
    [InlineData("PUT", "/api/pin", """{"next":"222222"}""")]
    [InlineData("PUT", "/api/pin", """{"current":"123456"}""")]
    [InlineData("PUT", "/api/pin", """{"current":"123456","next":"12345"}""")]
    public async Task InvalidBodiesAreRefusedAndChangeNothing(string method, string path, string? body)
    {
        var cookie = await _pc.SignIn();
        var (settings, state) = (_pc.Controller.Settings, _pc.Controller.State);

        var response = await _pc.Send(new(method), path, body, cookie);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = (await TestApp.Json(response)).GetProperty("error").GetString()!;
        Assert.NotEmpty(error);
        Assert.DoesNotContain("Parameter", error);
        Assert.DoesNotContain("Exception", error);
        Assert.Same(settings, _pc.Controller.Settings);
        Assert.Same(state, _pc.Controller.State);
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{"pin":null}""")]
    [InlineData("""{"pin":123456}""")]
    [InlineData("nonsense")]
    public async Task AnInvalidLoginBodyIsRefused(string body)
    {
        var response = await _pc.Send(HttpMethod.Post, "/api/login", body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(_pc.Controller.State.PinFailures);
    }

    [Theory]
    [InlineData("PUT", "/api/apps/nothing", """{"blocked":true}""")]
    [InlineData("DELETE", "/api/apps/nothing", null)]
    public async Task UnknownAppsAreNotFound(string method, string path, string? body)
    {
        var cookie = await _pc.SignIn();

        var response = await _pc.Send(new(method), path, body, cookie);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.NotEmpty((await TestApp.Json(response)).GetProperty("error").GetString()!);
    }

    [Theory]
    [InlineData("text/plain")]
    [InlineData("application/x-www-form-urlencoded")]
    [InlineData(null)]
    public async Task ABodyMustBeJson(string? type)
    {
        var cookie = await _pc.SignIn();
        foreach (var (method, path) in Routes.Where(r => r.Method != "GET").Append(("POST", "/api/login")))
        {
            var content = new ByteArrayContent("""{"minutes":15,"pin":"123456"}"""u8.ToArray());
            if (type is not null)
                content.Headers.ContentType = new(type);

            var response = await _pc.Send(new(method), path, content, cookie);

            Assert.True(response.StatusCode == HttpStatusCode.UnsupportedMediaType,
                $"{method} {path}: {response.StatusCode}");
        }
        Assert.Equal(ActionKind.None, _pc.Controller.State.Action);
    }

    [Fact]
    public async Task ABodyOver64KilobytesIsRefused()
    {
        var cookie = await _pc.SignIn();
        var padding = new string(' ', 64 * 1024);
        var tooLong = "[]" + padding[1..];
        var longest = "[]" + padding[2..];

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge,
            (await _pc.Send(HttpMethod.Put, "/api/breaks", tooLong, cookie)).StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge,
            (await _pc.Send(HttpMethod.Post, "/api/login", tooLong)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await _pc.Send(HttpMethod.Put, "/api/breaks", longest, cookie)).StatusCode);
    }

    [Fact]
    public async Task TheSixthTryAfterFiveWrongPinsIsPaused()
    {
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await _pc.Login(TestApp.WrongPin)).StatusCode);

        var response = await _pc.Login();

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        var body = await TestApp.Json(response);
        Assert.Equal(TestApp.Start.AddMinutes(5), body.GetProperty("pausedUntil").GetDateTimeOffset());
        Assert.Equal(TestApp.Start, body.GetProperty("now").GetDateTimeOffset());
        Assert.Equal("Asia/Kuala_Lumpur", body.GetProperty("timeZone").GetString());
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task EveryAddressOfThisPcSharesOneCountOfTries()
    {
        foreach (var address in new[] { "127.0.0.1", "127.0.0.2", "127.9.8.7", "::1", "::ffff:127.0.0.3" })
            await _pc.Login(TestApp.WrongPin, address);

        Assert.Equal(HttpStatusCode.TooManyRequests, (await _pc.Login(address: "127.200.0.1")).StatusCode);
        Assert.Equal("web:this-pc", Assert.Single(_pc.Controller.State.PinFailures).Key);
        Assert.Equal(HttpStatusCode.NoContent, (await _pc.Login(address: "192.168.1.9")).StatusCode);
    }

    [Fact]
    public async Task ForwardedHeadersAreNotTrusted()
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/login")
        {
            Content = new StringContent($$"""{"pin":"{{TestApp.WrongPin}}"}""", Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("X-Forwarded-For", "192.168.1.200");
        request.Headers.Add("Forwarded", "for=192.168.1.200");

        await _pc.Client.SendAsync(request);

        Assert.Equal("web:this-pc", Assert.Single(_pc.Controller.State.PinFailures).Key);
    }

    [Fact]
    public async Task ASessionSurvivesARestart()
    {
        var cookie = await _pc.SignIn();

        await _pc.Restart();

        await _pc.State(cookie);
    }

    [Fact]
    public async Task ASessionLastsThirtyDays()
    {
        var cookie = await _pc.SignIn();

        _pc.Clock.Advance(TimeSpan.FromDays(30) - TimeSpan.FromSeconds(1));
        await _pc.State(cookie);
        _pc.Clock.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await _pc.Send(HttpMethod.Get, "/api/state", cookie: cookie)).StatusCode);
    }

    [Fact]
    public async Task ChangingThePinSignsOthersOutAndTheCallerStaysIn()
    {
        var other = await _pc.SignIn();
        var cookie = await _pc.SignIn();

        var response = await _pc.Send(HttpMethod.Put, "/api/pin",
            new { current = TestApp.Pin, next = "222222" }, cookie);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var fresh = TestApp.CookieOf(response);
        Assert.NotEqual(cookie, fresh);
        await _pc.State(fresh);
        foreach (var old in new[] { other, cookie })
            Assert.Equal(HttpStatusCode.Unauthorized,
                (await _pc.Send(HttpMethod.Get, "/api/state", cookie: old)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await _pc.Login("222222")).StatusCode);
    }

    [Fact]
    public async Task ChangingThePinWithAWrongOneIsRefusedThenPaused()
    {
        var cookie = await _pc.SignIn();
        var body = new { current = TestApp.WrongPin, next = "222222" };

        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Unauthorized,
                (await _pc.Send(HttpMethod.Put, "/api/pin", body, cookie)).StatusCode);
        var paused = await _pc.Send(HttpMethod.Put, "/api/pin",
            new { current = TestApp.Pin, next = "222222" }, cookie);

        Assert.Equal(HttpStatusCode.TooManyRequests, paused.StatusCode);
        Assert.Equal(TestApp.Start.AddMinutes(5),
            (await TestApp.Json(paused)).GetProperty("pausedUntil").GetDateTimeOffset());
        await _pc.State(cookie);
    }

    [Fact]
    public async Task AFailedSaveIsReportedButTheActionStillApplies()
    {
        var cookie = await _pc.SignIn();
        _pc.BreakSaving();

        var response = await _pc.Send(HttpMethod.Post, "/api/lock", cookie: cookie);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Contains("restart", (await TestApp.Json(response)).GetProperty("error").GetString());
        Assert.Equal(ActionKind.LockNow, _pc.Controller.State.Action);
        Assert.True((await _pc.State(cookie)).GetProperty("locked").GetBoolean());
    }

    [Fact]
    public async Task TheRightPinSignsInEvenIfSavingFails()
    {
        _pc.BreakSaving();

        var response = await _pc.Login();

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var cookie = TestApp.CookieOf(response);
        await _pc.State(cookie);
        // Later actions still report that the disk cannot be written.
        Assert.Equal(HttpStatusCode.ServiceUnavailable,
            (await _pc.Send(HttpMethod.Post, "/api/lock", cookie: cookie)).StatusCode);
    }

    [Fact]
    public async Task WrongPinsAreStillCountedAndPausedIfSavingFails()
    {
        _pc.BreakSaving();

        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await _pc.Login(TestApp.WrongPin)).StatusCode);

        Assert.Equal(HttpStatusCode.TooManyRequests, (await _pc.Login()).StatusCode);
    }

    [Fact]
    public async Task AWrongCurrentPinIsRefusedAndCountedEvenIfSavingFails()
    {
        var cookie = await _pc.SignIn();
        _pc.BreakSaving();
        var body = new { current = TestApp.WrongPin, next = "222222" };

        for (var i = 1; i <= 5; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized,
                (await _pc.Send(HttpMethod.Put, "/api/pin", body, cookie)).StatusCode);
            Assert.Equal(i, _pc.Controller.State.PinFailures["web:this-pc"].Count);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests,
            (await _pc.Send(HttpMethod.Put, "/api/pin", body, cookie)).StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedSignInsPushNoSessionOut(bool savingFails)
    {
        var oldest = await _pc.SignIn();
        for (var i = 1; i < 20; i++)
            _pc.Controller.AddSession(new($"other-{i}", TestApp.Start.AddDays(1)));
        var sessions = _pc.Controller.State.Sessions;
        if (savingFails)
            _pc.BreakSaving();

        for (var i = 0; i < 6; i++)
            await _pc.Login(TestApp.WrongPin);

        Assert.Equal(sessions, _pc.Controller.State.Sessions);
        await _pc.State(oldest);
    }

    [Fact]
    public async Task APinChangeDuringASignInLeavesNoSessionForTheOldPin()
    {
        // A wrong try, so that the right one changes the state and Changed is raised during the sign-in.
        await _pc.Login(TestApp.WrongPin);
        var changed = false;
        _pc.Controller.Changed += () =>
        {
            if (!changed)
            {
                changed = true;
                Assert.True(_pc.Controller.ChangePin(TestApp.Pin, "222222", "pc"));
            }
        };

        var cookie = TestApp.CookieOf(await _pc.Login());

        Assert.True(changed);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await _pc.Send(HttpMethod.Get, "/api/state", cookie: cookie)).StatusCode);
    }

    [Fact]
    public async Task SignInsAlongsideAPinChangeLeaveNoSessionForTheOldPin()
    {
        var cookie = await _pc.SignIn();
        var logins = Enumerable.Range(0, 2).Select(_ => Task.Run(() => _pc.Login())).ToList();
        var change = Task.Run(() => _pc.Send(HttpMethod.Put, "/api/pin",
            new { current = TestApp.Pin, next = "222222" }, cookie));
        logins.AddRange(Enumerable.Range(0, 2).Select(_ => Task.Run(() => _pc.Login())));

        var response = await change;
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        foreach (var login in await Task.WhenAll(logins))
            if (login.StatusCode == HttpStatusCode.NoContent)
                Assert.Equal(HttpStatusCode.Unauthorized,
                    (await _pc.Send(HttpMethod.Get, "/api/state", cookie: TestApp.CookieOf(login))).StatusCode);
        await _pc.State(TestApp.CookieOf(response));
        Assert.Single(_pc.Controller.State.Sessions);
    }

    [Fact]
    public async Task ANewPinThatCannotBeSavedStillLeavesTheCallerSignedIn()
    {
        var cookie = await _pc.SignIn();
        _pc.BreakSaving();

        var response = await _pc.Send(HttpMethod.Put, "/api/pin",
            new { current = TestApp.Pin, next = "222222" }, cookie);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Contains("restart", (await TestApp.Json(response)).GetProperty("error").GetString());
        await _pc.State(TestApp.CookieOf(response));
    }

    [Theory]
    [InlineData("GET", "/", 200)]
    [InlineData("GET", "/index.html", 200)]
    [InlineData("GET", "/nothing", 404)]
    [InlineData("GET", "/api/state", 401)]
    [InlineData("GET", "/api/nothing", 401)]
    [InlineData("POST", "/api/login", 400)]
    public async Task ResponsesCarryTheSecurityHeaders(string method, string path, int status)
    {
        var response = await _pc.Send(new(method), path);

        Assert.Equal(status, (int)response.StatusCode);
        AssertSecurityHeaders(response, api: path.StartsWith("/api"));
    }

    [Theory]
    [InlineData(413)]
    [InlineData(415)]
    [InlineData(500)]
    [InlineData(503)]
    public async Task ErrorResponsesCarryTheSecurityHeaders(int status)
    {
        var cookie = await _pc.SignIn();
        _pc.RunningApps = () => throw new InvalidOperationException();
        if (status == 503)
            _pc.BreakSaving();

        var response = await (status switch
        {
            413 => _pc.Send(HttpMethod.Put, "/api/breaks", new string(' ', 70_000), cookie),
            415 => _pc.Send(HttpMethod.Post, "/api/lock", new ByteArrayContent([1]), cookie),
            500 => _pc.Send(HttpMethod.Get, "/api/running-apps", cookie: cookie),
            _ => _pc.Send(HttpMethod.Post, "/api/lock", cookie: cookie),
        });

        Assert.Equal(status, (int)response.StatusCode);
        AssertSecurityHeaders(response, api: true);
    }

    private static void AssertSecurityHeaders(HttpResponseMessage response, bool api)
    {
        string Header(string name) => Assert.Single(response.Headers.GetValues(name));
        Assert.Equal("nosniff", Header("X-Content-Type-Options"));
        Assert.Equal("no-referrer", Header("Referrer-Policy"));
        Assert.Equal("DENY", Header("X-Frame-Options"));
        Assert.Equal("default-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'",
            Header("Content-Security-Policy"));
        Assert.Equal(api, response.Headers.CacheControl?.NoStore ?? false);
    }

    [Theory]
    [InlineData("/", "text/html", "<!doctype html>")]
    [InlineData("/index.html", "text/html", "<!doctype html>")]
    [InlineData("/app.css", "text/css", ":root")]
    [InlineData("/app.js", "text/javascript", "/api/state")]
    [InlineData("/icon.svg", "image/svg+xml", "<svg")]
    [InlineData("/apple-touch-icon.png", "image/png", "PNG")]
    public async Task ThePageAndItsFilesAreServedFromTheAssembly(string path, string type, string contains)
    {
        var response = await _pc.Send(HttpMethod.Get, path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(type, response.Content.Headers.ContentType?.MediaType);
        Assert.Contains(contains, await response.Content.ReadAsStringAsync());
        Assert.True(response.Headers.CacheControl?.NoCache);
        AssertSecurityHeaders(response, api: false);
    }

    [Fact]
    public async Task ThePageFitsTheContentSecurityPolicyAndItsFilesExist()
    {
        var page = await (await _pc.Send(HttpMethod.Get, "/")).Content.ReadAsStringAsync();

        Assert.DoesNotMatch(@"\sstyle=|\son\w+=|<style|<script(?![^>]*\ssrc=)|https?://", page);
        foreach (Match file in Regex.Matches(page, "(?:src|href)=\"([^\"]+)\""))
            Assert.Equal(HttpStatusCode.OK,
                (await _pc.Send(HttpMethod.Get, "/" + file.Groups[1].Value)).StatusCode);
    }
}
