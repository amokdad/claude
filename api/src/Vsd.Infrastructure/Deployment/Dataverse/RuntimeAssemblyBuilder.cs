using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;

namespace Vsd.Infrastructure.Deployment.Dataverse;

/// <summary>
/// Makes the signed workflow engine assembly a deploy installs, so nobody has to run <c>sn -k</c> and a Release build by
/// hand. Dataverse only accepts strong-name signed plug-ins. On the first deploy from a machine this creates the signing
/// key (runtime/vsd.snk, git-ignored; strong naming identifies the assembly, it is not a secret, but keep the file: the
/// same key must sign every later version or Dataverse treats it as a different assembly). It then builds
/// runtime/Vsd.Runtime.Plugins in Release whenever the built assembly is missing, unsigned or older than its sources.
/// VSD_RUNTIME_ASSEMBLY still points at a prebuilt assembly (pipelines); VSD_RUNTIME_KEY at a key kept elsewhere.
/// </summary>
public sealed class RuntimeAssemblyBuilder(Func<string, Task> log)
{
    public const string ProjectRelative = "runtime/Vsd.Runtime.Plugins/Vsd.Runtime.Plugins.csproj";

    /// <summary>Root of the repository checkout (the folder holding runtime/ and api/), or null when the app runs elsewhere.</summary>
    public static string? FindRepositoryRoot(string? start = null)
    {
        for (var dir = new DirectoryInfo(start ?? AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, ProjectRelative))) return dir.FullName;
        return null;
    }

    /// <summary>A new 2048-bit strong-name key pair in .snk format (the CAPI private key blob <c>sn -k</c> writes).</summary>
    public static byte[] CreateKeyPair()
    {
        using var rsa = new RSACryptoServiceProvider(2048);
        return rsa.ExportCspBlob(includePrivateParameters: true);
    }

    public static bool IsSigned(string assemblyPath)
    {
        try
        {
            return AssemblyName.GetAssemblyName(assemblyPath).GetPublicKeyToken() is { Length: > 0 };
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>True when the assembly is at least as new as every source file compiled into it.</summary>
    public static bool IsUpToDate(string assemblyPath, string root)
    {
        if (!File.Exists(assemblyPath)) return false;
        var built = File.GetLastWriteTimeUtc(assemblyPath);
        var sources = new[] { "runtime/Vsd.Runtime.Plugins", "runtime/Vsd.Runtime.Engine", "api/src/Vsd.Rules" }
            .Select(d => Path.Combine(root, d))
            .Where(Directory.Exists)
            .SelectMany(d => Directory.EnumerateFiles(d, "*.*", SearchOption.AllDirectories))
            .Where(f => (f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                        && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));
        return sources.All(f => File.GetLastWriteTimeUtc(f) <= built);
    }

    /// <summary>The signed assembly to install, building it first when needed; null (with the reason logged) when it can't be made.</summary>
    public async Task<string?> EnsureAsync(CancellationToken ct, string? root = null)
    {
        if (Environment.GetEnvironmentVariable("VSD_RUNTIME_ASSEMBLY") is { Length: > 0 })
            return DataverseRuntimeInstaller.FindAssembly();

        root ??= FindRepositoryRoot();
        if (root is null)
        {
            var prebuilt = DataverseRuntimeInstaller.FindAssembly();
            if (prebuilt is null)
                await log("WARNING: the workflow engine was not installed: the runtime sources are not next to the API and VSD_RUNTIME_ASSEMBLY is not set. Cases will not start until it is installed.");
            return prebuilt;
        }

        var key = Environment.GetEnvironmentVariable("VSD_RUNTIME_KEY") is { Length: > 0 } k ? k : Path.Combine(root, "runtime", "vsd.snk");
        if (!File.Exists(key))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(key)!);
            await File.WriteAllBytesAsync(key, CreateKeyPair(), ct);
            await log($"Created the workflow engine signing key {Path.GetRelativePath(root, key)}. Keep this file: later versions must be signed with the same key.");
        }

        var output = Path.Combine(root, "runtime", "Vsd.Runtime.Plugins", "bin", "Release", "net462", DataverseRuntimeInstaller.PluginAssembly + ".dll");
        if (IsSigned(output) && IsUpToDate(output, root)) return output;

        await log("Building and signing the workflow engine (dotnet build -c Release)...");
        var psi = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var a in new[] { "build", ProjectRelative, "-c", "Release", "-nologo", "-v:q", $"-p:VsdKeyFile={key}" }) psi.ArgumentList.Add(a);
        try
        {
            using var process = Process.Start(psi) ?? throw new InvalidOperationException("dotnet did not start.");
            var stdout = process.StandardOutput.ReadToEndAsync(ct);
            var stderr = process.StandardError.ReadToEndAsync(ct);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(5));
            await process.WaitForExitAsync(timeout.Token);
            if (process.ExitCode != 0)
            {
                var errors = (await stdout + "\n" + await stderr).Split('\n').Where(l => l.Contains("error", StringComparison.OrdinalIgnoreCase)).Take(5);
                await log($"WARNING: the workflow engine build failed: {string.Join(" | ", errors).Trim()}");
                return null;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            await log($"WARNING: the workflow engine could not be built ({ex.Message}). Install the .NET SDK on the API machine, or set VSD_RUNTIME_ASSEMBLY to a signed build.");
            return null;
        }

        if (!IsSigned(output))
        {
            await log($"WARNING: the workflow engine built but is not signed ({output}).");
            return null;
        }
        await log("Workflow engine built and signed.");
        return output;
    }
}
