namespace StandSure.Functional.Analyzers.Tests;

using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

using AwesomeAssertions;

using Microsoft.CodeAnalysis;

using Xunit;

/// <summary>
/// SSF4001: a member whose cognitive complexity is over the limit (default 15, from <c>.editorconfig</c>). Info, so it is
/// advice in the IDE and never fails a build. The expected scores follow Sonar's white paper, worked by hand.
/// </summary>
public sealed class CognitiveComplexityTests
{
    private const string Header = """
                                  using System;
                                  public sealed class Probe
                                  {
                                      private int n;
                                  """;

    public static TheoryData<int, string> Scores => new()
    {
        { 0, "public int Add(int a, int b) => a + b;" },
        { 0, "public string? Name(string? a, string? b) => a?.Trim() ?? b;" },
        { 1, "public bool Small(int x) => x is 1 or 2 or 3;" },
        { 2, "public bool Range(int x) => x is > 0 and < 10 or 42;" },
        { 1, "public bool All(bool a, bool b, bool c) => a && (b && c);" },
        { 2, "public bool NotBoth(bool a, bool b, bool c) => !(a && b) && c;" },
        { 2, "public int Fact(int n) => n <= 1 ? 1 : n * Fact(n - 1);" },
        { 2, "public T Nth<T>(T[] xs, int i) => i == 0 ? xs[0] : Nth(xs, i - 1);" },
        { 0, "public int Size(string s) => Size(s.Length); public int Size(int n) => n;" },
        {
            // Sonar's sumOfPrimes, with goto for Java's labeled continue: for +1, for +2, if +3, goto +1.
            7, """
               public int SumOfPrimes(int max)
               {
                   var total = 0;
                   for (var i = 1; i <= max; ++i)
                   {
                       for (var j = 2; j < i; ++j)
                       {
                           if (i % j == 0)
                           {
                               goto Next;
                           }
                       }
                       total += i;
                       Next: ;
                   }
                   return total;
               }
               """
        },
        {
            // Sonar's getWords: a switch adds one, however many cases.
            1, """
               public string GetWords(int number)
               {
                   switch (number)
                   {
                       case 1: return "one";
                       case 2: return "a couple";
                       case 3: return "a few";
                       default: return "lots";
                   }
               }
               """
        },
        {
            // if +1; the operators run &&, ||, && for +3.
            4, "public bool Mixed(bool a, bool b, bool c, bool d, bool e, bool f) { if (a && b && c || d || e && f) { return true; } return false; }"
        },
        { 3, "public int Sign(int x) { if (x > 0) { return 1; } else if (x < 0) { return -1; } else { return 0; } }" },
        {
            // for +1, if +2 (nested), else if +1, else +1: else never pays for nesting.
            5, "public int Count(int[] xs) { var c = 0; for (var i = 0; i < xs.Length; i++) { if (xs[i] > 0) { c++; } else if (xs[i] < 0) { c--; } else { c += 2; } } return c; }"
        },
        { 3, "public int Pick(bool a, bool b) { if (a) { return b ? 1 : 2; } return 0; }" },
        { 2, "public Func<int, int> Step() => x => { if (x > 0) { return 1; } return 0; };" },
        { 3, "public int Read(Func<int> f, bool log) { try { return f(); } catch (InvalidOperationException) { if (log) { return -1; } return 0; } }" },
        { 2, "public int Read(Func<int> f) { try { return f(); } catch (InvalidOperationException) { return -1; } catch (ArgumentException) { return -2; } finally { this.n++; } }" },
        { 3, "public int Sum(int[] xs) { var t = 0; foreach (var x in xs) { t += x switch { 0 => 0, _ => 1 }; } return t; }" },
        { 4, "public int Guard(int x) { if (x == 1) { return 1; } if (x == 2) { return 2; } if (x == 3) { return 3; } if (x == 4) { return 4; } return 0; }" },
        { 3, "public void Spin(int x) { while (x > 0) { do { x--; } while (x > 10); } }" },
        {
            // The local function nests its body (if +2) and calls itself (+1).
            3, "public int Count(int n) { return Go(n); static int Go(int k) { if (k <= 0) { return 0; } return 1 + Go(k - 1); } }"
        },
        { 4, "public void E(bool a, bool b) { if (a) { } else { if (b) { } } }" },
        { 2, "public void F(bool a, bool b) { try { } catch (Exception) when (a && b) { } }" },
        { 4, "public void G(int x, bool a) { switch (x) { case 1: goto case 2; case 2: if (a) { } break; } }" },
        { 3, "public void H((int, int)[] xs) { foreach (var (a, b) in xs) { if (a > b) { } } }" },
        { 2, "public int M(int k) => k <= 0 ? 0 : this.M(k - 1);" },
    };

