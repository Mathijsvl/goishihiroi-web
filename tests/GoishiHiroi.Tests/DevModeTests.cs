using GoishiHiroi.Web.Data;
using GoishiHiroi.Web.Dev;
using GoishiHiroi.Web.Stats;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;

namespace GoishiHiroi.Tests;

public class DevModeTests
{
    private static readonly IDataProtectionProvider Keys = new EphemeralDataProtectionProvider();
    private static readonly DevMode Dev = new(Keys, new FakeEnv());

    /// <summary>A request carrying the cookie a previous response set.</summary>
    private static HttpContext NextRequest(HttpContext previous)
    {
        var setCookie = previous.Response.Headers.SetCookie.ToString();
        var value = setCookie.Split(';')[0]; // "gh_dev=…"
        var http = new DefaultHttpContext();
        http.Request.Headers.Cookie = value;
        return http;
    }

    [Fact]
    public void Off_without_the_cookie() => Assert.False(Dev.IsOn(new DefaultHttpContext()));

    [Fact]
    public void Turned_on_stays_on_in_that_browser()
    {
        var first = new DefaultHttpContext();
        Dev.TurnOn(first);
        Assert.True(Dev.IsOn(NextRequest(first)));
    }

    [Fact]
    public void A_made_up_cookie_does_nothing()
    {
        var http = new DefaultHttpContext();
        http.Request.Headers.Cookie = "gh_dev=dev-mode-v1";
        Assert.False(Dev.IsOn(http));
    }

    [Fact]
    public void A_cookie_from_other_keys_does_nothing()
    {
        var other = new DevMode(new EphemeralDataProtectionProvider(), new FakeEnv());
        var first = new DefaultHttpContext();
        other.TurnOn(first);
        Assert.False(Dev.IsOn(NextRequest(first)));
    }

    [Fact]
    public void Turning_off_removes_the_cookie()
    {
        var http = new DefaultHttpContext();
        Dev.TurnOff(http);
        Assert.Contains("gh_dev=;", http.Response.Headers.SetCookie.ToString());
        Assert.False(Dev.IsOn(http));
    }

    [Fact]
    public void Plays_in_dev_mode_are_not_counted()
    {
        var counted = new CountingEvents();
        var http = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        var events = new SkipDevPlayEvents(counted, http, Dev);

        events.Record(Guid.NewGuid(), PlayEventKind.Visit);
        Dev.TurnOn(http.HttpContext);
        events.Record(Guid.NewGuid(), PlayEventKind.Visit);

        Assert.Equal(1, counted.Count);
    }

    [Fact]
    public void Forgotten_players_waiting_events_are_dropped()
    {
        var queue = new QueuedPlayEvents();
        var me = Guid.NewGuid();
        var someone = Guid.NewGuid();
        queue.Record(me, PlayEventKind.Visit, null, null, null, null);
        queue.Record(someone, PlayEventKind.Visit, null, null, null, null);
        queue.Forget(me);

        var saved = new List<Guid>();
        while (queue.TryTake(out var e)) saved.Add(e.PlayerId);
        Assert.Equal([someone], saved);
    }

    private sealed class FakeEnv : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Production";
        public string ApplicationName { get; set; } = "Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }

    private sealed class CountingEvents : IPlayEvents
    {
        public int Count { get; private set; }
        public void Record(Guid playerId, PlayEventKind kind, string? pack = null, int? level = null, int? moves = null, int? elapsedMs = null) => Count++;
    }
}
