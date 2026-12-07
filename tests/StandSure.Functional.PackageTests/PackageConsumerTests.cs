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
}