    [Theory]
    [MemberData(nameof(Scores))]
    public async Task Score_FollowsCognitiveComplexity(int expected, string members)
    {
        var run = await RunAsync(members, limit: "0");

        run.CompilerDiagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Should().BeEmpty("the snippet must build");
        run.AnalyzerDiagnostics.Select(Score).DefaultIfEmpty(0).Max().Should().Be(expected);
    }

    public static TheoryData<int, string> ExtensionMethods => new()
    {
        {
            2,
            "public static int Depth(this Node n) => n.Next is null ? 0 : 1 + n.Next.Depth();"
        },
        {
            2,
            "public static int Walk<T>(this List<T> xs) => xs.Count == 0 ? 0 : 1 + xs.GetRange(1, xs.Count - 1).Walk<T>();"
        },
        {
            2,
            "public static int Skip(this Node n) => n.Next is null ? 0 : 1 + Skip(n.Next);"
        },
    };

    [Theory]
    [MemberData(nameof(ExtensionMethods))]
    public async Task RecursionThroughExtensionSyntax_IsCounted(int expected, string member)
    {
        var source = $$"""
                     using System.Collections.Generic;
                     public sealed class Node
                     {
                         public Node? Next;
                     }
                     public static class Extensions
                     {
                         {{member}}
                     }
                     """;

        var run = await RunSourceAsync(source, limit: "0");

        run.CompilerDiagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Should().BeEmpty("the snippet must build");
        Score(run.AnalyzerDiagnostics.Should().ContainSingle().Subject).Should().Be(expected);
    }

    [Fact]
    public async Task OverTheDefaultLimit_IsAnInfoOnTheName()
    {
        var run = await RunAsync(Guards(16));

        var diagnostic = run.AnalyzerDiagnostics.Should().ContainSingle().Subject;
        diagnostic.Id.Should().Be("SSF4001");
        diagnostic.Severity.Should().Be(DiagnosticSeverity.Info);
        TextAt(diagnostic).Should().Be("Check");
        diagnostic.GetMessage(CultureInfo.InvariantCulture).Should()
            .Be("'Check' has a cognitive complexity of 16, over the limit of 15; extract methods until each one fits in your head");
    }

    [Fact]
    public async Task AtTheDefaultLimit_IsNotReported()
    {
        var run = await RunAsync(Guards(15));

        run.AnalyzerDiagnostics.Should().BeEmpty();
    }

    [Theory]
    [InlineData("3", 4, true)]
    [InlineData("3", 3, false)]
    [InlineData(" 20 ", 16, false)]
    [InlineData("20", 21, true)]
    public async Task Limit_ComesFromEditorConfig(string limit, int guards, bool reported)
    {
        var run = await RunAsync(Guards(guards), limit);

        run.AnalyzerDiagnostics.Should().HaveCount(reported ? 1 : 0);
    }

    [Theory]
    [InlineData("ten")]
    [InlineData("-1")]
    [InlineData("")]
    [InlineData("1.5")]
    public async Task UnreadableLimit_FallsBackToTheDefault(string limit)
    {
        var over = await RunAsync(Guards(16), limit);
        var at = await RunAsync(Guards(15), limit);

        over.AnalyzerDiagnostics.Should().ContainSingle().Which.GetMessage(CultureInfo.InvariantCulture).Should().Contain("over the limit of 15");
        at.AnalyzerDiagnostics.Should().BeEmpty();
    }

