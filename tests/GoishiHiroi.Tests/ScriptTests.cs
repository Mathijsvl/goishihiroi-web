using System.Text.RegularExpressions;

namespace GoishiHiroi.Tests;

/// <summary>Checks on the site's own scripts that only show in production, where they're minified.</summary>
public class ScriptTests
{
    private static string ScriptsFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var scripts = Path.Combine(dir.FullName, "src", "GoishiHiroi.Web", "wwwroot", "js");
            if (Directory.Exists(scripts)) return scripts;
        }
        throw new DirectoryNotFoundException("wwwroot/js not found above the test folder.");
    }

    /// <summary>
    /// The production minifier turns <c>({ run } = await call())</c> into <c>({run:i})=await a()</c>:
    /// it drops the outer brackets, and the script no longer runs at all. Write <c>run = (await call()).run</c>.
    /// </summary>
    [Fact]
    public void Scripts_avoid_destructuring_assignments_the_minifier_breaks()
    {
        var pattern = new Regex(@"\(\{[^(){}]*\}\s*=(?![=>])");
        var found = Directory.GetFiles(ScriptsFolder(), "*.js")
            .SelectMany(file => File.ReadAllLines(file).Select((line, i) => (file, line, number: i + 1)))
            .Where(x => pattern.IsMatch(x.line))
            .Select(x => $"{Path.GetFileName(x.file)}:{x.number}: {x.line.Trim()}")
            .ToList();

        Assert.True(found.Count == 0, "Destructuring assignments in brackets break when minified:\n" + string.Join("\n", found));
    }
}
