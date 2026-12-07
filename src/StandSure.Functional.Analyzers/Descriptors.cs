namespace StandSure.Functional.Analyzers;

using Microsoft.CodeAnalysis;

/// <summary>The SSF1xxx rules. Each explains a diagnostic the compiler already reports at the same site.</summary>
internal static class Descriptors
{
    private const string HelpBase = "https://github.com/stand-sure-org/stand-sure-functional/blob/main/docs/diagnostics/";

    /// <summary>SSF1001: an <c>Error</c> matched against an exception type (companion to CS8121 / CS0184).</summary>
    public static readonly DiagnosticDescriptor ErrorMatchedAgainstException = new(
        id: "SSF1001",
        title: "An Error is not an exception",
        messageFormat: "'{0}' is an Error, not an exception; the caught exception is '{0}.Exception': use '{1}'",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Error is a value, not an exception type, so a type check or pattern against an exception type never matches. "
                     + "The exception a failure was built from is Error.Exception.",
        helpLinkUri: HelpBase + "SSF1001.md");

    /// <summary>SSF1002: <c>result.Error</c> on a <c>Result&lt;T&gt;</c>, which has no such member (companion to CS1061).</summary>
    public static readonly DiagnosticDescriptor ResultHasNoErrorMember = new(
        id: "SSF1002",
        title: "Result<T> has no Error member",
        messageFormat: "Result<T> has no '{0}' member; read the failure with '{1}.TryGetValue(out Error? error)' (true when it failed), "
                       + "'var (value, error) = {1}' or '{1}.Match(onFailure: error => ..., onSuccess: value => ...)'",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Result<T> has no throwing Error or Value accessor by design. Read a failure with TryGetValue(out Error?), "
                     + "Deconstruct or Match.",
        helpLinkUri: HelpBase + "SSF1002.md");
}
