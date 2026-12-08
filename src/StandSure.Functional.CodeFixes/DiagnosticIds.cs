namespace StandSure.Functional.CodeFixes;

/// <summary>
/// The ids and property keys this assembly shares with the analyzer assembly, which it does not reference. A test pins
/// each one to its source in the analyzer.
/// </summary>
internal static class DiagnosticIds
{
    /// <summary>SSF2001: a <c>try</c>/<c>catch</c> in a member that returns a <c>Result</c>.</summary>
    public const string TryCatchInResultMember = "SSF2001";

    /// <summary>SSF2002: a <c>throw</c> in a member that returns a <c>Result</c>.</summary>
    public const string ThrowInResultMember = "SSF2002";

    /// <summary>The SSF2002 property holding the <c>Error</c> factory name, such as <c>NotFound</c>.</summary>
    public const string ErrorKindProperty = "ErrorKind";
}
