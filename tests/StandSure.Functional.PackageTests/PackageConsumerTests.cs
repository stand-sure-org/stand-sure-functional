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

    // An agent reads only build output: the SSF1001 hint must appear next to the compiler's warning in a real consumer build.
    [Fact]
    public async Task Analyzer_ExplainsAnErrorMatchedAgainstAnException_InTheBuildOutput()
    {
        using var consumer = ConsumerProject.Create("""
            namespace Consumer;

            public static class Probe
            {
                public static bool IsIo(Error error) => error is System.IO.IOException;
            }
            """);

        var build = await consumer.BuildAsync(TestContext.Current.CancellationToken);

        build.Output.Should().Contain("CS0184").And.Contain("warning SSF1001")
            .And.Contain("use 'error.Exception is System.IO.IOException'");
    }
}
