namespace StandSure.Functional.Analyzers.Tests;

using System.Linq;
using System.Threading.Tasks;

using AwesomeAssertions;

using Microsoft.CodeAnalysis;

using Xunit;

/// <summary>
/// SSF2001: a <c>try</c>/<c>catch</c> inside a member that returns <c>Result&lt;T&gt;</c>. An Info suggestion on code that builds:
/// <c>Try.Run</c> plus <c>MapError</c> keeps exceptions out of a member that already returns failures.
/// </summary>
public sealed class TryCatchInResultMemberTests
{
    private const string Header = """
                                  using System;
                                  using System.IO;
                                  using System.Threading;
                                  using System.Threading.Tasks;
                                  using StandSure.Functional;
                                  public sealed record Receipt(string Id);
                                  public sealed class PaymentDeclinedException(string m) : Exception(m);
                                  public sealed class Gateway
                                  {
                                      public string Charge(string card) => card;
                                      public Task<Receipt> ChargeAsync(string card, CancellationToken ct) => Task.FromResult(new Receipt(card));
                                      public Receipt? Find(string id) => null;
                                  }
                                  public static class Probe
                                  {
                                      private static int Read() => 1;
                                      private static Task<int> ReadAsync() => Task.FromResult(1);
                                  """;

    [Theory]
    [InlineData("'Load'", "public static Result<int> Load() { try { return Read(); } catch (IOException e) { return Error.FromException(e); } }")]
    [InlineData("'Load'", "public static Result<int> Load() { try { return Read(); } catch { return Error.Unexpected(\"a\", \"b\"); } }")]
    [InlineData("'LoadAsync'", "public static async Task<Result<int>> LoadAsync() { try { return await ReadAsync(); } catch (Exception e) { return Error.FromException(e); } }")]
    [InlineData("'LoadAsync'", "public static async ValueTask<Result<int>> LoadAsync() { try { return await ReadAsync(); } catch (Exception e) { return Error.FromException(e); } }")]
    [InlineData("'Load'", "public static Result<int> Load() { try { return Read(); } catch (OperationCanceledException) { throw; } catch (IOException e) { return Error.FromException(e); } }")]
    [InlineData("The lambda", "public static int Load() { Func<Result<int>> f = () => { try { return Read(); } catch (IOException e) { return Error.FromException(e); } }; return 1; }")]
    [InlineData("'Local'", "public static int Load() { Result<int> Local() { try { return Read(); } catch (IOException e) { return Error.FromException(e); } } return 1; }")]
    [InlineData("'Value'", "public static Result<int> Value { get { try { return Read(); } catch (IOException e) { return Error.FromException(e); } } }")]
    public async Task TryCatch_InResultMember_Suggests(string member, string code)
    {
        var run = await AnalyzerRun.RunAsync(new TryCatchInResultMemberAnalyzer(), $"{Header}\n{code}\n}}", TestContext.Current.CancellationToken);

        run.CompilerDiagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Should().BeEmpty("the rule is about code that builds");
        var diagnostic = run.AnalyzerDiagnostics.Should().ContainSingle().Subject;
        diagnostic.Id.Should().Be("SSF2001");
        diagnostic.Severity.Should().Be(DiagnosticSeverity.Info);
        diagnostic.Location.SourceTree!.GetText(TestContext.Current.CancellationToken).ToString(diagnostic.Location.SourceSpan).Should().Be("try");
        diagnostic.GetMessage().Should().StartWith($"{member} returns a Result; instead of try/catch, wrap the call in Try.Run");
    }

