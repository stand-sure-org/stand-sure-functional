namespace StandSure.Functional.Analyzers;

using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

/// <summary>
/// SSF2001 (Info): a <c>try</c>/<c>catch</c> inside a member that returns <c>Result&lt;T&gt;</c>. Fires on code that builds,
/// so it is a suggestion: <c>Try.Run</c> plus <c>MapError</c>. Catches of cancellation alone are left alone.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
internal sealed class TryCatchInResultMemberAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Descriptors.TryCatchInResultMember);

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

        context.RegisterSyntaxNodeAction(c => Analyze(c, types), SyntaxKind.TryStatement);
    }

    private static void Analyze(SyntaxNodeAnalysisContext context, KnownTypes types)
    {
        var node = (TryStatementSyntax)context.Node;

        if (!ResultMembers.HasNonCancellationCatch(node, context.SemanticModel, types, context.CancellationToken))
        {
            return;
        }

        var function = ResultMembers.EnclosingFunction(node);
        var name = function is null ? null : ResultMembers.ResultReturningName(function, context.SemanticModel, types, context.CancellationToken);

        if (name is null)
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(Descriptors.TryCatchInResultMember, node.TryKeyword.GetLocation(), name));
    }

}
