namespace StandSure.Functional.Analyzers.Tests;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

/// <summary>
/// Compiles a snippet against the library in memory and runs one analyzer over it, the way the compiler does in a build.
/// References are the running runtime's assemblies plus StandSure.Functional, so nothing is downloaded. Pass
/// <c>configOptions</c> to stand in for <c>.editorconfig</c>.
/// </summary>
internal sealed record AnalyzerRun(
    IReadOnlyList<Diagnostic> AnalyzerDiagnostics,
    IReadOnlyList<Diagnostic> CompilerDiagnostics)
{
    public static async Task<AnalyzerRun> RunAsync(
        DiagnosticAnalyzer analyzer,
        string source,
        CancellationToken ct,
        AnalyzerConfigOptionsProvider? configOptions = null)
    {
        var tpa = (string)(AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? string.Empty);
        var references = tpa
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Append(typeof(Result<>).Assembly.Location)
            .Distinct(StringComparer.Ordinal)
            .Select(path => MetadataReference.CreateFromFile(path));

        var compilation = CSharpCompilation.Create(
            "Consumer",
            [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Preview), cancellationToken: ct)],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        // An exception inside the analyzer becomes AD0001 here, as it would in a consumer's build.
        var options = new CompilationWithAnalyzersOptions(
            configOptions is null ? new AnalyzerOptions([]) : new AnalyzerOptions([], configOptions),
            onAnalyzerException: null,
            concurrentAnalysis: false,
            logAnalyzerExecutionTime: false,
            reportSuppressedDiagnostics: false);
        var withAnalyzers = compilation.WithAnalyzers(ImmutableArray.Create(analyzer), options);
        var analyzerDiagnostics = await withAnalyzers.GetAllDiagnosticsAsync(ct).ConfigureAwait(false);

        return new AnalyzerRun(
            analyzerDiagnostics.Where(d => !d.Id.StartsWith("CS", StringComparison.Ordinal)).ToList(),
            compilation.GetDiagnostics(ct).ToList());
    }

    /// <summary>Line (1-based) of a diagnostic.</summary>
    public static int Line(Diagnostic diagnostic) => diagnostic.Location.GetLineSpan().StartLinePosition.Line + 1;

    /// <summary>The compiler diagnostic ids whose span overlaps the analyzer diagnostic's span (the companion check).</summary>
    public IReadOnlyList<string> CompilerIdsAt(Diagnostic at) =>
        this.CompilerDiagnostics
            .Where(d => d.Location.SourceSpan.IntersectsWith(at.Location.SourceSpan))
            .Select(d => d.Id)
            .ToList();
}
