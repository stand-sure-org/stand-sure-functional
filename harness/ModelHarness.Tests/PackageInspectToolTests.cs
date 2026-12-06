namespace ModelHarness.Tests;

using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using AwesomeAssertions;

using ModelHarness.Models;
using ModelHarness.Run;

/// <summary>The with-skill tool: <c>dotnet-inspect package</c> on the packed library, behind a fake inspector.</summary>
public sealed class PackageInspectToolTests
{
    private const string Nupkg = "/repo/artifacts/packages/StandSure.Functional.1.0.0.nupkg";

    private const string SkillBody = "---\nname: stand-sure-functional\ndescription: d\n---\n\n# StandSure.Functional: API summary\n";

    private static (PackageInspectTool Tool, FakeInspector Inspector) Create(string output = "Package Info ...", bool succeeded = true)
    {
        var inspector = new FakeInspector(new InspectorOutput(output, succeeded));
        return (new PackageInspectTool("StandSure.Functional", Nupkg, inspector), inspector);
    }

    private static Task<ToolResult> Run(PackageInspectTool tool, string arguments) =>
        tool.ExecuteAsync(PackageInspectTool.ToolName, arguments, TestContext.Current.CancellationToken);

    [Fact]
    public void OffersOneTool_WithAnObjectSchema()
    {
        var (tool, _) = Create();

        tool.Tools.Should().ContainSingle();
        tool.Tools[0].Name.Should().Be("inspect_package");
        tool.Tools[0].Description.Should().Contain("dotnet-inspect package");
        using var schema = JsonDocument.Parse(tool.Tools[0].ParametersJson);
        schema.RootElement.GetProperty("type").GetString().Should().Be("object");
        schema.RootElement.GetProperty("required")[0].GetString().Should().Be("package");
    }

    [Fact]
    public async Task PackageOnly_RunsInspectOnTheLocalNupkg()
    {
        var (tool, inspector) = Create("Package Info\nId: StandSure.Functional");

        var result = await Run(tool, """{"package":"StandSure.Functional"}""");

        inspector.Calls.Should().BeEquivalentTo(new[] { new[] { Nupkg } }, o => o.WithStrictOrdering());
        result.Content.Should().Be("Package Info\nId: StandSure.Functional");
        result.DeliveredSkill.Should().BeFalse();
    }

    [Fact]
    public async Task SectionAndPrint_AreForwardedAsSeparateArguments()
    {
        var (tool, inspector) = Create(SkillBody);

        var result = await Run(tool, """{"package":"standsure.functional","section":"Skills","print":true}""");

        inspector.Calls.Should().BeEquivalentTo(new[] { new[] { Nupkg, "-S", "Skills", "--print" } }, o => o.WithStrictOrdering());
        result.DeliveredSkill.Should().BeTrue("the output is the packaged SKILL.md");
    }

    [Fact]
    public async Task AnotherPackage_IsNotFound_AndRunsNothing()
    {
        var (tool, inspector) = Create();

        var result = await Run(tool, """{"package":"Newtonsoft.Json"}""");

        inspector.Calls.Should().BeEmpty();
        result.Content.Should().Contain("not found").And.Contain("StandSure.Functional");
        result.DeliveredSkill.Should().BeFalse();
    }

    [Theory]
    [InlineData("""{"package":"StandSure.Functional","section":"--source"}""")]
    [InlineData("""{"package":"StandSure.Functional","section":"Skills;rm"}""")]
    public async Task SectionsThatLookLikeOptionsOrOddText_AreRejected(string arguments)
    {
        var (tool, inspector) = Create();

        var result = await Run(tool, arguments);

        inspector.Calls.Should().BeEmpty();
        result.Content.Should().StartWith("error:");
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"section":"Skills"}""")]
    [InlineData("[]")]
    public async Task BadArguments_AreAnErrorResult_NotAThrow(string arguments)
    {
        var (tool, inspector) = Create();

        var result = await Run(tool, arguments);

        inspector.Calls.Should().BeEmpty();
        result.Content.Should().StartWith("error:");
    }

    [Fact]
    public async Task UnknownTool_IsAnErrorResult()
    {
        var (tool, _) = Create();

        var result = await tool.ExecuteAsync("delete_everything", "{}", TestContext.Current.CancellationToken);

        result.Content.Should().StartWith("error:").And.Contain("delete_everything");
    }

    [Fact]
    public async Task InspectorFailure_IsPassedBackAsText_AndDeliversNoSkill()
    {
        var (tool, _) = Create("Error: Section 'Skillz' not found.", succeeded: false);

        var result = await Run(tool, """{"package":"StandSure.Functional","section":"Skillz","print":true}""");

        result.Content.Should().Contain("Section 'Skillz' not found");
        result.DeliveredSkill.Should().BeFalse();
    }

    [Fact]
    public async Task LongOutput_IsCapped()
    {
        var (tool, _) = Create(new string('x', PackageInspectTool.MaxOutputChars + 500));

        var result = await Run(tool, """{"package":"StandSure.Functional","section":"Files"}""");

        result.Content.Length.Should().BeLessThan(PackageInspectTool.MaxOutputChars + 100);
        result.Content.Should().EndWith("[output truncated]");
    }

    private sealed class FakeInspector(InspectorOutput output) : IPackageInspector
    {
        public List<IReadOnlyList<string>> Calls { get; } = [];

        public Task<InspectorOutput> InspectAsync(IReadOnlyList<string> arguments, CancellationToken ct)
        {
            this.Calls.Add(arguments);
            return Task.FromResult(output);
        }
    }
}