    [Theory]
    [InlineData("public static int Load() { try { return Read(); } catch (IOException) { return 0; } }")]
    [InlineData("public static Result<int> Load() { try { return Read(); } finally { } }")]
    [InlineData("public static Result<int> Load() { try { return Read(); } catch (OperationCanceledException) { throw; } }")]
    [InlineData("public static Result<int> Load() { try { return Read(); } catch (TaskCanceledException) { throw; } }")]
    [InlineData("public static Result<int> Load() { int Local() { try { return Read(); } catch (IOException) { return 0; } } return Local(); }")]
    [InlineData("public static Result<int> Load() { Func<int> f = () => { try { return Read(); } catch (IOException) { return 0; } }; return f(); }")]
    [InlineData("public static Option<int> Load() { try { return Read(); } catch (IOException) { return default; } }")]
    [InlineData("public static Task<int> LoadAsync() { try { return ReadAsync(); } catch (IOException) { return Task.FromResult(0); } }")]
    public async Task OtherMembers_DoNotSuggest(string code)
    {
        var run = await AnalyzerRun.RunAsync(new TryCatchInResultMemberAnalyzer(), $"{Header}\n{code}\n}}", TestContext.Current.CancellationToken);

        run.CompilerDiagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Should().BeEmpty();
        run.AnalyzerDiagnostics.Should().BeEmpty();
    }

    // The forms docs/diagnostics/SSF2001.md shows must compile as written, with no nullable warning. For a reference type,
    // Try.Run returns Result<T?>: the page ends the chain with `!` when the call never returns null, or binds a null check.
    [Theory]
    [InlineData("public static Result<int> Count() => Try.Run(() => Read()).MapError(error => error.Exception is IOException io ? Error.Unavailable(\"disk.unavailable\", io.Message) : error);")]
    [InlineData("public static Result<Receipt> Charge(Gateway gateway, string card) => Try.Run(() => new Receipt(gateway.Charge(card))).MapError(error => error.Exception is PaymentDeclinedException ex ? Error.Validation(\"payment.declined\", ex.Message) : error)!;")]
    [InlineData("public static Task<Result<Receipt>> ChargeAsync(Gateway gateway, string card, CancellationToken ct) => Try.RunAsync(token => gateway.ChargeAsync(card, token), ct).MapErrorAsync(error => error.Exception is PaymentDeclinedException ex ? Error.Validation(\"payment.declined\", ex.Message) : error)!;")]
    [InlineData("public static Result<Receipt> Find(Gateway gateway, string id) => Try.Run(() => gateway.Find(id)).Bind(r => r is { } found ? Result.Success(found) : Result.Failure<Receipt>(Error.NotFound(\"receipt.not_found\", $\"No receipt {id}.\")));")]
    public async Task SuggestedForm_Compiles(string code)
    {
        var run = await AnalyzerRun.RunAsync(new TryCatchInResultMemberAnalyzer(), $"{Header}\n{code}\n}}", TestContext.Current.CancellationToken);

        run.CompilerDiagnostics.Where(d => d.Severity == DiagnosticSeverity.Error || d.Id.StartsWith("CS86", System.StringComparison.Ordinal))
            .Should().BeEmpty();
        run.AnalyzerDiagnostics.Should().BeEmpty();
    }

    [Fact]
    public async Task ConsumersOwnResult_DoesNotSuggest()
    {
        const string source = """
                              using System.IO;
                              public sealed class Result<T> { public static implicit operator Result<T>(T v) => new(); }
                              public static class Probe { public static Result<int> Load() { try { return 1; } catch (IOException) { return 0; } } }
                              """;

        var run = await AnalyzerRun.RunAsync(new TryCatchInResultMemberAnalyzer(), source, TestContext.Current.CancellationToken);

        run.AnalyzerDiagnostics.Should().BeEmpty();
    }

    [Theory]
    [InlineData("public static Result<int> Load() { try { return Read(); } catch (")]
    [InlineData("public static Result<Missing> Load() { try { } catch { } }")]
    [InlineData("public static Result<int> Load() => try")]
    public async Task BrokenCode_NeverThrows(string code)
    {
        var run = await AnalyzerRun.RunAsync(new TryCatchInResultMemberAnalyzer(), $"{Header}\n{code}\n}}", TestContext.Current.CancellationToken);

        run.AnalyzerDiagnostics.Select(d => d.Id).Should().NotContain("AD0001");
    }
}
