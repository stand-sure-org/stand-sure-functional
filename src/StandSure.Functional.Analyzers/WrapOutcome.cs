namespace StandSure.Functional.Analyzers;

using System;

/// <summary>What the generator does for one attributed method: write a file, or report why it cannot. Never both.</summary>
internal sealed class WrapOutcome : IEquatable<WrapOutcome>
{
    private WrapOutcome(WrapTargetModel? target, WrapDiagnostic? diagnostic)
    {
        this.Target = target;
        this.Diagnostic = diagnostic;
    }

    public WrapTargetModel? Target { get; }

    public WrapDiagnostic? Diagnostic { get; }

    public static WrapOutcome Generate(WrapTargetModel target) => new(target, null);

    public static WrapOutcome Report(WrapDiagnostic diagnostic) => new(null, diagnostic);

    public bool Equals(WrapOutcome? other) =>
        other is not null && Equals(this.Target, other.Target) && Equals(this.Diagnostic, other.Diagnostic);

    public override bool Equals(object? obj) => this.Equals(obj as WrapOutcome);

    public override int GetHashCode() => this.Target?.GetHashCode() ?? this.Diagnostic?.GetHashCode() ?? 0;
}
