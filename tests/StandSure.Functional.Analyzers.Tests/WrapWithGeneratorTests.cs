namespace StandSure.Functional.Analyzers.Tests;

using System.Linq;
using System.Threading.Tasks;

using AwesomeAssertions;

using Microsoft.CodeAnalysis;

using Xunit;

/// <summary>
/// The <c>[WrapWith]</c> generator writes a partial method's body: a call to the wrapper's static <c>Invoke</c> around
/// <c>&lt;Name&gt;Core</c>. The output must compile with no warnings under nullable, and every call must go through the wrapper.
/// </summary>
public sealed class WrapWithGeneratorTests
{
    private const string Wrapper = """
                                   using System;
                                   using System.Collections.Generic;
                                   using System.Threading.Tasks;
                                   using StandSure.Functional;
                                   public static class Log
                                   {
                                       public static readonly List<string> Calls = new();

                                       public static TResult Invoke<TState, TResult>(TState state, Func<TState, TResult> next, string member)
                                       {
                                           Calls.Add(member);
                                           return next(state);
                                       }

                                       public static async Task<TResult> InvokeAsync<TState, TResult>(TState state, Func<TState, Task<TResult>> next, string member)
                                       {
                                           Calls.Add(member);
                                           await Task.Delay(1).ConfigureAwait(false);
                                           var result = await next(state).ConfigureAwait(false);
                                           Calls.Add(member + ":exit");
                                           return result;
                                       }
                                   }
                                   """;

    [Fact]
    public void InstanceMethod_CallsTheWrapper_AroundCore()
    {
        const string source = Wrapper + """

            public sealed record Order(int Id, string? Note);

            public partial class OrderService
            {
                [WrapWith(typeof(Log))]
                public partial Result<Order> Place(int id, string? note);

                private Result<Order> PlaceCore(int id, string? note) => new Order(id, note);
            }

            public static class Probe
            {
                public static string Run()
                {
                    Log.Calls.Clear();
                    var placed = new OrderService().Place(7, "rush");
                    return $"{string.Join(",", Log.Calls)}|{placed.GetValueOrDefault(new Order(0, null))}";
                }
            }
            """;

        var run = GeneratorRun.Run(source, TestContext.Current.CancellationToken);

        run.Problems.Should().BeEmpty();
        run.Call("Probe", "Run").Should().Be("OrderService.Place|Order { Id = 7, Note = rush }");
    }

