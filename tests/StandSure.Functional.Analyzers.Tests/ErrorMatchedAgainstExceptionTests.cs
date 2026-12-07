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

    // The fix fits where the pattern stands: `x.Exception is ...` after `is`, `{ Exception: ... }` in an arm or label,
    // and it keeps the whole pattern (not, or, designations), so pasting it in compiles and keeps the logic.
    [Theory]
    [InlineData("public static string F(Error error) => error is DuplicateContactException d ? d.Message : \"\";", "error", "error.Exception is DuplicateContactException d", "CS8121")]
    [InlineData("public static bool F(Error error) => error is DuplicateContactException;", "error", "error.Exception is DuplicateContactException", "CS0184")]
    [InlineData("public static bool F(Error e) => e is not IOException;", "e", "e.Exception is not IOException", "CS8121")]
    [InlineData("public static bool F(Error e) => e is IOException or TimeoutException;", "e", "e.Exception is IOException or TimeoutException", "CS8121")]
    [InlineData("public static bool F(Error e) => e is not (IOException or TimeoutException);", "e", "e.Exception is not (IOException or TimeoutException)", "CS8121")]
    [InlineData("public static bool F(Result<int> r) => r.TryGetValue(out Error? e) && e is IOException { Message: \"x\" };", "e", "e.Exception is IOException { Message: \"x\" }", "CS8121")]
    [InlineData("public static string F(Error e) => e switch { IOException x => x.Message, _ => e.Message };", "e", "{ Exception: IOException x }", "CS8121")]
    [InlineData("public static string F(Error e) { switch (e) { case IOException x: return x.Message; default: return \"\"; } }", "e", "{ Exception: IOException x }", "CS8121")]
    [InlineData("public static string F(Error e) { switch (e) { case IOException: return \"io\"; default: return \"\"; } }", "e", "{ Exception: IOException }", "CS8121")]
    public async Task MatchingAnErrorAgainstAnExceptionType_Fires_NextToTheCompilersDiagnostic(string member, string input, string fix, string compilerId)
    {
        var run = await AnalyzerRun.RunAsync(new ErrorMatchedAgainstExceptionAnalyzer(), $"{Header}\n{member}\n}}", TestContext.Current.CancellationToken);

        var diagnostic = run.AnalyzerDiagnostics.Should().ContainSingle().Subject;
        diagnostic.Id.Should().Be("SSF1001");
        diagnostic.Severity.Should().Be(Microsoft.CodeAnalysis.DiagnosticSeverity.Warning);
        diagnostic.GetMessage().Should().Be($"'{input}' is an Error, not an exception; the caught exception is '{input}.Exception': use '{fix}'");
        run.CompilerIdsAt(diagnostic).Should().Contain(compilerId, "SSF1001 only explains a diagnostic the compiler already reports");
    }

    // The suggested fix must compile in place of the original.
    [Theory]
    [InlineData("public static bool F(Error e) => e.Exception is not (IOException or TimeoutException);")]
    [InlineData("public static string F(Error e) => e switch { { Exception: IOException x } => x.Message, _ => e.Message };")]
    [InlineData("public static string F(Error e) { switch (e) { case { Exception: IOException }: return \"io\"; default: return \"\"; } }")]
    public async Task SuggestedFixes_Compile(string member)
    {
        var run = await AnalyzerRun.RunAsync(new ErrorMatchedAgainstExceptionAnalyzer(), $"{Header}\n{member}\n}}", TestContext.Current.CancellationToken);

        run.CompilerDiagnostics.Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error).Should().BeEmpty();
        run.AnalyzerDiagnostics.Should().BeEmpty();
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
