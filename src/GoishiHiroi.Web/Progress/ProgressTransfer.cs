using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace GoishiHiroi.Web.Progress;

/// <summary>
/// Moves progress to another device with a short code. The old device asks for a code; the
/// server keeps a copy of its progress under that code for 10 minutes; the new device enters
/// the code once and gets that progress merged into its own.
///
/// Kept in memory only: a restart (deploy) forgets open codes, which just means asking for a
/// new one. Fine for one server; with several servers this would need a shared store.
///
/// Codes are 6 characters from 28 that can't be mixed up (no 0 or O, 1, I or L, U or V, and no 8 next to B): about
/// 480 million possibilities. With 10 minutes of life, one use, and a rate limit on redeeming,
/// guessing one isn't practical.
/// </summary>
public sealed class ProgressTransfer(TimeProvider time)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);
    private static readonly char[] Chars = "ABCDEFGHJKMNPQRSTWXYZ2345679".ToCharArray();
    public const int Length = 6;

    private readonly ConcurrentDictionary<string, (PlayerProgress Progress, DateTimeOffset Expires)> _open = new();

    /// <summary>A new code for this progress; any earlier code for the same player stops working.</summary>
    public string Create(PlayerProgress progress)
    {
        var now = time.GetUtcNow();
        foreach (var (code, entry) in _open)
            if (entry.Expires <= now || entry.Progress.PlayerId == progress.PlayerId) _open.TryRemove(code, out _);

        while (true)
        {
            var code = NewCode();
            if (_open.TryAdd(code, (progress, now + Lifetime))) return code;
        }
    }

    /// <summary>A random code (also used for <see cref="RecoveryCodes"/>).</summary>
    public static string NewCode() => string.Create(Length, 0, (span, _) =>
    {
        for (var i = 0; i < span.Length; i++) span[i] = Chars[RandomNumberGenerator.GetInt32(Chars.Length)];
    });

    /// <summary>The progress for a code, once: null when it's unknown, used or expired.</summary>
    public PlayerProgress? Redeem(string? typed)
    {
        var code = Normalize(typed);
        if (code is null || !_open.TryRemove(code, out var entry)) return null;
        return entry.Expires > time.GetUtcNow() ? entry.Progress : null;
    }

    /// <summary>"k7m-4qx " → "K7M4QX"; null when it can't be a code.</summary>
    public static string? Normalize(string? typed)
    {
        if (typed is null) return null;
        var code = new string(typed.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());
        return code.Length == Length && code.All(c => Chars.Contains(c)) ? code : null;
    }
}
