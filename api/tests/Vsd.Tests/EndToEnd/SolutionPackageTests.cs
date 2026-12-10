using System.IO.Compression;
using System.Xml.Linq;
using Vsd.Compiler;
using Vsd.Compiler.Deployment;
using Vsd.Domain.Definition;

namespace Vsd.Tests.EndToEnd;

/// <summary>
/// The importable solution zip for the sample. Set VSD_SOLUTION_OUT to a folder to also write the zips there;
/// CI then runs <c>pac solution unpack</c> / <c>pack</c> on them (see .github/workflows/ci.yml).
/// </summary>
public class SolutionPackageTests
{
    private static (ServiceDefinition Def, CompilationResult Result) Compile()
    {
        var def = DefinitionJson.Parse(TestPaths.TradeLicenseRenewal);
        return (def, new ServiceCompiler(Vsd.Compiler.DependencyInjection.AllGenerators()).Compile(def));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Solution_zip_has_the_import_layout_and_only_root_components_it_carries(bool managed)
    {
        var (def, result) = Compile();
        var bytes = SolutionPackager.SolutionZip(def, result, managed);
        var name = SolutionPackager.SolutionZipName(def, result, managed);
        Assert.Equal(managed ? "TradeLicenseRenewal_1_2_0_0_managed.zip" : "TradeLicenseRenewal_1_2_0_0.zip", name);

        using var zip = new ZipArchive(new MemoryStream(bytes));
        var names = zip.Entries.Select(e => e.FullName).ToList();
        Assert.Equal(new[] { "[Content_Types].xml", "customizations.xml", "solution.xml" }, names.Where(n => !n.Contains('/')).Order().ToArray());
        XDocument Read(string entry) { using var s = zip.GetEntry(entry)!.Open(); return XDocument.Load(s); }

        var solution = Read("solution.xml");
        var customizations = Read("customizations.xml");
        Assert.Equal(managed ? "1" : "0", solution.Descendants("Managed").Single().Value);

        var entities = customizations.Descendants("Entity").Select(e => e.Element("Name")!.Value).ToHashSet();
        var optionSets = customizations.Descendants("optionset").Select(e => (string)e.Attribute("Name")!).ToHashSet();
        var roles = customizations.Descendants("Role").Select(e => (string)e.Attribute("id")!).ToHashSet();
        var envVars = names.Where(n => n.StartsWith("environmentvariabledefinitions/")).Select(n => n.Split('/')[1]).ToHashSet();
        Assert.Contains("vsd_tradelicenserenewal_activeversion", envVars);
        var connRefs = customizations.Descendants("connectionreference").Select(e => (string)e.Attribute("connectionreferencelogicalname")!).ToHashSet();

        var roots = solution.Descendants("RootComponent").ToList();
        Assert.NotEmpty(roots);
        foreach (var r in roots)
        {
            var type = (int)r.Attribute("type")!;
            var schema = (string?)r.Attribute("schemaName");
            var found = type switch
            {
                1 => entities.Contains(schema!),
                9 => optionSets.Contains(schema!),
                20 => roles.Contains((string)r.Attribute("id")!),
                380 => envVars.Contains(schema!),
                10132 => connRefs.Contains(schema!),
                _ => false,
            };
            Assert.True(found, $"Root component type {type} {schema ?? (string?)r.Attribute("id")} is not in customizations.xml");
        }
        Assert.Contains(roots, r => (string?)r.Attribute("schemaName") == "vsd_workflowinstance");

        if (Environment.GetEnvironmentVariable("VSD_SOLUTION_OUT") is { Length: > 0 } dir)
        {
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, name), bytes);
        }
    }

    [Fact]
    public void Bundle_carries_the_importable_zip_and_pac_commands_that_use_it()
    {
        var (def, result) = Compile();
        using var zip = new ZipArchive(new MemoryStream(SolutionPackager.Package(def, result, managed: false)));
        Assert.NotNull(zip.GetEntry("TradeLicenseRenewal_1_2_0_0.zip"));
        using var readme = new StreamReader(zip.GetEntry("README.md")!.Open());
        var text = readme.ReadToEnd();
        Assert.Contains("pac solution import --path TradeLicenseRenewal_1_2_0_0.zip", text);
        Assert.DoesNotContain("pac solution pack", text);
    }

    [Fact]
    public void Security_role_ids_are_stable_across_compiles()
    {
        Assert.Equal(SolutionPackager.StableId("securityRole", "VSD runtime"), SolutionPackager.StableId("securityRole", "VSD runtime"));
        Assert.NotEqual(SolutionPackager.StableId("securityRole", "VSD runtime"), SolutionPackager.StableId("securityRole", "Licensing reviewer"));
    }
}