    [Theory]
    [InlineData("public partial int Count(); private int CountCore() => 1;", "new Svc().Count()")]
    [InlineData("public partial int Twice(int x); private int TwiceCore(int x) => x * 2;", "new Svc().Twice(1) - 1")]
    [InlineData("public static partial int Zero(); private static int ZeroCore() => 1;", "Svc.Zero()")]
    [InlineData("public static partial int One(int x); private static int OneCore(int x) => x;", "Svc.One(1)")]
    [InlineData("public static partial int Sum(int a, int b, int c); private static int SumCore(int a, int b, int c) => a + b + c - 5;", "Svc.Sum(1, 2, 3)")]
    [InlineData("internal partial int Many(int a, int b, int c, int d, int e, int f, int g, int h, int i); private int ManyCore(int a, int b, int c, int d, int e, int f, int g, int h, int i) => a + b + c + d + e + f + g + h + i - 44;", "new Svc().Many(1, 2, 3, 4, 5, 6, 7, 8, 9)")]
    [InlineData("public partial int Sum(params int[] xs); private int SumCore(params int[] xs) => xs.Length - 1;", "new Svc().Sum(1, 2)")]
    [InlineData("public partial int Kw(int @class); private int KwCore(int @class) => @class;", "new Svc().Kw(1)")]
    [InlineData("public partial int Defaults(int x = 1, [System.Runtime.CompilerServices.CallerMemberName] string name = \"\"); private int DefaultsCore(int x, string name) => x;", "new Svc().Defaults()")]
    [InlineData("public partial (int Id, string? Name) Pair(string? name); private (int Id, string? Name) PairCore(string? name) => (1, name);", "new Svc().Pair(null).Id")]
    [InlineData("public partial T First<T>(T[] xs) where T : notnull, System.IComparable<T>; private T FirstCore<T>(T[] xs) where T : notnull, System.IComparable<T> => xs[0];", "new Svc().First(new[] { 1 })")]
    [InlineData("public partial T Make<T>() where T : class, new(); private T MakeCore<T>() where T : class, new() => new T(); public partial int Val<TV>(TV v) where TV : unmanaged; private int ValCore<TV>(TV v) where TV : unmanaged => 1;", "new Svc().Val(1)")]
    [InlineData("public virtual partial int Virt(); private int VirtCore() => 1;", "new Svc().Virt()")]
    [InlineData("public partial T Echo<T>(T x); private T EchoCore<T>(T x) => x;", "new Svc().Echo(1)")]
    [InlineData("public partial T? Maybe<T>(T? x) where T : class; private T? MaybeCore<T>(T? x) where T : class => x; public partial int One(); private int OneCore() => 1;", "new Svc().One()")]
    [InlineData("public partial Task<int> GetAsync(); private async Task<int> GetCoreAsync() => await Task.Run(() => 1).ConfigureAwait(false);", "new Svc().GetAsync().Result")]
    [InlineData("public static partial Task<int> AddAsync(int a, int b); private static Task<int> AddCoreAsync(int a, int b) => Task.FromResult(a + b - 2);", "Svc.AddAsync(1, 2).Result")]
    [InlineData("public partial Task<T> EchoAsync<T>(T x, System.Threading.CancellationToken ct) where T : notnull; private Task<T> EchoCoreAsync<T>(T x, System.Threading.CancellationToken ct) where T : notnull => Task.FromResult(x);", "new Svc().EchoAsync(1, default).Result")]
    [InlineData("public partial Task<string?> FindAsync(string? key); private Task<string?> FindCoreAsync(string? key) => Task.FromResult(key); public partial int One(); private int OneCore() => 1;", "new Svc().One()")]
    public void Shapes_CompileWarningFree_AndCallTheWrapper(string members, string call)
    {
        var source = Wrapper + $$"""

            public partial class Svc
            {
                {{string.Join("\n", members.Split("; ").Select(m => m.TrimEnd(';') + ";").Select(m => m.StartsWith("public partial") || m.StartsWith("public static partial") || m.StartsWith("internal partial") || m.StartsWith("public virtual partial") ? "[WrapWith(typeof(Log))] " + m : m))}}
            }

            public static class Probe
            {
                public static int Run()
                {
                    Log.Calls.Clear();
                    var value = {{call}};
                    // the async rows' calls end with .Result: the wrapper awaits with ConfigureAwait(false)
                    var entered = Log.Calls.FindAll(c => !c.EndsWith(":exit")).Count;
                    return entered == 1 && value == 1 ? 1 : -Log.Calls.Count;
                }
            }
            """;

        var run = GeneratorRun.Run(source, TestContext.Current.CancellationToken);

        run.Problems.Should().BeEmpty();
        run.Call("Probe", "Run").Should().Be(1);
    }

    [Fact]
    public void NestedGenericAndRecordTypes_AndTheGlobalNamespace()
    {
        const string source = Wrapper + """

            namespace Shop.Orders
            {
                public partial record Outer<TKey>
                {
                    public partial class Inner
                    {
                        [WrapWith(typeof(Log))]
                        public partial TKey Echo(TKey key);

                        private TKey EchoCore(TKey key) => key;
                    }
                }
            }

            public partial class Top
            {
                [WrapWith(typeof(Log))]
                public static partial string Hi();

                private static string HiCore() => "hi";
            }

            public static class Probe
            {
                public static string Run()
                {
                    Log.Calls.Clear();
                    var echoed = new Shop.Orders.Outer<int>.Inner().Echo(3);
                    return $"{echoed}{Top.Hi()}|{string.Join(",", Log.Calls)}";
                }
            }
            """;

        var run = GeneratorRun.Run(source, TestContext.Current.CancellationToken);

        run.Problems.Should().BeEmpty();
        run.Call("Probe", "Run").Should().Be("3hi|Outer.Inner.Echo,Top.Hi");
    }

