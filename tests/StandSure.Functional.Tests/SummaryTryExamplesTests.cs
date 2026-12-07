namespace StandSure.Functional.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using AwesomeAssertions;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

using Xunit;

/// <summary>
/// Pins the <c>Try</c> examples in docs/llm-api-summary.md: for a reference type <c>Try.Run</c> returns <c>Result&lt;T?&gt;</c>,
/// so the summary ends the chain with <c>!</c> (or binds a null check), and the examples compile without nullable warnings.
/// </summary>
public sealed class SummaryTryExamplesTests
{
    private const string Header = """
                                  using System;
                                  using System.Threading;
                                  using System.Threading.Tasks;
                                  using StandSure.Functional;
                                  public sealed record PrintJob(string Id);
                                  public sealed record Forecast(string City);
                                  public sealed class Printer { public PrintJob Print(string document) => new(document); }
                                  public sealed class Weather { public Task<Forecast?> FindAsync(string city, CancellationToken ct) => Task.FromResult<Forecast?>(null); }
                                  public static class Probe
                                  {
                                  """;

    [Fact]
    public void TryRun_OnAReferenceType_IsNullable_WithoutTheBang()
    {
        const string body = """
                            public static Result<PrintJob> Print(Printer printer, string document) => Try.Run(() => printer.Print(document));
                            """;

        Compile(body).Select(d => d.Id).Should().Contain("CS8619", "this is why the summary ends the chain with `!`");
    }

    [Theory]
    [InlineData("""
                public static Result<PrintJob> Print(Printer printer, string document)
                {
                    Result<PrintJob> job = Try.Run(() => printer.Print(document))   // Print never returns null: `!` drops the `?`
                        .MapError(e => e.Exception is TimeoutException ? Error.Unavailable("print.no_response", "The printer did not respond.")
                            : e.Wrap("print.failed", "Printing the document failed."))!;
                    return job;
                }
                """)]
    [InlineData("""
                public static Task<Result<Forecast>> ForecastAsync(Weather weather, string city, CancellationToken ct) =>
                    Try.RunAsync(token => weather.FindAsync(city, token), ct)   // Task<Result<Forecast?>>
                        .BindAsync(f => f is { } found ? Result.Success(found)
                            : Result.Failure<Forecast>(Error.NotFound("forecast.not_found", $"No forecast for {city}.")));
                """)]
    public void SummaryExample_CompilesWithoutNullableWarnings(string body)
    {
        Compile(body)
            .Where(d => d.Severity == DiagnosticSeverity.Error || d.Id.StartsWith("CS86", StringComparison.Ordinal))
            .Should().BeEmpty();
    }

    private static IReadOnlyList<Diagnostic> Compile(string body)
    {
        var tpa = (string)(AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? string.Empty);

        var references = tpa
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Append(typeof(Result<>).Assembly.Location)
            .Distinct(StringComparer.Ordinal)
            .Select(path => MetadataReference.CreateFromFile(path));

        var compilation = CSharpCompilation.Create(
            "SummaryTryProbe",
            [CSharpSyntaxTree.ParseText($"{Header}\n{body}\n}}", new CSharpParseOptions(LanguageVersion.Preview))],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        return compilation.GetDiagnostics();
    }
}
