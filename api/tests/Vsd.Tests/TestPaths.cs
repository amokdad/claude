namespace Vsd.Tests;

internal static class TestPaths
{
    /// <summary>Walks up from the test output folder to the repo root (the folder containing /samples and /schema).</summary>
    public static string RepoRoot
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !(Directory.Exists(Path.Combine(dir.FullName, "samples")) && Directory.Exists(Path.Combine(dir.FullName, "schema"))))
                dir = dir.Parent;
            return dir?.FullName ?? throw new DirectoryNotFoundException("Repo root not found.");
        }
    }

    public static string Sample(string name) => File.ReadAllText(Path.Combine(RepoRoot, "samples", name));

    public static string TradeLicenseRenewal => Sample("trade-license-renewal.json");
}