    // Hint names must be unique per method: two types with the same method name, and overloads.
    [Fact]
    public void SameNamedTargets_EachGetTheirOwnFile()
    {
        const string source = Wrapper + """

            public partial class A
            {
                [WrapWith(typeof(Log))]
                public partial int Place(int id);

                [WrapWith(typeof(Log))]
                public partial int Place(long id);

                private int PlaceCore(int id) => 1;

                private int PlaceCore(long id) => 1;
            }

            public partial class B
            {
                [WrapWith(typeof(Log))]
                public partial int Place(int id);

                private int PlaceCore(int id) => 1;
            }

            namespace Other
            {
                public partial class A
                {
                    [WrapWith(typeof(Log))]
                    public partial int Place(int id);

                    private int PlaceCore(int id) => 1;
                }
            }

            public static partial class Tools
            {
                [WrapWith(typeof(Log))]
                public static partial int Place(int id);

                private static int PlaceCore(int id) => 1;
            }

            public static class Probe
            {
                public static int Run()
                {
                    Log.Calls.Clear();
                    var sum = new A().Place(1) + new A().Place(1L) + new B().Place(1) + new Other.A().Place(1) + Tools.Place(1);
                    return sum == 5 && Log.Calls.Count == 5 ? 1 : 0;
                }
            }
            """;

        var run = GeneratorRun.Run(source, TestContext.Current.CancellationToken);

        run.Problems.Should().BeEmpty();
        run.Generated.Should().HaveCount(5);
        run.Call("Probe", "Run").Should().Be(1);
    }

    // Hint names are compared ignoring case, so names that differ only in case must still get distinct files.
    [Fact]
    public void NamesDifferingOnlyInCase_EachGetTheirOwnFile()
    {
        const string source = Wrapper + """

            namespace Shop
            {
                public partial class Order
                {
                    [WrapWith(typeof(Log))]
                    public partial int Place(int id);

                    [WrapWith(typeof(Log))]
                    public partial int place(int id);

                    private int PlaceCore(int id) => 1;

                    private int placeCore(int id) => 1;
                }

                public partial class order
                {
                    [WrapWith(typeof(Log))]
                    public partial int Place(int id);

                    private int PlaceCore(int id) => 1;
                }
            }

            public static class Probe
            {
                public static int Run() => new Shop.Order().Place(1) + new Shop.Order().place(1) + new Shop.order().Place(1) == 3 ? 1 : 0;
            }
            """;

        var run = GeneratorRun.Run(source, TestContext.Current.CancellationToken);

        run.Problems.Should().BeEmpty();
        run.Generated.Should().HaveCount(3);
        run.Call("Probe", "Run").Should().Be(1);
    }

    // Keyword names escaped with @ in the namespace, the containing type and a type parameter.
    [Fact]
    public void KeywordNames_AreEscaped()
    {
        const string source = Wrapper + """

            namespace My.@default
            {
                public partial class @event
                {
                    [WrapWith(typeof(Log))]
                    public partial int Place();

                    [WrapWith(typeof(Log))]
                    public partial @class Echo<@class>(@class x);

                    private int PlaceCore() => 1;

                    private @class EchoCore<@class>(@class x) => x;
                }
            }

            public static class Probe
            {
                public static int Run() => new My.@default.@event().Place() + new My.@default.@event().Echo(1) == 2 ? 1 : 0;
            }
            """;

        var run = GeneratorRun.Run(source, TestContext.Current.CancellationToken);

        run.Problems.Should().BeEmpty();
        run.Call("Probe", "Run").Should().Be(1);
    }

