using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection.Metadata;
using System.Xml.Linq;
using System.Reflection.PortableExecutable;

using AwesomeAssertions;

using Xunit;
using Xunit.OpenCategories.V3;

namespace StandSure.Functional.PackageTests;

/// <summary>
/// What consumers get inside the packed <c>.nupkg</c>: the DLL carries its portable PDB with every source file embedded,
/// so debuggers, IDEs and coding agents see the real code without a symbol server (the GitHub feed serves no .snupkg).
/// </summary>
[Category(nameof(PackageContentTests))]
public sealed class PackageContentTests
{
    // The library targets the LTS .NET 10 as well as .NET 11.
    private static readonly string[] LibraryEntries = [LibraryEntry("net10.0"), LibraryEntry("net11.0")];
    private const string SkillEntry = "skills/stand-sure-functional/SKILL.md";

    // Portable PDB custom debug information kind for an embedded source document.
    private static readonly Guid EmbeddedSourceKind = new("0E8A571B-6926-466E-B4AD-8AB04611F5FE");

    [Fact]
    public void Package_HasNoSeparatePdb()
    {
        using var package = ZipFile.OpenRead(ConsumerProject.LatestPackage().FullName);

        package.Entries.Select(e => e.FullName).Should().Contain(LibraryEntries)
            .And.NotContain(name => name.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("net10.0")]
    [InlineData("net11.0")]
    public void PackagedDll_EmbedsItsPortablePdb(string targetFramework)
    {
        using var pe = OpenPackagedLibrary(targetFramework);

        pe.ReadDebugDirectory().Should().Contain(e => e.Type == DebugDirectoryEntryType.EmbeddedPortablePdb);
    }

    [Theory]
    [InlineData("Unit.cs")]
    [InlineData("Result.T.Combinators.cs")]
    [InlineData("ResultUnitExtensions.cs")]
    public void PackagedPdb_EmbedsTheSourceOf(string fileName)
    {
        using var pe = OpenPackagedLibrary();
        using var provider = OpenEmbeddedPdb(pe);
        var pdb = provider.GetMetadataReader();
        var documents = Documents(pdb);

        var matches = documents.Where(d => Path.GetFileName(d.Name) == fileName).ToList();
        matches.Should().ContainSingle($"the PDB should list {fileName} once; documents: {string.Join(", ", documents.Select(d => d.Name))}");

        var hasEmbeddedSource = pdb.GetCustomDebugInformation(matches[0].Handle)
            .Select(pdb.GetCustomDebugInformation)
            .Any(info => pdb.GetGuid(info.Kind) == EmbeddedSourceKind);

        hasEmbeddedSource.Should().BeTrue($"{fileName} must be embedded so readers of the package see the real source");
    }

    // ContinuousIntegrationBuild maps source paths to /_/ so the package does not leak the runner's directory.
    // CI is read in the test process, but the mapping depends on CI in the build that packed the .nupkg: on GitHub Actions
    // both are the same job. Locally, CI=true only works if the package was also built with CI=true (not with --no-build).
    [Fact]
    public void PackagedPdb_OnCi_UsesNormalisedSourcePaths()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("CI") == "true", "Path normalisation applies to packages built with CI=true only.");

        using var pe = OpenPackagedLibrary();
        using var provider = OpenEmbeddedPdb(pe);
        var documents = Documents(provider.GetMetadataReader());

