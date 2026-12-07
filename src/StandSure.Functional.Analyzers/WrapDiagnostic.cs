namespace StandSure.Functional.Analyzers;

using System;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

/// <summary>
/// An SSF3xxx diagnostic the generator reports, stored as plain values (no <see cref="Location"/>) so the model stays
/// equatable. Reported by the generator, not an analyzer: CS8795 is a declaration error, and the compiler runs no
/// analyzers once declarations have errors, so an analyzer's explanation would never reach the build output.
/// </summary>
internal sealed class WrapDiagnostic : IEquatable<WrapDiagnostic>
{
    public WrapDiagnostic(string id, string filePath, TextSpan span, LinePositionSpan lines, string member, string detail)
    {
        this.Id = id;
        this.FilePath = filePath;
        this.Span = span;
        this.Lines = lines;
        this.Member = member;
        this.Detail = detail;
    }

    public string Id { get; }

    public string FilePath { get; }

    public TextSpan Span { get; }

    public LinePositionSpan Lines { get; }

    public string Member { get; }

    public string Detail { get; }

    public Diagnostic ToDiagnostic()
    {
        var descriptor = this.Id switch
        {
            "SSF3001" => Descriptors.WrapWithMissingCore,
            "SSF3002" => Descriptors.WrapWithUnsupported,
            _ => Descriptors.WrapWithNotPartial,
        };

        return Diagnostic.Create(descriptor, Location.Create(this.FilePath, this.Span, this.Lines), this.Member, this.Detail);
    }

    public bool Equals(WrapDiagnostic? other) =>
        other is not null && this.Id == other.Id && this.FilePath == other.FilePath && this.Span == other.Span
        && this.Lines == other.Lines && this.Member == other.Member && this.Detail == other.Detail;

    public override bool Equals(object? obj) => this.Equals(obj as WrapDiagnostic);

    public override int GetHashCode() => unchecked((((this.Id.GetHashCode() * 31) + this.FilePath.GetHashCode()) * 31) + this.Span.GetHashCode());
}
