namespace StandSure.Functional.Analyzers;

using System;

/// <summary>
/// Everything the <c>[WrapWith]</c> generator needs to write one file, already rendered to text: equatable by value, with
/// no symbols, syntax or locations, so an unrelated edit reuses the cached output.
/// </summary>
internal sealed class WrapTargetModel : IEquatable<WrapTargetModel>
{
    public WrapTargetModel(string hintName, string? containingNamespace, EquatableArray<string> typeHeaders, string signature, string body)
    {
        this.HintName = hintName;
        this.ContainingNamespace = containingNamespace;
        this.TypeHeaders = typeHeaders;
        this.Signature = signature;
        this.Body = body;
    }

    public string HintName { get; }

    /// <summary>Gets the namespace, or <see langword="null"/> for the global namespace.</summary>
    public string? ContainingNamespace { get; }

    /// <summary>Gets the containing type declarations, outermost first (<c>partial class OrderService</c>).</summary>
    public EquatableArray<string> TypeHeaders { get; }

    public string Signature { get; }

    public string Body { get; }

    public bool Equals(WrapTargetModel? other) =>
        other is not null
        && this.HintName == other.HintName
        && this.ContainingNamespace == other.ContainingNamespace
        && this.TypeHeaders.Equals(other.TypeHeaders)
        && this.Signature == other.Signature
        && this.Body == other.Body;

    public override bool Equals(object? obj) => this.Equals(obj as WrapTargetModel);

    public override int GetHashCode() =>
        unchecked((((this.HintName.GetHashCode() * 31) + this.TypeHeaders.GetHashCode()) * 31) + this.Signature.GetHashCode());
}
