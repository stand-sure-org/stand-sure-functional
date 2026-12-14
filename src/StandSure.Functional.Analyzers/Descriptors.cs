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

    /// <summary>SSF2001 (Info): <c>try</c>/<c>catch</c> inside a member that returns <c>Result&lt;T&gt;</c>.</summary>
    public static readonly DiagnosticDescriptor TryCatchInResultMember = new(
        id: "SSF2001",
        title: "Use Try instead of try/catch in a member that returns a Result",
        messageFormat: "{0} returns a Result; instead of try/catch, wrap the call in Try.Run (Try.RunAsync when awaiting) and turn the "
                       + "exception into an Error with MapError (MapErrorAsync on a task): MapError(error => error.Exception is SomeException x ? handled : error)",
        category: "StandSureFunctional.Suggestions",
        defaultSeverity: DiagnosticSeverity.Info,
        isEnabledByDefault: true,
        description: "A member that returns Result<T> reports failures as values. Try.Run catches the exception and returns it as a "
                     + "failure; MapError turns it into the Error you want. Cancellation still propagates.",
        helpLinkUri: HelpBase + "SSF2001.md");

    /// <summary>SSF2002 (Info): <c>throw</c> inside a member that returns <c>Result&lt;T&gt;</c>.</summary>
    public static readonly DiagnosticDescriptor ThrowInResultMember = new(
        id: "SSF2002",
        title: "Return an Error instead of throwing in a member that returns a Result",
        messageFormat: "{0} returns a Result; return a failure instead of throwing: return Error.{1}(\"code\", message)",
        category: "StandSureFunctional.Suggestions",
        defaultSeverity: DiagnosticSeverity.Info,
        isEnabledByDefault: true,
        description: "A member that returns Result<T> reports expected failures as values; an Error converts to the Result. Argument "
                     + "guards, cancellation and UnreachableException are not flagged.",
        helpLinkUri: HelpBase + "SSF2002.md");

    /// <summary>SSF3001 (Error): <c>[WrapWith]</c> without a matching <c>&lt;Name&gt;Core</c> body method.</summary>
    public static readonly DiagnosticDescriptor WrapWithMissingCore = new(
        id: "SSF3001",
        title: "[WrapWith] needs a body method named <Name>Core",
        messageFormat: "[WrapWith] on '{0}' needs its body in a method named '{1}' with the same parameters and return type",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "The generator writes the partial method's body as a call to the wrapper around <Name>Core (Core goes before a "
                     + "trailing Async). That method must have the same static-ness, type parameters, parameter types and return type.",
        helpLinkUri: HelpBase + "SSF3001.md");

    /// <summary>SSF3002 (Error): <c>[WrapWith]</c> on a shape the generator does not support.</summary>
    public static readonly DiagnosticDescriptor WrapWithUnsupported = new(
        id: "SSF3002",
        title: "[WrapWith] cannot wrap this method",
        messageFormat: "[WrapWith] cannot wrap '{0}': {1}",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "Supported: non-void methods (Task<T> through InvokeAsync) of partial classes and records, with parameters passed by value. Not supported: void, "
                     + "Task without a result, ValueTask, by-reference parameters or returns, ref structs, pointers, structs, extension methods.",
        helpLinkUri: HelpBase + "SSF3002.md");

    /// <summary>SSF3003 (Error): <c>[WrapWith]</c> on a method that is not a body-less partial declaration in partial types.</summary>
    public static readonly DiagnosticDescriptor WrapWithNotPartial = new(
        id: "SSF3003",
        title: "[WrapWith] needs a partial method declaration",
        messageFormat: "[WrapWith] on '{0}' needs a partial method declaration without a body, in partial types: {1}",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "The generator supplies the method's body, so the attributed method must be a partial declaration without one, "
                     + "with no implementation written by hand, and every containing type must be partial.",
        helpLinkUri: HelpBase + "SSF3003.md");

    /// <summary>SSF4001 (Info): a member whose cognitive complexity is over the configured limit (default 15).</summary>
    public static readonly DiagnosticDescriptor CognitiveComplexity = new(
        id: "SSF4001",
        title: "Member is too complex to fit in your head",
        messageFormat: "'{0}' has a cognitive complexity of {1}, over the limit of {2}; extract methods until each one fits in your head",
        category: "StandSureFunctional.Maintainability",
        defaultSeverity: DiagnosticSeverity.Info,
        isEnabledByDefault: true,
        description: "Cognitive complexity (after Sonar's measure) adds one for each break in straight-line reading (if, else, a loop, "
                     + "a switch, a catch, a ternary, a goto, a run of && or ||, a recursive call) and more for each level of nesting it "
                     + "sits in. Set the limit with dotnet_code_quality.SSF4001.max_cognitive_complexity in .editorconfig.",
        helpLinkUri: HelpBase + "SSF4001.md");
}
