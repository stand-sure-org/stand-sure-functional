namespace StandSure.Functional.Analyzers.Tests;

using System.Linq;
using System.Threading.Tasks;

using AwesomeAssertions;

using Microsoft.CodeAnalysis;

using Xunit;

/// <summary>
/// SSF3001–SSF3003 report a <c>[WrapWith]</c> the generator cannot write. Each case is checked both ways: the generator
/// writes a wrapper or the analyzer reports, never both and never neither.
/// </summary>
public sealed class WrapWithAnalyzerTests
{
    private const string Header = """
                                  using System;
                                  using StandSure.Functional;
                                  public static class Log
                                  {
                                      public static TResult Invoke<TState, TResult>(TState state, Func<TState, TResult> next, string member) => next(state);
                                  }
                                  """;

    [Theory]
    [InlineData("public partial class Svc { [WrapWith(typeof(Log))] public partial int Place(int id); private int PlaceCore(int id) => id; }", null, null)]
    [InlineData("public partial class Svc { [WrapWith(typeof(Log))] public partial int Place(int id); private int PlaceCore(long id) => 1; }", "SSF3001", "[WrapWith] on 'Place' needs its body in a method named 'PlaceCore' with the same parameters and return type")]
    [InlineData("public partial class Svc { [WrapWith(typeof(Log))] public partial int Place(int id); private int Other(int id) => id; }", "SSF3001", "[WrapWith] on 'Place' needs its body in a method named 'PlaceCore' with the same parameters and return type")]
    [InlineData("public partial class Svc { [WrapWith(typeof(Log))] public partial string? Find(string? id); private string FindCore(string? id) => \"\"; }", "SSF3001", "[WrapWith] on 'Find' needs its body in a method named 'FindCore' with the same parameters and return type")]
    [InlineData("public partial class Svc { [WrapWith(typeof(Log))] public partial System.Threading.Tasks.Task<int> PlaceAsync(int id); private System.Threading.Tasks.Task<int> PlaceCoreAsync(int id) => System.Threading.Tasks.Task.FromResult(id); }", "SSF3002", "[WrapWith] cannot wrap 'PlaceAsync': it returns a task (async methods are not supported yet)")]
    [InlineData("public partial class Svc { [WrapWith(typeof(Log))] partial void Place(int id); private void PlaceCore(int id) { } }", "SSF3002", "[WrapWith] cannot wrap 'Place': it returns void")]
    [InlineData("public partial class Svc { [WrapWith(typeof(Log))] public partial int Place(ref int id); private int PlaceCore(ref int id) => id; }", "SSF3002", "[WrapWith] cannot wrap 'Place': parameter 'id' is passed by reference")]
    [InlineData("public partial class Svc { [WrapWith(typeof(Log))] public partial int Place(Span<int> ids); private int PlaceCore(Span<int> ids) => 1; }", "SSF3002", "[WrapWith] cannot wrap 'Place': parameter 'ids' is a ref struct")]
    [InlineData("public partial struct Svc { [WrapWith(typeof(Log))] public partial int Place(int id); private int PlaceCore(int id) => id; }", "SSF3002", "[WrapWith] cannot wrap 'Place': 'Svc' is a struct")]
    [InlineData("public class Svc { [WrapWith(typeof(Log))] public int Place(int id) => id; }", "SSF3003", "[WrapWith] on 'Place' needs a partial method declaration without a body, in partial types: the method is not partial")]
    [InlineData("public class Svc { [WrapWith(typeof(Log))] public partial int Place(int id); private int PlaceCore(int id) => id; }", "SSF3003", "[WrapWith] on 'Place' needs a partial method declaration without a body, in partial types: the containing type 'Svc' is not partial")]
    public async Task EachTarget_IsGeneratedOrReported_NeverBoth(string code, string? id, string? message)
    {
        var source = $"{Header}\n{code}\n";
        var ct = TestContext.Current.CancellationToken;

        var analyzed = await AnalyzerRun.RunAsync(new WrapWithAnalyzer(), source, ct);
        var generated = GeneratorRun.Run(source, ct);

        if (id is null)
        {
            analyzed.AnalyzerDiagnostics.Should().BeEmpty();
            generated.Generated.Should().ContainSingle();
            generated.Problems.Should().BeEmpty();
            return;
        }

        generated.Generated.Should().BeEmpty();
        var diagnostic = analyzed.AnalyzerDiagnostics.Should().ContainSingle().Subject;
        diagnostic.Id.Should().Be(id);
        diagnostic.Severity.Should().Be(DiagnosticSeverity.Error);
        diagnostic.GetMessage().Should().Be(message);
        diagnostic.Location.SourceTree!.GetText(ct).ToString(diagnostic.Location.SourceSpan).Should().Be("WrapWith(typeof(Log))");
    }

    [Fact]
    public async Task ConsumersOwnWrapWith_IsIgnored()
    {
        const string source = """
                              [System.AttributeUsage(System.AttributeTargets.Method)]
                              public sealed class WrapWithAttribute(System.Type t) : System.Attribute;
                              public class Svc { [WrapWith(typeof(Svc))] public int Place(int id) => id; }
                              """;

        var run = await AnalyzerRun.RunAsync(new WrapWithAnalyzer(), source, TestContext.Current.CancellationToken);

        run.AnalyzerDiagnostics.Should().BeEmpty();
    }

    [Theory]
    [InlineData("public partial class Svc { [WrapWith(typeof(Missing))] public partial int Place(int id); }")]
    [InlineData("public partial class Svc { [WrapWith] public partial int Place(int id); }")]
    [InlineData("public partial class Svc { [WrapWith(typeof(Log))] public partial int Place(int id")]
    public async Task BrokenCode_NeverThrows(string code)
    {
        var source = $"{Header}\n{code}\n";
        var ct = TestContext.Current.CancellationToken;

        var run = await AnalyzerRun.RunAsync(new WrapWithAnalyzer(), source, ct);
        GeneratorRun.Run(source, ct).Output.GetDiagnostics(ct).Select(d => d.Id).Should().NotContain(i => i.StartsWith("CS8784") || i.StartsWith("CS8785"), "the generator must not crash");

        run.AnalyzerDiagnostics.Select(d => d.Id).Should().NotContain("AD0001");
    }
}
