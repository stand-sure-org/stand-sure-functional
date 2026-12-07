namespace StandSure.Functional.Analyzers.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Threading;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

/// <summary>
/// Runs <see cref="WrapWithGenerator"/> over one source file, in memory, against the runtime's assemblies and the library
/// (no network). Keeps the output compilation so tests can check its diagnostics, read the generated text or run it.
/// </summary>
internal sealed class GeneratorRun
{
    private GeneratorRun(CSharpCompilation output, IReadOnlyList<string> generated, GeneratorDriver driver, IReadOnlyList<Diagnostic> driverDiagnostics)
    {
        this.Output = output;
        this.Generated = generated;
        this.Driver = driver;
        this.DriverDiagnostics = driverDiagnostics;
    }

    public CSharpCompilation Output { get; }

    public IReadOnlyList<string> Generated { get; }

    public GeneratorDriver Driver { get; }

    /// <summary>Gets what the driver reported: a generator exception arrives here (CS8784/CS8785), not in the output.</summary>
    public IReadOnlyList<Diagnostic> DriverDiagnostics { get; }

    /// <summary>
    /// Errors and warnings from the driver (a generator crash) and from the compilation after generation (the user's
    /// code plus the generated files).
    /// </summary>
    public IReadOnlyList<Diagnostic> Problems =>
        this.DriverDiagnostics.Concat(this.Output.GetDiagnostics()).Where(d => d.Severity >= DiagnosticSeverity.Warning).ToList();

    public static CSharpCompilation Compile(string source, CancellationToken ct)
    {
        var tpa = (string)(AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? string.Empty);
        var references = tpa
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Append(typeof(Result<>).Assembly.Location)
            .Distinct(StringComparer.Ordinal)
            .Select(path => MetadataReference.CreateFromFile(path));

        return CSharpCompilation.Create(
            "Consumer",
            [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Preview), "Consumer.cs", cancellationToken: ct)],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable, allowUnsafe: true));
    }

    public static GeneratorRun Run(string source, CancellationToken ct) => Run(Compile(source, ct), ct);

    public static GeneratorRun Run(CSharpCompilation compilation, CancellationToken ct)
    {
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new WrapWithGenerator().AsSourceGenerator()],
            parseOptions: (CSharpParseOptions)compilation.SyntaxTrees[0].Options,
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics, ct);
        var generated = output.SyntaxTrees.Skip(compilation.SyntaxTrees.Length).Select(t => t.GetText(ct).ToString()).ToList();
        var exception = driver.GetRunResult().Results.Single().Exception;

        if (exception is not null)
        {
            throw new InvalidOperationException("The generator threw.", exception);
        }

        return new GeneratorRun((CSharpCompilation)output, generated, driver, diagnostics);
    }

    /// <summary>Emits the output, loads it in a collectible context and calls a static method that takes no arguments.</summary>
    public object? Call(string typeName, string methodName)
    {
        using var stream = new MemoryStream();
        var emit = this.Output.Emit(stream);

        if (!emit.Success)
        {
            throw new InvalidOperationException(string.Join(Environment.NewLine, emit.Diagnostics));
        }

        stream.Position = 0;
        var context = new AssemblyLoadContext("generator-run", isCollectible: true);

        try
        {
            var assembly = context.LoadFromStream(stream);
            var method = assembly.GetType(typeName, throwOnError: true)!.GetMethod(methodName, BindingFlags.Public | BindingFlags.Static)!;
            return method.Invoke(null, null);
        }
        finally
        {
            context.Unload();
        }
    }
}
