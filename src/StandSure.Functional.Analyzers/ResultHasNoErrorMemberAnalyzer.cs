namespace StandSure.Functional.Analyzers;

using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

/// <summary>
/// SSF1002: explains CS1061 when code reads <c>result.Error</c> (or <c>result.Failure</c>) on a <c>Result&lt;T&gt;</c>, which has
/// no such member by design. Fires only when the member does not bind, so a consumer's own extension named
/// <c>Error</c> is left alone.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
internal sealed class ResultHasNoErrorMemberAnalyzer : DiagnosticAnalyzer
{
    private const string ResultMetadataName = "StandSure.Functional.Result`1";

    /// <summary>The names models reach for when they want the failure.</summary>
    private static readonly ImmutableHashSet<string> GuessedNames = ImmutableHashSet.Create("Error", "Failure");

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Descriptors.ResultHasNoErrorMember);

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(Start);
    }

    private static void Start(CompilationStartAnalysisContext context)
    {
        var result = context.Compilation.GetTypeByMetadataName(ResultMetadataName);

        if (result is null)
        {
            return;
        }

        context.RegisterSyntaxNodeAction(c => Analyze(c, result), SyntaxKind.SimpleMemberAccessExpression);
    }

    private static void Analyze(SyntaxNodeAnalysisContext context, INamedTypeSymbol result)
    {
        if (context.Node is not MemberAccessExpressionSyntax { Expression: { } receiver, Name: { } name } node
            || !GuessedNames.Contains(name.Identifier.ValueText))
        {
            return;
        }

        // `Result<int>.Failure(e)` names the type, not a value: that is a static-factory guess (CS0117), and the
        // instance hint would not compile there.
        if (context.SemanticModel.GetSymbolInfo(receiver, context.CancellationToken).Symbol is ITypeSymbol)
        {
            return;
        }

        var receiverType = context.SemanticModel.GetTypeInfo(receiver, context.CancellationToken).Type;

        if (receiverType is null || !SymbolEqualityComparer.Default.Equals(receiverType.OriginalDefinition, result))
        {
            return;
        }

        // Only an unbound member is CS1061; anything that binds (a consumer extension) is the consumer's own API.
        var symbol = context.SemanticModel.GetSymbolInfo(node, context.CancellationToken);

        if (symbol.Symbol is not null || !symbol.CandidateSymbols.IsEmpty)
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            Descriptors.ResultHasNoErrorMember, name.GetLocation(), name.Identifier.ValueText, receiver.ToString()));
    }
}
