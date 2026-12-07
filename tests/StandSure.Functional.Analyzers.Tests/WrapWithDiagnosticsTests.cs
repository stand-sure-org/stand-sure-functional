namespace StandSure.Functional.Analyzers.Tests;

using System.Linq;

using AwesomeAssertions;

using Microsoft.CodeAnalysis;

using Xunit;

/// <summary>
/// SSF3001–SSF3003: the generator reports a <c>[WrapWith]</c> it cannot write, at the attribute. Each case is checked
/// both ways: a wrapper is generated or a diagnostic is reported, never both and never neither.
/// </summary>
public sealed class WrapWithDiagnosticsTests
{
    private const string Header = """
                                  using System;
                                  using StandSure.Functional;
                                  public static class Log
                                  {
                                      public static TResult Invoke<TState, TResult>(TState state, Func<TState, TResult> next, string member) => next(state);
                                      public static System.Threading.Tasks.Task<TResult> InvokeAsync<TState, TResult>(TState state, Func<TState, System.Threading.Tasks.Task<TResult>> next, string member) => next(state);
                                  }
                                  """;

    [Theory]
    [InlineData("public partial class Svc { [WrapWith(typeof(Log))] public partial int Place(int id); private int PlaceCore(int id) => id; }", null, null)]
    [InlineData("public partial class Svc { [WrapWith(typeof(Log))] public partial int Place(int id); private int PlaceCore(long id) => 1; }", "SSF3001", "[WrapWith] on 'Place' needs its body in a method named 'PlaceCore' with the same parameters and return type")]
    [InlineData("public partial class Svc { [WrapWith(typeof(Log))] public partial int Place(int id); private int Other(int id) => id; }", "SSF3001", "[WrapWith] on 'Place' needs its body in a method named 'PlaceCore' with the same parameters and return type")]
    [InlineData("public partial class Svc { [WrapWith(typeof(Log))] public partial string? Find(string? id); private string FindCore(string? id) => \"\"; }", "SSF3001", "[WrapWith] on 'Find' needs its body in a method named 'FindCore' with the same parameters and return type")]
    [InlineData("public partial class Svc { [WrapWith(typeof(Log))] public partial System.Threading.Tasks.Task<int> PlaceAsync(int id); private System.Threading.Tasks.Task<int> PlaceCoreAsync(int id) => System.Threading.Tasks.Task.FromResult(id); }", null, null)]
    [InlineData("public partial class Svc { [WrapWith(typeof(Log))] public partial System.Threading.Tasks.Task<int> PlaceAsync(int id); private System.Threading.Tasks.Task<long> PlaceCoreAsync(int id) => System.Threading.Tasks.Task.FromResult(1L); }", "SSF3001", "[WrapWith] on 'PlaceAsync' needs its body in a method named 'PlaceCoreAsync' with the same parameters and return type")]
    [InlineData("public partial class Svc { [WrapWith(typeof(Log))] public partial System.Threading.Tasks.Task PlaceAsync(int id); private System.Threading.Tasks.Task PlaceCoreAsync(int id) => System.Threading.Tasks.Task.CompletedTask; }", "SSF3002", "[WrapWith] cannot wrap 'PlaceAsync': it returns Task without a result (only Task<T> is supported)")]
    [InlineData("public partial class Svc { [WrapWith(typeof(Log))] public partial System.Threading.Tasks.ValueTask<int> PlaceAsync(int id); private System.Threading.Tasks.ValueTask<int> PlaceCoreAsync(int id) => new(id); }", "SSF3002", "[WrapWith] cannot wrap 'PlaceAsync': it returns ValueTask<T> (only Task<T> is supported)")]
    [InlineData("public partial class Svc { [WrapWith(typeof(Log))] partial void Place(int id); private void PlaceCore(int id) { } }", "SSF3002", "[WrapWith] cannot wrap 'Place': it returns void")]
    [InlineData("public partial class Svc { [WrapWith(typeof(Log))] public partial int Place(ref int id); private int PlaceCore(ref int id) => id; }", "SSF3002", "[WrapWith] cannot wrap 'Place': parameter 'id' is passed by reference")]
    [InlineData("public partial class Svc { [WrapWith(typeof(Log))] public partial int Place(Span<int> ids); private int PlaceCore(Span<int> ids) => 1; }", "SSF3002", "[WrapWith] cannot wrap 'Place': parameter 'ids' is a ref struct")]
    [InlineData("public unsafe partial class Svc { [WrapWith(typeof(Log))] public partial int Read(int* p); private int ReadCore(int* p) => *p; }", "SSF3002", "[WrapWith] cannot wrap 'Read': parameter 'p' is a pointer")]
    [InlineData("public unsafe partial class Svc { [WrapWith(typeof(Log))] public partial delegate*<int> Get(); private delegate*<int> GetCore() => null; }", "SSF3002", "[WrapWith] cannot wrap 'Get': it returns a pointer")]
    [InlineData("public partial class Svc { [WrapWith(typeof(Log))] public partial int Place(int id); public partial int Place(int id) => id; private int PlaceCore(int id) => id; }", "SSF3003", "[WrapWith] on 'Place' needs a partial method declaration without a body, in partial types: the method already has an implementation")]
    [InlineData("public partial struct Svc { [WrapWith(typeof(Log))] public partial int Place(int id); private int PlaceCore(int id) => id; }", "SSF3002", "[WrapWith] cannot wrap 'Place': 'Svc' is a struct")]
    [InlineData("public class Svc { [WrapWith(typeof(Log))] public int Place(int id) => id; }", "SSF3003", "[WrapWith] on 'Place' needs a partial method declaration without a body, in partial types: the method is not partial")]
    [InlineData("public class Svc { [WrapWith(typeof(Log))] public partial int Place(int id); private int PlaceCore(int id) => id; }", "SSF3003", "[WrapWith] on 'Place' needs a partial method declaration without a body, in partial types: the containing type 'Svc' is not partial")]
    public void EachTarget_IsGeneratedOrReported_NeverBoth(string code, string? id, string? message)
    {
        var source = $"{Header}\n{code}\n";
        var ct = TestContext.Current.CancellationToken;

        var generated = GeneratorRun.Run(source, ct);

        if (id is null)
        {
            generated.DriverDiagnostics.Should().BeEmpty();
            generated.Generated.Should().ContainSingle();
            generated.Problems.Should().BeEmpty();
            return;
        }

        generated.Generated.Should().BeEmpty();
        var diagnostic = generated.DriverDiagnostics.Should().ContainSingle().Subject;
        diagnostic.Id.Should().Be(id);
        diagnostic.Severity.Should().Be(DiagnosticSeverity.Error);
        diagnostic.GetMessage().Should().Be(message);
        diagnostic.Location.GetLineSpan().Path.Should().Be("Consumer.cs");
        source.Substring(diagnostic.Location.SourceSpan.Start, diagnostic.Location.SourceSpan.Length).Should().Be("WrapWith(typeof(Log))");
    }

