namespace StandSure.Functional.Analyzers.Tests;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

/// <summary>
/// Runs an analyzer and its code fix over a snippet in an in-memory workspace, the way the IDE does: the analyzer's
/// diagnostics feed the fix, and a fix is applied through its code action's operations (so simplification and
/// formatting run). References are the running runtime's assemblies plus StandSure.Functional; nothing is downloaded.
/// </summary>
internal static class CodeFixRun
{
    /// <summary>The titles of the fixes offered for each diagnostic, in source order (an empty list when none).</summary>
    public static async Task<IReadOnlyList<IReadOnlyList<string>>> OfferedAsync(
        DiagnosticAnalyzer analyzer, CodeFixProvider fix, string source, CancellationToken ct)
    {
        var (document, diagnostics) = await AnalyzeAsync(analyzer, source, ct).ConfigureAwait(false);
        var offered = new List<IReadOnlyList<string>>();

        foreach (var diagnostic in diagnostics.Where(d => fix.FixableDiagnosticIds.Contains(d.Id)))
        {
            offered.Add((await ActionsAsync(fix, document, diagnostic, ct).ConfigureAwait(false)).Select(a => a.Title).ToList());
        }

        return offered;
    }

    /// <summary>The source after applying the first fix offered for the first fixable diagnostic.</summary>
    public static async Task<string> FixOneAsync(DiagnosticAnalyzer analyzer, CodeFixProvider fix, string source, CancellationToken ct)
    {
        var (document, diagnostics) = await AnalyzeAsync(analyzer, source, ct).ConfigureAwait(false);
        var diagnostic = diagnostics.First(d => fix.FixableDiagnosticIds.Contains(d.Id));
        var action = (await ActionsAsync(fix, document, diagnostic, ct).ConfigureAwait(false)).First();
        return await ApplyAsync(action, document, ct).ConfigureAwait(false);
    }

    /// <summary>The source after Fix All in the document for <paramref name="equivalenceKey"/>.</summary>
    public static async Task<string> FixAllAsync(
        DiagnosticAnalyzer analyzer, CodeFixProvider fix, string equivalenceKey, string source, CancellationToken ct)
    {
        var (document, diagnostics) = await AnalyzeAsync(analyzer, source, ct).ConfigureAwait(false);
        var fixable = diagnostics.Where(d => fix.FixableDiagnosticIds.Contains(d.Id)).ToImmutableArray();
        var context = new FixAllContext(
            document,
            fix,
            FixAllScope.Document,
            equivalenceKey,
            fix.FixableDiagnosticIds,
            new FixedDiagnostics(fixable),
            ct);
        var action = await fix.GetFixAllProvider()!.GetFixAsync(context).ConfigureAwait(false)
                     ?? throw new InvalidOperationException("Fix All produced no action.");
        return await ApplyAsync(action, document, ct).ConfigureAwait(false);
    }

    /// <summary>Compiler errors and warnings in <paramref name="source"/>, for checking that fixed code compiles cleanly.</summary>
    public static async Task<IReadOnlyList<string>> CompilerProblemsAsync(string source, CancellationToken ct)
    {
        var document = CreateDocument(source);
        var compilation = await document.Project.GetCompilationAsync(ct).ConfigureAwait(false)
                          ?? throw new InvalidOperationException("No compilation.");
        return compilation.GetDiagnostics(ct)
            .Where(d => d.Severity >= DiagnosticSeverity.Warning)
            .Select(d => d.ToString())
            .ToList();
    }

    private static async Task<(Document Document, ImmutableArray<Diagnostic> Diagnostics)> AnalyzeAsync(
        DiagnosticAnalyzer analyzer, string source, CancellationToken ct)
    {
        var document = CreateDocument(source);
        var compilation = await document.Project.GetCompilationAsync(ct).ConfigureAwait(false)
                          ?? throw new InvalidOperationException("No compilation.");
        var diagnostics = await compilation
            .WithAnalyzers(ImmutableArray.Create(analyzer))
            .GetAnalyzerDiagnosticsAsync(ct)
            .ConfigureAwait(false);
        var failures = diagnostics.Where(d => d.Id == "AD0001").ToList();

        if (failures.Count > 0)
        {
            throw new InvalidOperationException("The analyzer threw: " + failures[0].GetMessage(System.Globalization.CultureInfo.InvariantCulture));
        }

        return (document, diagnostics.OrderBy(d => d.Location.SourceSpan.Start).ToImmutableArray());
    }

    private static async Task<IReadOnlyList<CodeAction>> ActionsAsync(
        CodeFixProvider fix, Document document, Diagnostic diagnostic, CancellationToken ct)
    {
        var actions = new List<CodeAction>();
        var context = new CodeFixContext(document, diagnostic, (action, _) => actions.Add(action), ct);
        await fix.RegisterCodeFixesAsync(context).ConfigureAwait(false);
        return actions;
    }

    private static async Task<string> ApplyAsync(CodeAction action, Document document, CancellationToken ct)
    {
        var operations = await action.GetOperationsAsync(ct).ConfigureAwait(false);
        var solution = operations.OfType<ApplyChangesOperation>().Single().ChangedSolution;
        var text = await solution.GetDocument(document.Id)!.GetTextAsync(ct).ConfigureAwait(false);
        return text.ToString();
    }

    private static Document CreateDocument(string source)
    {
        var tpa = (string)(AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? string.Empty);
        var references = tpa
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Append(typeof(Result<>).Assembly.Location)
            .Distinct(StringComparer.Ordinal)
            .Select(path => MetadataReference.CreateFromFile(path));

        var workspace = new AdhocWorkspace();
        var project = workspace.CurrentSolution
            .AddProject("Consumer", "Consumer", LanguageNames.CSharp)
            .WithParseOptions(new CSharpParseOptions(LanguageVersion.Preview))
            .WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable))
            .AddMetadataReferences(references);
        return project.AddDocument("Consumer.cs", SourceText.From(source));
    }

    private sealed class FixedDiagnostics(ImmutableArray<Diagnostic> diagnostics) : FixAllContext.DiagnosticProvider
    {
        public override Task<IEnumerable<Diagnostic>> GetDocumentDiagnosticsAsync(Document document, CancellationToken cancellationToken) =>
            Task.FromResult<IEnumerable<Diagnostic>>(diagnostics);

        public override Task<IEnumerable<Diagnostic>> GetProjectDiagnosticsAsync(Project project, CancellationToken cancellationToken) =>
            Task.FromResult<IEnumerable<Diagnostic>>([]);

        public override Task<IEnumerable<Diagnostic>> GetAllDiagnosticsAsync(Project project, CancellationToken cancellationToken) =>
            Task.FromResult<IEnumerable<Diagnostic>>(diagnostics);
    }
}
