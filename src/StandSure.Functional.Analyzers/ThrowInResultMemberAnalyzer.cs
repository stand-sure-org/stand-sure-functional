namespace StandSure.Functional.Analyzers;

using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

/// <summary>
/// SSF2002 (Info): a <c>throw</c> inside a member that returns <c>Result&lt;T&gt;</c>; suggests returning an <c>Error</c>.
/// Left alone: argument guards (the <c>ArgumentException</c> family), cancellation, <c>UnreachableException</c>, a bare
/// rethrow, and throws inside a <c>catch</c> (SSF2001 already reports that <c>try</c>).
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
internal sealed class ThrowInResultMemberAnalyzer : DiagnosticAnalyzer
{
    /// <summary>
    /// The diagnostic property holding the <c>Error</c> factory name (<c>NotFound</c>), read by the code fix so the
    /// mapping lives in one place. The code-fix assembly repeats the key; a test pins the two together.
    /// </summary>
    public const string ErrorKindProperty = "ErrorKind";

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Descriptors.ThrowInResultMember);

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(Start);
    }

    private static void Start(CompilationStartAnalysisContext context)
    {
        var types = KnownTypes.Create(context.Compilation);

        if (types is null)
        {
            return;
        }

        context.RegisterSyntaxNodeAction(c => Analyze(c, types), SyntaxKind.ThrowStatement, SyntaxKind.ThrowExpression);
    }

    private static void Analyze(SyntaxNodeAnalysisContext context, KnownTypes types)
    {
        var operand = context.Node switch
        {
            ThrowStatementSyntax statement => statement.Expression,
            ThrowExpressionSyntax expression => expression.Expression,
            _ => null,
        };

        if (operand is null)
        {
            return;
        }

        var function = ResultMembers.EnclosingFunction(context.Node);

        if (function is null || InsideReportedCatch(context, function, types))
        {
            return;
        }

        var type = context.SemanticModel.GetTypeInfo(operand, context.CancellationToken).Type;

        if (!ResultMembers.DerivesFrom(type, types.Exception)
            || ResultMembers.DerivesFrom(type, types.ArgumentException)
            || ResultMembers.DerivesFrom(type, types.OperationCanceledException)
            || ResultMembers.DerivesFrom(type, types.UnreachableException))
        {
            return;
        }

        var name = ResultMembers.ResultReturningName(function, context.SemanticModel, types, context.CancellationToken);

        if (name is null)
        {
            return;
        }

        var kind = Kind(type, types);
        var properties = ImmutableDictionary<string, string?>.Empty.Add(ErrorKindProperty, kind);
        context.ReportDiagnostic(Diagnostic.Create(Descriptors.ThrowInResultMember, context.Node.GetLocation(), properties, name, kind));
    }

    /// <summary>
    /// True inside a <c>catch</c> of a <c>try</c> that SSF2001 reports (one with a catch not only for cancellation);
    /// one suggestion per site is enough. A throw in a cancellation-only catch is still SSF2002's.
    /// </summary>
    private static bool InsideReportedCatch(SyntaxNodeAnalysisContext context, SyntaxNode function, KnownTypes types)
    {
        for (var current = context.Node.Parent; current is not null && current != function; current = current.Parent)
        {
            if (current is CatchClauseSyntax { Parent: TryStatementSyntax statement }
                && ResultMembers.HasNonCancellationCatch(statement, context.SemanticModel, types, context.CancellationToken))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The <c>Error</c> factory that fits the exception's meaning; <c>Unexpected</c> when nothing does.</summary>
    private static string Kind(ITypeSymbol? type, KnownTypes types)
    {
        if (ResultMembers.DerivesFrom(type, types.KeyNotFoundException)
            || ResultMembers.DerivesFrom(type, types.FileNotFoundException)
            || ResultMembers.DerivesFrom(type, types.DirectoryNotFoundException))
        {
            return "NotFound";
        }

        if (ResultMembers.DerivesFrom(type, types.UnauthorizedAccessException))
        {
            return "Forbidden";
        }

        if (ResultMembers.DerivesFrom(type, types.TimeoutException))
        {
            return "Unavailable";
        }

        if (ResultMembers.DerivesFrom(type, types.FormatException))
        {
            return "Validation";
        }

        // ValidationException lives in more than one namespace (DataAnnotations, FluentValidation): match it by name.
        for (var current = type; current is not null; current = current.BaseType)
        {
            if (current.Name == "ValidationException")
            {
                return "Validation";
            }
        }

        return "Unexpected";
    }
}
