namespace StandSure.Functional.Analyzers.Tests;

using System.Linq;
using System.Threading.Tasks;

using AwesomeAssertions;

using Xunit;

/// <summary>
/// SSF1001: an <c>Error</c> matched against an exception type. The most common with-library compile failure
/// (CS8121, 87 diagnostics across five harness runs). Each firing case also asserts the compiler's own diagnostic at the
/// same site: the rule only explains failures, it never adds one.
/// </summary>
public sealed class ErrorMatchedAgainstExceptionTests
{
    private const string Header = """
                                  using System;
                                  using System.IO;
                                  using StandSure.Functional;
                                  public sealed class DuplicateContactException : Exception { }
                                  public static class Probe
                                  {
                                  """;

    [Theory]
    [InlineData("public static string F(Error error) => error is DuplicateContactException d ? d.Message : \"\";", "error", "DuplicateContactException d", "CS8121")]
    [InlineData("public static bool F(Error error) => error is DuplicateContactException;", "error", "DuplicateContactException", "CS0184")]
    [InlineData("public static string F(Error e) => e switch { IOException x => x.Message, _ => e.Message };", "e", "IOException x", "CS8121")]
    [InlineData("public static string F(Error e) { switch (e) { case IOException x: return x.Message; default: return \"\"; } }", "e", "IOException x", "CS8121")]
    [InlineData("public static bool F(Result<int> r) => r.TryGetValue(out Error? e) && e is IOException { Message: \"x\" };", "e", "IOException { Message: \"x\" }", "CS8121")]
    [InlineData("public static string F(Error e) { switch (e) { case IOException: return \"io\"; default: return \"\"; } }", "e", "IOException", "CS8121")]
    public async Task MatchingAnErrorAgainstAnExceptionType_Fires_NextToTheCompilersDiagnostic(string member, string input, string pattern, string compilerId)
    {
        var run = await AnalyzerRun.RunAsync(new ErrorMatchedAgainstExceptionAnalyzer(), $"{Header}\n{member}\n}}", TestContext.Current.CancellationToken);

        var diagnostic = run.AnalyzerDiagnostics.Should().ContainSingle().Subject;
        diagnostic.Id.Should().Be("SSF1001");
        diagnostic.Severity.Should().Be(Microsoft.CodeAnalysis.DiagnosticSeverity.Warning);
        diagnostic.GetMessage().Should().Be(
            $"'{input}' is an Error, not an exception; the caught exception is '{input}.Exception': use '{input}.Exception is {pattern}'");
        run.CompilerIdsAt(diagnostic).Should().Contain(compilerId, "SSF1001 only explains a diagnostic the compiler already reports");
    }

    [Fact]
    public async Task EachExceptionTypeInAnOrPattern_GetsItsOwnDiagnostic()
    {
        var run = await AnalyzerRun.RunAsync(
            new ErrorMatchedAgainstExceptionAnalyzer(),
            $"{Header}\npublic static bool F(Error e) => e is IOException or TimeoutException;\n}}",
            TestContext.Current.CancellationToken);

        run.AnalyzerDiagnostics.Select(d => d.GetMessage()).Should().Equal(
            "'e' is an Error, not an exception; the caught exception is 'e.Exception': use 'e.Exception is IOException'",
            "'e' is an Error, not an exception; the caught exception is 'e.Exception': use 'e.Exception is TimeoutException'");
        run.AnalyzerDiagnostics.Should().AllSatisfy(d => run.CompilerIdsAt(d).Should().Contain("CS8121"));
    }

    [Theory]
    [InlineData("public static bool F(Error error) => error.Exception is DuplicateContactException;")]
    [InlineData("public static bool F(Error error) => error is { Exception: DuplicateContactException };")]
    [InlineData("public static bool F(Error error) => error is { Code: \"x\" };")]
    [InlineData("public static bool F(object o) => o is DuplicateContactException;")]
    [InlineData("public static bool F(Exception ex) => ex is IOException;")]
    public async Task CorrectOrUnrelatedMatches_DoNotFire(string member)
    {
        var run = await AnalyzerRun.RunAsync(new ErrorMatchedAgainstExceptionAnalyzer(), $"{Header}\n{member}\n}}", TestContext.Current.CancellationToken);

        run.AnalyzerDiagnostics.Should().BeEmpty();
    }

    [Fact]
    public async Task ConsumersOwnErrorType_DoesNotFire()
    {
        const string source = """
                              using System.IO;
                              namespace App { public class Error { } public static class P { public static bool F(Error e) => e is IOException; } }
                              """;

        var run = await AnalyzerRun.RunAsync(new ErrorMatchedAgainstExceptionAnalyzer(), source, TestContext.Current.CancellationToken);

        run.AnalyzerDiagnostics.Should().BeEmpty();
    }

    [Theory]
    [InlineData("public static string F(Error error) => error is DuplicateContactException d ? d.")]
    [InlineData("public static string F(Error error) => error switch { IOException => , }")]
    [InlineData("public static bool F(Error error) => error is ;")]
    [InlineData("public static bool F(Error error) => error is UnknownException x;")]
    public async Task BrokenCode_NeverThrows(string member)
    {
        var run = await AnalyzerRun.RunAsync(new ErrorMatchedAgainstExceptionAnalyzer(), $"{Header}\n{member}\n}}", TestContext.Current.CancellationToken);

        run.AnalyzerDiagnostics.Select(d => d.Id).Should().NotContain("AD0001");
    }
}