    [Fact]
    public void ConsumersOwnWrapWith_IsIgnored()
    {
        const string source = """
                              [System.AttributeUsage(System.AttributeTargets.Method)]
                              public sealed class WrapWithAttribute(System.Type t) : System.Attribute;
                              public class Svc { [WrapWith(typeof(Svc))] public int Place(int id) => id; }
                              """;

        var run = GeneratorRun.Run(source, TestContext.Current.CancellationToken);

        run.DriverDiagnostics.Should().BeEmpty();
        run.Generated.Should().BeEmpty();
    }

    [Theory]
    [InlineData("public partial class Svc { [WrapWith(typeof(Missing))] public partial int Place(int id); }")]
    [InlineData("public partial class Svc { [WrapWith] public partial int Place(int id); }")]
    [InlineData("public partial class Svc { [WrapWith(typeof(Log))] public partial int Place(int id")]
    public void BrokenCode_NeverThrows(string code)
    {
        // GeneratorRun.Run throws if the generator threw; a crash would also surface as CS8784/CS8785.
        var run = GeneratorRun.Run($"{Header}\n{code}\n", TestContext.Current.CancellationToken);

        run.DriverDiagnostics.Select(d => d.Id).Should().NotContain(i => i == "CS8784" || i == "CS8785");
    }
}
