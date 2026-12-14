namespace StandSure.Functional.PackageTests;

using System;
using System.IO;
using System.Threading.Tasks;

using AwesomeAssertions;

using Xunit;
using Xunit.OpenCategories.V3;

[Category(nameof(PackageConsumerTests))]
public sealed class PackageConsumerTests
{
    // No using directive on purpose: the package's buildTransitive props must supply StandSure.Functional.
    private const string ConsumerSource = """
        namespace Consumer;

        public static class Parser
        {
            public static Result<int> Length(string text)
            {
                if (text.Length == 0)
                {
                    return Error.Validation("text.empty", "Text is empty.");
                }

                return text.Length;
            }

            public static Option<int> Maybe(int value) => Option.Some(value);
        }
        """;

    [Fact]
    public async Task GlobalUsing_ResultAvailableWithoutUsingDirective()
    {
        using var consumer = ConsumerProject.Create(ConsumerSource);

        var build = await consumer.BuildAsync(TestContext.Current.CancellationToken);

        build.ExitCode.Should().Be(0, "a file with no using directive should compile against the package. Build output:\n{0}", build.Output);
    }

    // An agent reads only build output: the SSF1001 hint must appear next to the compiler's diagnostic in a real consumer
    // build, both when the build succeeds with a warning (CS0184) and when it fails (CS8121, the common harness failure).
    [Theory]
    [InlineData("error is System.IO.IOException", "CS0184", "use 'error.Exception is System.IO.IOException'")]
    [InlineData("error is System.IO.IOException io && io.Message.Length > 0", "CS8121", "use 'error.Exception is System.IO.IOException io'")]
    public async Task Analyzer_ExplainsAnErrorMatchedAgainstAnException_InTheBuildOutput(string expression, string compilerId, string fix)
    {
        using var consumer = ConsumerProject.Create($$"""
            namespace Consumer;

            public static class Probe
            {
                public static bool IsIo(Error error) => {{expression}};
            }
            """);

        var build = await consumer.BuildAsync(TestContext.Current.CancellationToken);

        build.Output.Should().Contain(compilerId).And.Contain("warning SSF1001").And.Contain(fix);
    }

    [Fact]
    public async Task Analyzer_ExplainsResultErrorMember_InTheBuildOutput()
    {
        using var consumer = ConsumerProject.Create("""
            namespace Consumer;

            public static class Probe
            {
                public static Error? Failure(Result<int> result) => result.Error;
            }
            """);

        var build = await consumer.BuildAsync(TestContext.Current.CancellationToken);

        build.Output.Should().Contain("CS1061").And.Contain("warning SSF1002").And.Contain("result.TryGetValue(out Error? error)");
    }

    // SSF2xxx fires on code that builds, so it is Info: never in the build output, never an error under warnings-as-errors.
    // A consumer can raise it to a warning in .editorconfig (to show it to an agent, say).
    // "bulk" is a consumer who turns up every CA rule (AnalysisMode=All, plus the shared Design, Usage and Maintainability
    // categories): that must not reach SSF2xxx or SSF4001, which have categories of their own. SSF4001's limit is 0 in every
    // mode, so both members (a catch, a ternary) are over it.
    [Theory]
    [InlineData("default")]
    [InlineData("bulk")]
    [InlineData("raised")]
    public async Task Suggestions_StayOutOfTheBuild_UnlessRaised(string mode)
    {
        using var consumer = ConsumerProject.Create("""
            namespace Consumer;

            public static class Probe
            {
                public static Result<int> Load(System.Func<int> read)
                {
                    try
                    {
                        return read();
                    }
                    catch (System.IO.IOException e)
                    {
                        return Error.FromException(e);
                    }
                }

                public static Result<int> Find(int id) => id > 0 ? id : throw new System.Collections.Generic.KeyNotFoundException();
            }
            """);
        var analysisMode = mode == "bulk" ? "<AnalysisMode>All</AnalysisMode>" : string.Empty;
        File.WriteAllText(Path.Combine(consumer.Directory, "Directory.Build.props"),
            $"<Project><PropertyGroup><TreatWarningsAsErrors>true</TreatWarningsAsErrors>{analysisMode}</PropertyGroup></Project>");

        var editorConfig = mode switch
        {
            "raised" => "dotnet_diagnostic.SSF2001.severity = warning\ndotnet_diagnostic.SSF2002.severity = warning\n"
                        + "dotnet_diagnostic.SSF4001.severity = warning\n",
            "bulk" => "dotnet_analyzer_diagnostic.category-Design.severity = warning\ndotnet_analyzer_diagnostic.category-Usage.severity = warning\n"
                      + "dotnet_analyzer_diagnostic.category-Maintainability.severity = warning\n",
            _ => string.Empty,
        };
        const string complexityLimit = "dotnet_code_quality.SSF4001.max_cognitive_complexity = 0\n";
        File.WriteAllText(Path.Combine(consumer.Directory, ".editorconfig"), "root = true\n[*.cs]\n" + complexityLimit + editorConfig);

        var build = await consumer.BuildAsync(TestContext.Current.CancellationToken);

        if (mode == "raised")
        {
            build.Output.Should().Contain("SSF2001").And.Contain("SSF2002").And.Contain("return Error.NotFound(")
                .And.Contain("'Load' has a cognitive complexity of 1, over the limit of 0");
        }
        else if (mode == "bulk")
        {
            // The bulk settings are live (CA rules fire on this code); SSF2xxx stays out.
            build.Output.Should().MatchRegex(@"(warning|error) CA\d{4}").And.NotContain("SSF2001").And.NotContain("SSF2002")
                .And.NotContain("SSF4001");
        }
        else
        {
            build.ExitCode.Should().Be(0, build.Output);
            build.Output.Should().NotContain("SSF2001").And.NotContain("SSF2002").And.NotContain("SSF4001");
        }
    }