    [Theory]
    [InlineData("'Probe'", "Probe", "public Probe(int x) { if (x > 0) { this.n = x; } }")]
    [InlineData("'~Probe'", "Probe", "~Probe() { if (this.n > 0) { this.n = 0; } }")]
    [InlineData("'operator +'", "+", "public static Probe operator +(Probe a, Probe b) => a.n > b.n ? a : b;")]
    [InlineData("'implicit operator int'", "operator", "public static implicit operator int(Probe p) => p.n > 0 ? p.n : 0;")]
    [InlineData("'Total.get'", "get", "public int Total { get { if (this.n > 0) { return this.n; } return 0; } }")]
    [InlineData("'Total.set'", "set", "public int Total { get => 0; set { if (value > 0) { this.n = value; } } }")]
    [InlineData("'Total'", "Total", "public int Total => this.n > 0 ? this.n : 0;")]
    [InlineData("'this[]'", "this", "public int this[int i] => i > 0 ? i : 0;")]
    [InlineData("'Changed.add'", "add", "public event EventHandler? Changed { add { if (value is not null) { this.n++; } } remove { } }")]
    public async Task EveryKindOfMember_IsMeasured(string name, string at, string member)
    {
        var run = await RunAsync(member, limit: "0");

        run.CompilerDiagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Should().BeEmpty();
        var diagnostic = run.AnalyzerDiagnostics.Should().ContainSingle().Subject;
        TextAt(diagnostic).Should().Be(at);
        diagnostic.GetMessage(CultureInfo.InvariantCulture).Should().StartWith($"{name} has a cognitive complexity of 1,");
    }

    [Fact]
    public async Task LambdasAndLocalFunctions_CountTowardTheirMember()
    {
        const string member = "public int Outer(int[] xs) { Func<int, int> f = x => x > 0 ? 1 : 0; return Local(); int Local() { if (xs.Length > 0) { return f(xs[0]); } return 0; } }";

        var run = await RunAsync(member, limit: "0");

        var diagnostic = run.AnalyzerDiagnostics.Should().ContainSingle().Subject;
        TextAt(diagnostic).Should().Be("Outer");
        diagnostic.Properties[CognitiveComplexityAnalyzer.ScoreProperty].Should().Be("4");
    }

    [Theory]
    [InlineData("public int Total { get; set; }")]
    [InlineData("public int Total { get; } = DateTime.Now.Second > 0 ? 1 : 0;")]
    [InlineData("public abstract class Shape { public abstract int Area(); }")]
    public async Task CodeOutsideAMembersBody_IsNotMeasured(string member)
    {
        var run = await RunAsync(member, limit: "0");

        run.CompilerDiagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Should().BeEmpty();
        run.AnalyzerDiagnostics.Should().BeEmpty();
    }

    [Fact]
    public async Task GeneratedCode_IsNotMeasured()
    {
        var source = "// <auto-generated/>\n" + Header + "\n" + Guards(16) + "\n}";

        var run = await AnalyzerRun.RunAsync(new CognitiveComplexityAnalyzer(), source, TestContext.Current.CancellationToken);

        run.AnalyzerDiagnostics.Should().BeEmpty();
    }

    [Theory]
    [InlineData("public int Broken(int x) { if (x > ")]
    [InlineData("public int Broken(int x) => Missing(x) ? Broken(x) : 0;")]
    [InlineData("public int Broken(int x) { int Local() => Local(; }")]
    public async Task BrokenCode_NeverThrows(string member)
    {
        var run = await RunAsync(member, limit: "0");

        run.AnalyzerDiagnostics.Select(d => d.Id).Should().NotContain("AD0001");
    }

    private static Task<AnalyzerRun> RunAsync(string members, string? limit = null) =>
        RunSourceAsync($"{Header}\n{members}\n}}", limit);

    private static Task<AnalyzerRun> RunSourceAsync(string source, string? limit = null)
    {
        var options = limit is null ? null : TestConfigOptionsProvider.With(ComplexityLimit.Key, limit);

        return AnalyzerRun.RunAsync(
            new CognitiveComplexityAnalyzer(),
            source,
            TestContext.Current.CancellationToken,
            options);
    }

    private static int Score(Diagnostic diagnostic) =>
        int.Parse(diagnostic.Properties[CognitiveComplexityAnalyzer.ScoreProperty]!, CultureInfo.InvariantCulture);

    /// <summary>A method of flat guard clauses: each <c>if</c> adds exactly one, so <paramref name="count"/> is its score.</summary>
    private static string Guards(int count)
    {
        var guards = Enumerable.Range(1, count).Select(i => $"if (x == {i}) {{ return {i}; }}");

        return $"public int Check(int x) {{ {string.Join(" ", guards)} return 0; }}";
    }

    private static string TextAt(Diagnostic diagnostic) =>
        diagnostic.Location.SourceTree!.GetText(TestContext.Current.CancellationToken).ToString(diagnostic.Location.SourceSpan);
}
