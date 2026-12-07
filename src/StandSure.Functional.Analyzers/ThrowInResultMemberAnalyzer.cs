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
    private static readonly string[] Skipped =
    [
        "System.ArgumentException",
        "System.OperationCanceledException",
        "System.Diagnostics.UnreachableException",
    ];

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
        var result = context.Compilation.GetTypeByMetadataName("StandSure.Functional.Result`1");

        if (result is null)
        {
            return;
        }

        context.RegisterSyntaxNodeAction(c => Analyze(c, result), SyntaxKind.ThrowStatement, SyntaxKind.ThrowExpression);
    }

    private static void Analyze(SyntaxNodeAnalysisContext context, INamedTypeSymbol result)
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

        if (function is null || InsideCatch(context.Node, function))
        {
            return;
        }

        var type = context.SemanticModel.GetTypeInfo(operand, context.CancellationToken).Type;

        if (!ResultMembers.DerivesFrom(type, "System.Exception"))
        {
            return;
        }

        foreach (var skipped in Skipped)
        {
            if (ResultMembers.DerivesFrom(type, skipped))
            {
                return;
            }
        }

        var name = ResultMembers.ResultReturningName(function, context.SemanticModel, result, context.CancellationToken);

        if (name is null)
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(Descriptors.ThrowInResultMember, context.Node.GetLocation(), name, Kind(type)));
    }

    private static bool InsideCatch(SyntaxNode node, SyntaxNode function)
    {
        for (var current = node.Parent; current is not null && current != function; current = current.Parent)
        {
            if (current is CatchClauseSyntax)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The <c>Error</c> factory that fits the exception's meaning; <c>Unexpected</c> when nothing does.</summary>
    private static string Kind(ITypeSymbol? type)
    {
        if (ResultMembers.DerivesFrom(type, "System.Collections.Generic.KeyNotFoundException")
            || ResultMembers.DerivesFrom(type, "System.IO.FileNotFoundException")
            || ResultMembers.DerivesFrom(type, "System.IO.DirectoryNotFoundException"))
        {
            return "NotFound";
        }

        if (ResultMembers.DerivesFrom(type, "System.UnauthorizedAccessException"))
        {
            return "Forbidden";
        }

        if (ResultMembers.DerivesFrom(type, "System.TimeoutException"))
        {
            return "Unavailable";
        }

        for (var current = type; current is not null; current = current.BaseType)
        {
            if (current.Name is "FormatException" or "ValidationException")
            {
                return "Validation";
            }
        }

        return "Unexpected";
    }
}
