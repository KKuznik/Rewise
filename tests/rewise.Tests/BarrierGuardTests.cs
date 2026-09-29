using System.Text.RegularExpressions;
using Xunit;

namespace rewise.Tests;

// The FR-003 write barrier lives in SaveChanges and the read barrier in the global query filter.
// These calls go around one or both, so app code may use them only with a written justification:
// a `// barrier-exception: <why>` comment on the same line or the line above.
public sealed class BarrierGuardTests
{
    private static readonly (string Name, Regex Pattern)[] Bypasses =
    [
        ("IgnoreQueryFilters", new Regex(@"\bIgnoreQueryFilters\s*\(")),
        ("raw SQL", new Regex(@"\b(ExecuteSql\w*|FromSql\w*|SqlQuery\w*)\s*[<(]")),
        // ExecuteUpdate skips SaveChanges, so nothing stops it from moving rows to another account.
        ("ExecuteUpdate of AccountId", new Regex(@"\bSetProperty\s*\([^;]*\bAccountId\b")),
    ];

    private const string ExceptionMarker = "barrier-exception:";

    [Fact]
    public void App_code_does_not_bypass_the_account_barrier_without_a_justification()
    {
        var root = FindRepositoryRoot();
        var violations = new List<string>();

        foreach (var file in AppSourceFiles(root))
        {
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                foreach (var (name, pattern) in Bypasses)
                {
                    if (!pattern.IsMatch(lines[i]) || IsJustified(lines, i))
                    {
                        continue;
                    }
                    violations.Add($"{Path.GetRelativePath(root, file)}:{i + 1}: {name}");
                }
            }
        }

        Assert.True(violations.Count == 0,
            $"Account-barrier bypass without `// {ExceptionMarker} <why>`:\n" + string.Join("\n", violations));
    }

    private static bool IsJustified(string[] lines, int index) =>
        lines[index].Contains(ExceptionMarker, StringComparison.Ordinal) ||
        (index > 0 && lines[index - 1].Contains(ExceptionMarker, StringComparison.Ordinal));

    // Migrations may run raw SQL by design; tests, the frontend and build output are not app code.
    private static IEnumerable<string> AppSourceFiles(string root)
    {
        string[] excluded = ["bin", "obj", "tests", "web", "Migrations", ".git", "context", ".claude"];
        return Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(file => !Path.GetRelativePath(root, file)
                .Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                .Any(segment => excluded.Contains(segment, StringComparer.OrdinalIgnoreCase)));
    }

    private static string FindRepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "rewise.sln")))
            {
                return dir.FullName;
            }
        }
        throw new InvalidOperationException("rewise.sln not found above the test output directory.");
    }
}
