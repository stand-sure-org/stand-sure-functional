namespace StandSure.Functional.Analyzers.Tests;

using System.Linq;
using System.Threading.Tasks;

using AwesomeAssertions;

using Xunit;

/// <summary>
/// SSF1002: <c>result.Error</c> on a <c>Result&lt;T&gt;</c>, which has no such member by design (CS1061; 15 diagnostics in
/// the with-library harness runs, as <c>Error</c> and <c>Failure</c>). The hint lists the library's ways to read a failure.
/// </summary>
public sealed class ResultHasNoErrorMemberTests
{
    private const string Header = """
                                  using System.Collections.Generic;
                                  using StandSure.Functional;
                                  public sealed record Contact(string Name);
                                  public static class Probe
                                  {
                                      public static Result<Contact> Save() => new Contact("a");
                                  """;

    [Theory]
    [InlineData("public static Error? F(Result<Contact> result) => result.Error;", "result", "Error")]
    [InlineData("public static void F(Result<Contact> result, List<(int, Error)> failures) { failures.Add((1, result.Error)); }", "result", "Error")]
    [InlineData("public static object F(Result<Unit> validation) => validation.Failure;", "validation", "Failure")]
    [InlineData("public static Error F() => Save().Error.Wrap(\"a\", \"b\");", "Save()", "Error")]
    public async Task ErrorMemberOnAResult_Fires_NextToCS1061(string member, string receiver, string name)
    {
        var run = await AnalyzerRun.RunAsync(new ResultHasNoErrorMemberAnalyzer(), $"{Header}\n{member}\n}}", TestContext.Current.CancellationToken);

        var diagnostic = run.AnalyzerDiagnostics.Should().ContainSingle().Subject;
        diagnostic.Id.Should().Be("SSF1002");
        diagnostic.GetMessage().Should().Be(
            $"Result<T> has no '{name}' member; read the failure with '{receiver}.TryGetValue(out Error? error)' (true when it failed), "
            + $"'var (value, error) = {receiver}' or '{receiver}.Match(onFailure: error => ..., onSuccess: value => ...)'");
        run.CompilerIdsAt(diagnostic).Should().Contain("CS1061", "SSF1002 only explains a diagnostic the compiler already reports");
    }

    // Each form the message names must compile as written (the "..." filled in), with no nullable warning.
    [Theory]
    [InlineData("public static string F(Result<Contact> result) => result.TryGetValue(out Error? error) ? error.Message : \"\";")]
    [InlineData("public static string F(Result<Contact> result) { var (value, error) = result; return error?.Message ?? value!.Name; }")]
    [InlineData("public static string F(Result<Contact> result) => result.Match(onFailure: error => error.Message, onSuccess: value => value.Name);")]
    public async Task SuggestedForms_Compile(string member)
    {
        var run = await AnalyzerRun.RunAsync(new ResultHasNoErrorMemberAnalyzer(), $"{Header}\n{member}\n}}", TestContext.Current.CancellationToken);

        run.CompilerDiagnostics
            .Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error || d.Id.StartsWith("CS86", System.StringComparison.Ordinal))
            .Should().BeEmpty();
    }

    [Theory]
    [InlineData("public static bool F(Result<Contact> result) => result.IsFailure;")]
    [InlineData("public static bool F(Result<Contact> result) => result.TryGetValue(out Error? error) && error.Code == \"x\";")]
    [InlineData("public static Contact? F(Result<Contact> result) => result.Missing;")]
    [InlineData("public static Result<int> F(Error e) => Result<int>.Failure(e);")]
    [InlineData("public static object F() => Result<Contact>.Error;")]
    [InlineData("public sealed class Holder { public Error? Error { get; init; } } public static Error? F(Holder h) => h.Error;")]
    public async Task OtherMembers_DoNotFire(string member)
    {
        var run = await AnalyzerRun.RunAsync(new ResultHasNoErrorMemberAnalyzer(), $"{Header}\n{member}\n}}", TestContext.Current.CancellationToken);

        run.AnalyzerDiagnostics.Should().BeEmpty();
    }

    // A consumer extension (C# 14 extension member) named Error resolves, so there is no CS1061 and nothing to explain.
    [Fact]
    public async Task ConsumerExtensionNamedError_DoesNotFire()
    {
        const string source = """
                              using StandSure.Functional;
                              public static class ResultExtensions
                              {
                                  extension<T>(Result<T> result)
                                  {
                                      public Error? Error => result.TryGetValue(out Error? e) ? e : null;
                                  }
                              }
                              public static class Probe { public static Error? F(Result<int> r) => r.Error; }
                              """;

        var run = await AnalyzerRun.RunAsync(new ResultHasNoErrorMemberAnalyzer(), source, TestContext.Current.CancellationToken);

        run.CompilerDiagnostics.Where(d => d.Id == "CS1061").Should().BeEmpty("the extension member resolves");
        run.AnalyzerDiagnostics.Should().BeEmpty();
    }

    [Theory]
    [InlineData("public static object F(Result<Contact> result) => result.")]
    [InlineData("public static object F(Result<Contact> result) => result.Error(")]
    [InlineData("public static object F(Result<Missing> result) => result.Error;")]
    public async Task BrokenCode_NeverThrows(string member)
    {
        var run = await AnalyzerRun.RunAsync(new ResultHasNoErrorMemberAnalyzer(), $"{Header}\n{member}\n}}", TestContext.Current.CancellationToken);

        run.AnalyzerDiagnostics.Select(d => d.Id).Should().NotContain("AD0001");
    }
}
