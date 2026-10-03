namespace rewise.Tests;

// Tests that read or write repository files (the barrier guard, the contract fixtures) find the repository from the
// test output directory, wherever the solution is checked out.
public static class RepositoryPaths
{
    public static string Root { get; } = FindRoot();

    // Written by ContractFixtureTests, read by the frontend specs: the API's responses as the frontend sees them.
    public static string ContractFixtures { get; } = Path.Combine(Root, "web", "src", "testing", "contract");

    private static string FindRoot()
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
