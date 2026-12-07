namespace StandSure.Functional.Analyzers.Tests;

using System.Linq;
using System.Threading.Tasks;

using AwesomeAssertions;

using Microsoft.CodeAnalysis;

using Xunit;

/// <summary>
/// SSF2002: a <c>throw</c> inside a member that returns <c>Result&lt;T&gt;</c>. An Info suggestion: return a failure instead.
/// Argument guards, cancellation and <c>UnreachableException</c> are left alone.
/// </summary>
public sealed class ThrowInResultMemberTests
{
    private const string Header = """
                                  using System;
                                  using System.Collections.Generic;
                                  using System.ComponentModel.DataAnnotations;
                                  using System.Diagnostics;
                                  using System.IO;
                                  using System.Threading;
                                  using System.Threading.Tasks;
                                  using StandSure.Functional;
                                  public sealed class OrderRejectedException(string m) : Exception(m);
                                  public static class Probe
                                  {
                                  """;

    [Theory]
    [InlineData("'Load'", "public static Result<int> Load(int id) { if (id == 0) { throw new KeyNotFoundException(\"x\"); } return id; }", "NotFound")]
    [InlineData("'Load'", "public static Result<int> Load(int id) { if (id == 0) { throw new FileNotFoundException(\"x\"); } return id; }", "NotFound")]
    [InlineData("'Load'", "public static Result<int> Load(int id) => id > 0 ? id : throw new UnauthorizedAccessException(\"x\");", "Forbidden")]
    [InlineData("'Load'", "public static Result<int> Load(int id) { throw new TimeoutException(); }", "Unavailable")]
    [InlineData("'Load'", "public static Result<int> Load(int id) { throw new FormatException(); }", "Validation")]
    [InlineData("'Load'", "public static Result<int> Load(int id) { throw new ValidationException(); }", "Validation")]
    [InlineData("'Load'", "public static Result<int> Load(int id) { throw new OrderRejectedException(\"x\"); }", "Unexpected")]
    [InlineData("'Load'", "public static Result<int> Load(int id) { throw new InvalidOperationException(); }", "Unexpected")]
    [InlineData("'LoadAsync'", "public static async Task<Result<int>> LoadAsync(int id) { await Task.Yield(); throw new OrderRejectedException(\"x\"); }", "Unexpected")]
    [InlineData("'Load'", "public static Result<int> Load(int id) { var e = new OrderRejectedException(\"x\"); throw e; }", "Unexpected")]
    [InlineData("'Load'", "public static Result<int> Load(int id) { throw new DirectoryNotFoundException(); }", "NotFound")]
    [InlineData("'Load'", "public static Result<int> Load(int id) { try { return id; } catch (OperationCanceledException) { throw new TimeoutException(); } }", "Unavailable")]
    [InlineData("The lambda", "public static int Load() { Func<Result<int>> f = () => throw new OrderRejectedException(\"x\"); return 1; }", "Unexpected")]
    public async Task Throw_InResultMember_Suggests(string member, string code, string kind)
    {
        var run = await AnalyzerRun.RunAsync(new ThrowInResultMemberAnalyzer(), $"{Header}\n{code}\n}}", TestContext.Current.CancellationToken);

        run.CompilerDiagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Should().BeEmpty("the rule is about code that builds");
        var diagnostic = run.AnalyzerDiagnostics.Should().ContainSingle().Subject;
        diagnostic.Id.Should().Be("SSF2002");
        diagnostic.Severity.Should().Be(DiagnosticSeverity.Info);
        diagnostic.GetMessage().Should().Be(
            $"{member} returns a Result; return a failure instead of throwing: return Error.{kind}(\"code\", message)");
    }

    [Theory]
    [InlineData("public static Result<int> Load(string s) { ArgumentNullException.ThrowIfNull(s); return s.Length; }")]
    [InlineData("public static Result<int> Load(string s) { if (s.Length == 0) { throw new ArgumentException(\"x\", nameof(s)); } return s.Length; }")]
    [InlineData("public static Result<int> Load(string? s) => s?.Length ?? throw new ArgumentNullException(nameof(s));")]
    [InlineData("public static Result<int> Load(int i) => i >= 0 ? i : throw new ArgumentOutOfRangeException(nameof(i));")]
    [InlineData("public static Result<int> Load(CancellationToken ct) { if (ct.IsCancellationRequested) { throw new OperationCanceledException(ct); } return 1; }")]
    [InlineData("public static Result<int> Load(int i) => i switch { 1 => 1, _ => throw new UnreachableException() };")]
    [InlineData("public static Result<int> Load() { try { return 1; } catch (IOException e) { throw new OrderRejectedException(e.Message); } }")]
    [InlineData("public static Result<int> Load() { try { return 1; } catch (IOException) { throw; } }")]
    [InlineData("public static int Load() { throw new OrderRejectedException(\"x\"); }")]
    [InlineData("public static Result<int> Load() { Func<int> f = () => throw new OrderRejectedException(\"x\"); return 1; }")]
    [InlineData("public static Option<int> Load() { throw new OrderRejectedException(\"x\"); }")]
    [InlineData("public static Result<int> X { get; } = Parse() ?? throw new FormatException(); private static Result<int>? Parse() => null;")]
    public async Task OtherThrows_DoNotSuggest(string code)
    {
        var run = await AnalyzerRun.RunAsync(new ThrowInResultMemberAnalyzer(), $"{Header}\n{code}\n}}", TestContext.Current.CancellationToken);

        run.CompilerDiagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Should().BeEmpty();
        run.AnalyzerDiagnostics.Should().BeEmpty();
    }

    // The suggested form compiles in a Result member, sync and async (Error converts to Result<T>).
    [Theory]
    [InlineData("public static Result<int> Load(int id) { if (id == 0) { return Error.NotFound(\"code\", \"message\"); } return id; }")]
    [InlineData("public static async Task<Result<int>> LoadAsync(int id) { await Task.Yield(); return Error.Unexpected(\"code\", \"message\"); }")]
    [InlineData("public static Result<string> Load(string message) => Error.Validation(\"code\", message);")]
    [InlineData("public static Result<string> Load(string message) => Error.Forbidden(\"code\", message);")]
    [InlineData("public static Result<string> Load(string message) => Error.Unavailable(\"code\", message);")]
    [InlineData("public static Result<string> Load(string message) => Error.NotFound(\"code\", message);")]
    public async Task SuggestedForm_Compiles(string code)
    {
        var run = await AnalyzerRun.RunAsync(new ThrowInResultMemberAnalyzer(), $"{Header}\n{code}\n}}", TestContext.Current.CancellationToken);

        run.CompilerDiagnostics.Where(d => d.Severity == DiagnosticSeverity.Error || d.Id.StartsWith("CS86", System.StringComparison.Ordinal)).Should().BeEmpty();
        run.AnalyzerDiagnostics.Should().BeEmpty();
    }

    [Theory]
    [InlineData("public static Result<int> Load() { throw new ")]
    [InlineData("public static Result<int> Load() { throw new Missing(); }")]
    [InlineData("public static Result<int> Load() { throw 42; }")]
    public async Task BrokenCode_NeverThrows(string code)
    {
        var run = await AnalyzerRun.RunAsync(new ThrowInResultMemberAnalyzer(), $"{Header}\n{code}\n}}", TestContext.Current.CancellationToken);

        run.AnalyzerDiagnostics.Select(d => d.Id).Should().NotContain("AD0001");
    }
}