    // A consumer with nullable disabled: the generated file enables it, and must not warn about oblivious types.
    [Fact]
    public void NullableDisabledConsumer_GetsNoWarnings()
    {
        const string source = "#nullable disable\n" + Wrapper + """

            public partial class Svc
            {
                [WrapWith(typeof(Log))]
                public partial string Name(string first, object extra);

                [WrapWith(typeof(Log))]
                public partial T Echo<T>(T x);

                private string NameCore(string first, object extra) => first;

                private T EchoCore<T>(T x) => x;
            }
            """;

        var run = GeneratorRun.Run(source, TestContext.Current.CancellationToken);

        run.Problems.Should().BeEmpty();
    }

    // A wrapper without a matching Invoke: the user sees the compiler's error in the generated file, which names Invoke.
    [Fact]
    public void WrapperWithoutInvoke_FailsInTheGeneratedFile_NamingInvoke()
    {
        const string source = Wrapper + """

            public static class NoInvoke
            {
            }

            public partial class Svc
            {
                [WrapWith(typeof(NoInvoke))]
                public partial int Count();

                private int CountCore() => 1;
            }
            """;

        var run = GeneratorRun.Run(source, TestContext.Current.CancellationToken);

        var error = run.Problems.Should().ContainSingle().Subject;
        error.Id.Should().Be("CS0117");
        error.GetMessage().Should().Contain("'NoInvoke' does not contain a definition for 'Invoke'");
    }

    // Task<T>: InvokeAsync runs around the awaited body, not only around creating the task.
    [Fact]
    public void AsyncMethod_CallsInvokeAsync_AroundTheAwait()
    {
        const string source = Wrapper + """

            public sealed record Order(int Id, string? Note);

            public partial class OrderService
            {
                public readonly List<string> Steps = new();

                [WrapWith(typeof(Log))]
                public partial Task<Result<Order>> PlaceAsync(int id, string? note, System.Threading.CancellationToken ct);

                private async Task<Result<Order>> PlaceCoreAsync(int id, string? note, System.Threading.CancellationToken ct)
                {
                    await Task.Delay(1, ct).ConfigureAwait(false);
                    Log.Calls.Add("body");
                    return new Order(id, note);
                }
            }

            public static class Probe
            {
                public static string Run()
                {
                    Log.Calls.Clear();
                    var placed = new OrderService().PlaceAsync(7, "rush", default).GetAwaiter().GetResult();
                    return $"{string.Join(",", Log.Calls)}|{placed.GetValueOrDefault(new Order(0, null))}";
                }
            }
            """;

        var run = GeneratorRun.Run(source, TestContext.Current.CancellationToken);

        run.Problems.Should().BeEmpty();
        run.Call("Probe", "Run").Should().Be("OrderService.PlaceAsync,body,OrderService.PlaceAsync:exit|Order { Id = 7, Note = rush }");
    }

    [Fact]
    public void GeneratedAsyncText_IsPinned()
    {
        const string source = Wrapper + """

            namespace Shop;

            public partial class OrderService
            {
                [WrapWith(typeof(Log))]
                public partial Task<int> CountAsync(string? filter);

                private Task<int> CountCoreAsync(string? filter) => Task.FromResult(1);
            }
            """;

        var run = GeneratorRun.Run(source, TestContext.Current.CancellationToken);

        run.Generated.Should().ContainSingle().Which.ReplaceLineEndings("\n").Should().Be("""
            // <auto-generated/>
            #nullable enable

            namespace Shop
            {
                partial class OrderService
                {
                    public partial global::System.Threading.Tasks.Task<int> CountAsync(string? filter) =>
                        global::Log.InvokeAsync((this, filter), static __state => __state.Item1.CountCoreAsync(__state.Item2), "OrderService.CountAsync");
                }
            }

            """);
    }

