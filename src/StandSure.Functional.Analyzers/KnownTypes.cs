namespace StandSure.Functional.Analyzers;

using Microsoft.CodeAnalysis;

/// <summary>The library and BCL types the SSF2xxx rules compare against, resolved once per compilation.</summary>
internal sealed class KnownTypes
{
    private KnownTypes(Compilation compilation, INamedTypeSymbol result)
    {
        this.Result = result;
        this.Task = compilation.GetTypeByMetadataName("System.Threading.Tasks.Task`1");
        this.ValueTask = compilation.GetTypeByMetadataName("System.Threading.Tasks.ValueTask`1");
        this.Exception = compilation.GetTypeByMetadataName("System.Exception");
        this.ArgumentException = compilation.GetTypeByMetadataName("System.ArgumentException");
        this.OperationCanceledException = compilation.GetTypeByMetadataName("System.OperationCanceledException");
        this.UnreachableException = compilation.GetTypeByMetadataName("System.Diagnostics.UnreachableException");
        this.KeyNotFoundException = compilation.GetTypeByMetadataName("System.Collections.Generic.KeyNotFoundException");
        this.FileNotFoundException = compilation.GetTypeByMetadataName("System.IO.FileNotFoundException");
        this.DirectoryNotFoundException = compilation.GetTypeByMetadataName("System.IO.DirectoryNotFoundException");
        this.UnauthorizedAccessException = compilation.GetTypeByMetadataName("System.UnauthorizedAccessException");
        this.TimeoutException = compilation.GetTypeByMetadataName("System.TimeoutException");
        this.FormatException = compilation.GetTypeByMetadataName("System.FormatException");
    }

    public INamedTypeSymbol Result { get; }

    public INamedTypeSymbol? Task { get; }

    public INamedTypeSymbol? ValueTask { get; }

    public INamedTypeSymbol? Exception { get; }

    public INamedTypeSymbol? ArgumentException { get; }

    public INamedTypeSymbol? OperationCanceledException { get; }

    public INamedTypeSymbol? UnreachableException { get; }

    public INamedTypeSymbol? KeyNotFoundException { get; }

    public INamedTypeSymbol? FileNotFoundException { get; }

    public INamedTypeSymbol? DirectoryNotFoundException { get; }

    public INamedTypeSymbol? UnauthorizedAccessException { get; }

    public INamedTypeSymbol? TimeoutException { get; }

    public INamedTypeSymbol? FormatException { get; }

    /// <summary>The types for <paramref name="compilation"/>, or <see langword="null"/> when it does not reference the library.</summary>
    public static KnownTypes? Create(Compilation compilation)
    {
        var result = compilation.GetTypeByMetadataName("StandSure.Functional.Result`1");
        return result is null ? null : new KnownTypes(compilation, result);
    }
}