        documents.Should().NotBeEmpty()
            .And.OnlyContain(d => d.Name.StartsWith("/_/", StringComparison.Ordinal));
    }

    // The SSF1xxx analyzer ships inside the core package (owner, 2026-12-07), where the compiler loads it for every consumer.
    [Fact]
    public void Package_ShipsTheAnalyzerWhereTheCompilerLoadsIt()
    {
        using var package = ZipFile.OpenRead(ConsumerProject.LatestPackage().FullName);

        package.Entries.Select(e => e.FullName).Should().Contain("analyzers/dotnet/cs/StandSure.Functional.Analyzers.dll");
    }

    // The SSF2xxx code fixes ship beside the analyzer; Workspaces and Roslyn come from the IDE or dotnet format, never the
    // package.
    [Fact]
    public void Package_ShipsTheCodeFixesBesideTheAnalyzer_AndNoRoslyn()
    {
        using var package = ZipFile.OpenRead(ConsumerProject.LatestPackage().FullName);

        package.Entries.Where(e => e.FullName.StartsWith("analyzers/", StringComparison.Ordinal))
            .Select(e => e.FullName)
            .Should().BeEquivalentTo(
                "analyzers/dotnet/cs/StandSure.Functional.Analyzers.dll",
                "analyzers/dotnet/cs/StandSure.Functional.CodeFixes.dll");
    }

    // Bundling the analyzer must not turn it, or Roslyn, into a NuGet dependency of the core package.
    [Fact]
    public void Nuspec_ListsNoDependencies()
    {
        using var package = ZipFile.OpenRead(ConsumerProject.LatestPackage().FullName);
        var nuspec = package.Entries.Single(e => e.FullName.EndsWith(".nuspec", StringComparison.OrdinalIgnoreCase));
        using var stream = nuspec.Open();

        var document = XDocument.Load(stream);

        document.Descendants().Where(e => e.Name.LocalName == "dependency").Should().BeEmpty();
    }

    // Agent skill discovery (dotnet-inspect and others) looks for skills/**/SKILL.md inside a package.
    [Fact]
    public void Package_ShipsTheApiSummaryAsAnAgentSkill()
    {
        using var package = ZipFile.OpenRead(ConsumerProject.LatestPackage().FullName);
        var entry = package.GetEntry(SkillEntry);
        entry.Should().NotBeNull($"the package should contain {SkillEntry}");

        string skill;
        using (var reader = new StreamReader(entry!.Open()))
        {
            skill = reader.ReadToEnd().ReplaceLineEndings("\n");
        }

        var summary = File.ReadAllText(Path.Combine(ConsumerProject.RepoRoot(), "docs", "llm-api-summary.md")).ReplaceLineEndings("\n");

        skill.Should().StartWith("---\nname: stand-sure-functional\ndescription: ");
        var end = skill.IndexOf("\n---\n", 4, StringComparison.Ordinal);
        end.Should().BePositive("the YAML frontmatter must be closed by a --- line");
        skill[(end + "\n---\n".Length)..].Trim('\n').Should().Be(summary.Trim('\n'), "the skill body is the API summary, unchanged");
    }

    private static string LibraryEntry(string targetFramework) => $"lib/{targetFramework}/StandSure.Functional.dll";

    private static PEReader OpenPackagedLibrary(string targetFramework = "net11.0")
    {
        using var package = ZipFile.OpenRead(ConsumerProject.LatestPackage().FullName);
        var entry = package.GetEntry(LibraryEntry(targetFramework));
        entry.Should().NotBeNull($"the package should contain {LibraryEntry(targetFramework)}");

        // PEReader needs a seekable stream; zip entry streams are not.
        var bytes = new MemoryStream();
        using (var stream = entry!.Open())
        {
            stream.CopyTo(bytes);
        }

        bytes.Position = 0;
        return new PEReader(bytes);
    }

    private static MetadataReaderProvider OpenEmbeddedPdb(PEReader pe)
    {
        var entries = pe.ReadDebugDirectory().Where(e => e.Type == DebugDirectoryEntryType.EmbeddedPortablePdb).ToList();
        entries.Should().ContainSingle("the packaged DLL should embed exactly one portable PDB");

        return pe.ReadEmbeddedPortablePdbDebugDirectoryData(entries[0]);
    }

    private static List<(DocumentHandle Handle, string Name)> Documents(MetadataReader pdb) =>
        [.. pdb.Documents.Select(h => (h, pdb.GetString(pdb.GetDocument(h).Name)))];
}