    // A wrapper with Invoke but no InvokeAsync: the compiler's error in the generated file names InvokeAsync.
    [Fact]
    public void WrapperWithoutInvokeAsync_FailsInTheGeneratedFile_NamingInvokeAsync()
    {
        const string source = Wrapper + """

            public static class SyncOnly
            {
                public static TResult Invoke<TState, TResult>(TState state, Func<TState, TResult> next, string member) => next(state);
            }

            public partial class Svc
            {
                [WrapWith(typeof(SyncOnly))]
                public partial Task<int> CountAsync();

                private Task<int> CountCoreAsync() => Task.FromResult(1);
            }
            """;

        var run = GeneratorRun.Run(source, TestContext.Current.CancellationToken);

        var error = run.Problems.Should().ContainSingle().Subject;
        error.Id.Should().Be("CS0117");
        error.GetMessage().Should().Contain("'SyncOnly' does not contain a definition for 'InvokeAsync'");
    }

    [Fact]
    public void GeneratedText_IsPinned()
    {
        const string source = Wrapper + """

            namespace Shop;

            public sealed record Order(int Id);

            public partial class OrderService
            {
                [WrapWith(typeof(Log))]
                public partial Result<Order> Place(int id, string? note);

                private Result<Order> PlaceCore(int id, string? note) => new Order(id);
            }
            """;

        var run = GeneratorRun.Run(source, TestContext.Current.CancellationToken);

        run.Generated.Should().ContainSingle().Which.ReplaceLineEndings("\n").Should().Be("""
            // <auto-generated/>
            #nullable enable

            namespace Shop
            {
                partial class OrderService
                {
                    public partial global::StandSure.Functional.Result<global::Shop.Order> Place(int id, string? note) =>
                        global::Log.Invoke((this, id, note), static __state => __state.Item1.PlaceCore(__state.Item2, __state.Item3), "OrderService.Place");
                }
            }

            """);
    }

    [Theory]
    [InlineData("public int Place(int id) => id;")]
    [InlineData("[WrapWith(typeof(Log))] public partial int Place(int id); private int OtherCore(int id) => id;")]
    [InlineData("[WrapWith(typeof(Log))] public partial void Place(int id); private void PlaceCore(int id) { }")]
    [InlineData("[WrapWith(typeof(Log))] public partial int Place(ref int id); private int PlaceCore(ref int id) => id;")]
    [InlineData("[WrapWith(typeof(Log))] public partial int Place(System.Span<int> ids); private int PlaceCore(System.Span<int> ids) => 1;")]
    [InlineData("[WrapWith(typeof(Log))] public partial System.Threading.Tasks.Task PlaceAsync(int id); private System.Threading.Tasks.Task PlaceCoreAsync(int id) => System.Threading.Tasks.Task.CompletedTask;")]
    [InlineData("[WrapWith(typeof(Log))] public partial System.Threading.Tasks.ValueTask<int> PlaceAsync(int id); private System.Threading.Tasks.ValueTask<int> PlaceCoreAsync(int id) => new(id);")]
    public void IneligibleTargets_GenerateNothing(string members)
    {
        var source = Wrapper + $$"""

            public partial class Svc
            {
                {{members}}
            }
            """;

        var run = GeneratorRun.Run(source, TestContext.Current.CancellationToken);

        run.Generated.Should().BeEmpty();
    }

    [Fact]
    public void UnrelatedEdit_ReusesTheCachedOutput()
    {
        const string source = Wrapper + """

            public partial class Svc
            {
                [WrapWith(typeof(Log))]
                public partial int Count();

                private int CountCore() => 1;
            }
            """;
        var ct = TestContext.Current.CancellationToken;
        var compilation = GeneratorRun.Compile(source, ct);
        var first = GeneratorRun.Run(compilation, ct);

        var edited = compilation.AddSyntaxTrees(Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(
            "public static class Unrelated { public static int X => 1; }",
            (Microsoft.CodeAnalysis.CSharp.CSharpParseOptions)compilation.SyntaxTrees[0].Options,
            cancellationToken: ct));
        var second = first.Driver.RunGenerators(edited, ct).GetRunResult().Results.Single();

        var steps = second.TrackedSteps[WrapWithGenerator.TargetsStep].SelectMany(s => s.Outputs).Select(o => o.Reason).ToList();
        steps.Should().NotBeEmpty().And.OnlyContain(r => r == IncrementalStepRunReason.Cached || r == IncrementalStepRunReason.Unchanged);
    }
}
