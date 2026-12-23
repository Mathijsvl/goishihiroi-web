using System.Text.Json;
using GoishiHiroi.Web.Progress;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;

namespace GoishiHiroi.Tests;

public class ProgressTests
{
    private static readonly IDataProtectionProvider Keys = new EphemeralDataProtectionProvider();

    private static CookieProgressStore Store() => new(Keys, new FakeEnv());

    private static HttpContext RequestWithCookie(string? value)
    {
        var http = new DefaultHttpContext();
        if (value is not null) http.Request.Headers.Cookie = $"gh_progress={value}";
        return http;
    }

    private static string Protect(object payload) =>
        Keys.CreateProtector("GoishiHiroi.Progress.v1").Protect(JsonSerializer.Serialize(payload));

    [Fact]
    public void New_player_starts_at_level_1_of_every_pack()
    {
        var p = Store().Load(RequestWithCookie(null));
        Assert.Equal(1, p.HighestUnlocked("main"));
        Assert.Equal(1, p.HighestUnlocked("daily"));
    }

    [Fact]
    public void Old_cookie_from_before_the_campaign_starts_fresh()
    {
        var p = Store().Load(RequestWithCookie(Protect(new { C = new[] { 1, 2, 3 } })));
        Assert.True(p.IsEmpty);
    }

    [Fact]
    public void Progress_is_kept_per_pack()
    {
        var p = Store().Load(RequestWithCookie(Protect(new { P = new Dictionary<string, int[]> { ["main"] = [1, 2], ["daily"] = [1] } })));
        Assert.Equal(3, p.HighestUnlocked("main"));
        Assert.Equal(2, p.HighestUnlocked("daily"));
        Assert.False(p.CanPlay("main", 4));
    }

    [Fact]
    public void Tampered_cookie_is_ignored()
    {
        var p = Store().Load(RequestWithCookie("not-a-real-cookie"));
        Assert.True(p.IsEmpty);
    }

    private sealed class FakeEnv : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Production";
        public string ApplicationName { get; set; } = "Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }
}