    // The code fixes ship in their own dll beside the analyzer. dotnet format loads both from the package the way
    // the IDE does; the rewrite proves the shipped fix is found and runs.
    [Fact]
    public async Task CodeFix_FromThePackage_RewritesAThrow()
    {
        using var consumer = ConsumerProject.Create("""
            namespace Consumer;

            public static class Probe
            {
                public static Result<int> Find(int id) => id > 0 ? id : throw new System.Collections.Generic.KeyNotFoundException("No order.");
            }
            """);

        var format = await consumer.FormatAsync("SSF2002", TestContext.Current.CancellationToken);

        format.ExitCode.Should().Be(0, format.Output);
        consumer.Source().Should().Contain("""id > 0 ? id : Error.NotFound("find.not_found", "No order.");""", format.Output);

        var build = await consumer.BuildAsync(TestContext.Current.CancellationToken);
        build.ExitCode.Should().Be(0, build.Output);
    }

    // The SSF2001 fix, from the same shipped dll: the try/catch becomes Try.Run with MapError, and the consumer still
    // builds warning-free (the trailing ! included).
    [Fact]
    public async Task CodeFix_FromThePackage_RewritesATryCatch()
    {
        using var consumer = ConsumerProject.Create("""
            namespace Consumer;

            public static class Probe
            {
                public static Result<string> Read(string path)
                {
                    try
                    {
                        return System.IO.File.ReadAllText(path);
                    }
                    catch (System.IO.IOException ex)
                    {
                        return Error.Unavailable("read.io", ex.Message);
                    }
                }
            }
            """);

        var format = await consumer.FormatAsync("SSF2001", TestContext.Current.CancellationToken);

        format.ExitCode.Should().Be(0, format.Output);
        consumer.Source().Should().Contain(
            """return Try.Run(() => System.IO.File.ReadAllText(path)).MapError(error => error.Exception is System.IO.IOException ex ? Error.Unavailable("read.io", ex.Message) : error)!;""",
            format.Output);

        var build = await consumer.BuildAsync(TestContext.Current.CancellationToken);
        build.ExitCode.Should().Be(0, build.Output);
    }

    // [WrapWith] (plan step 5): the generator in the package writes the partial method's body, which calls the wrapper
    // around <Name>Core. Without the generator, Place has no implementation (CS8795). That the wrapper runs is checked
    // in-memory by WrapWithGeneratorTests; this checks the packed generator loads and its output builds warning-free.
    [Fact]
    public async Task WrapWith_GeneratesAWrapper_ThatBuildsWarningFree()
    {
        using var consumer = ConsumerProject.Create("""
            namespace Consumer;

            public static class Counting
            {
                public static int Calls;

                public static TResult Invoke<TState, TResult>(TState state, System.Func<TState, TResult> next, string member)
                {
                    Calls++;
                    return next(state);
                }

                public static async System.Threading.Tasks.Task<TResult> InvokeAsync<TState, TResult>(
                    TState state, System.Func<TState, System.Threading.Tasks.Task<TResult>> next, string member)
                {
                    Calls++;
                    return await next(state).ConfigureAwait(false);
                }
            }

            public sealed record Order(int Id);

            public partial class OrderService
            {
                [WrapWith(typeof(Counting))]
                public partial Result<Order> Place(int id, string? note);

                [WrapWith(typeof(Counting))]
                public partial System.Threading.Tasks.Task<Result<Order>> PlaceAsync(int id, System.Threading.CancellationToken ct);

                private Result<Order> PlaceCore(int id, string? note) => new Order(id);

                private async System.Threading.Tasks.Task<Result<Order>> PlaceCoreAsync(int id, System.Threading.CancellationToken ct)
                {
                    await System.Threading.Tasks.Task.Delay(1, ct).ConfigureAwait(false);
                    return new Order(id);
                }
            }
            """);
        File.WriteAllText(Path.Combine(consumer.Directory, "Directory.Build.props"),
            "<Project><PropertyGroup><TreatWarningsAsErrors>true</TreatWarningsAsErrors></PropertyGroup></Project>");

        var build = await consumer.BuildAsync(TestContext.Current.CancellationToken);

        build.ExitCode.Should().Be(0, build.Output);
    }

    // Misuse in a real build, where the generator has run: the analyzer names what to fix next to the compiler's CS8795.
    [Fact]
    public async Task WrapWith_WithoutCore_ExplainsWhatToWrite()
    {
        using var consumer = ConsumerProject.Create("""
            namespace Consumer;

            public static class Counting
            {
                public static TResult Invoke<TState, TResult>(TState state, System.Func<TState, TResult> next, string member) => next(state);
            }

            public partial class OrderService
            {
                [WrapWith(typeof(Counting))]
                public partial int Place(int id);
            }
            """);

        var build = await consumer.BuildAsync(TestContext.Current.CancellationToken);

        build.ExitCode.Should().NotBe(0);
        build.Output.Should().Contain("error SSF3001").And.Contain("'PlaceCore'").And.Contain("CS8795");
    }
}
