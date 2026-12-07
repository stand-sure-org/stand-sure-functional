namespace StandSure.Functional.Analyzers;

using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

/// <summary>
/// SSF1001: explains CS8121 / CS0184 when an <c>Error</c> is matched against an exception type
/// (<c>error is DuplicateContactException ex</c>, a switch arm or a <c>case</c> label). The compiler always reports
/// one of those there, because <c>Error</c> is a sealed class unrelated to <see cref="System.Exception"/>.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
internal sealed class ErrorMatchedAgainstExceptionAnalyzer : DiagnosticAnalyzer
{
    private const string ErrorMetadataName = "StandSure.Functional.Error";

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Descriptors.ErrorMatchedAgainstException);

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(Start);
    }

    private static void Start(CompilationStartAnalysisContext context)
    {
        var error = context.Compilation.GetTypeByMetadataName(ErrorMetadataName);
        var exception = context.Compilation.GetTypeByMetadataName("System.Exception");

        if (error is null || exception is null)
        {
            return;
        }

        var types = new Types(error, exception);

        context.RegisterSyntaxNodeAction(c => AnalyzeIsExpression(c, types), SyntaxKind.IsExpression);
        context.RegisterSyntaxNodeAction(c => AnalyzeCaseLabel(c, types), SyntaxKind.CaseSwitchLabel);
        context.RegisterSyntaxNodeAction(
            c => AnalyzePattern(c, types),
            SyntaxKind.DeclarationPattern,
            SyntaxKind.TypePattern,
            SyntaxKind.RecursivePattern,
            SyntaxKind.ConstantPattern);
    }

    /// <summary><c>error is DuplicateContactException</c> (a type test, CS0184).</summary>
    private static void AnalyzeIsExpression(SyntaxNodeAnalysisContext context, Types types)
    {
        if (context.Node is not BinaryExpressionSyntax { Left: { } left, Right: { } right } node)
        {
            return;
        }

        var input = context.SemanticModel.GetTypeInfo(left, context.CancellationToken).Type;
        var tested = context.SemanticModel.GetTypeInfo(right, context.CancellationToken).Type;

        if (!IsError(input, types) || !IsException(tested, types))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            Descriptors.ErrorMatchedAgainstException, node.GetLocation(), left.ToString(), right.ToString()));
    }

    /// <summary><c>case IOException:</c> in a switch on an <c>Error</c>: a type named in a classic case label.</summary>
    private static void AnalyzeCaseLabel(SyntaxNodeAnalysisContext context, Types types)
    {
        if (context.Node is not CaseSwitchLabelSyntax { Value: { } value, Parent: SwitchSectionSyntax { Parent: SwitchStatementSyntax switchStatement } })
        {
            return;
        }

        var tested = context.SemanticModel.GetTypeInfo(value, context.CancellationToken).Type;
        var input = context.SemanticModel.GetTypeInfo(switchStatement.Expression, context.CancellationToken).Type;

        if (!IsError(input, types) || !IsException(tested, types))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            Descriptors.ErrorMatchedAgainstException, value.GetLocation(), switchStatement.Expression.ToString(), value.ToString()));
    }

    /// <summary>A pattern on an <c>Error</c> naming an exception type (CS8121).</summary>
    private static void AnalyzePattern(SyntaxNodeAnalysisContext context, Types types)
    {
        var pattern = (PatternSyntax)context.Node;
        var typeSyntax = TypeOf(pattern);

        if (typeSyntax is null)
        {
            return;
        }

        var tested = context.SemanticModel.GetTypeInfo(typeSyntax, context.CancellationToken).Type;

        if (!IsException(tested, types))
        {
            return;
        }

        // Only a pattern applied to the matched value itself (through and/or/not/parentheses), not one nested in a
        // property or positional subpattern, whose input is a member.
        var governing = GoverningExpression(pattern);

        if (governing is null)
        {
            return;
        }

        var input = context.SemanticModel.GetTypeInfo(governing, context.CancellationToken).Type;

        if (!IsError(input, types))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            Descriptors.ErrorMatchedAgainstException, pattern.GetLocation(), governing.ToString(), pattern.ToString()));
    }

    private static SyntaxNode? TypeOf(PatternSyntax pattern) => pattern switch
    {
        DeclarationPatternSyntax declaration => declaration.Type,
        TypePatternSyntax type => type.Type,
        RecursivePatternSyntax recursive => recursive.Type,

        // `case IOException:` parses as a constant pattern whose expression names a type.
        ConstantPatternSyntax constant => constant.Expression,
        _ => null,
    };

    private static ExpressionSyntax? GoverningExpression(PatternSyntax pattern)
    {
        SyntaxNode node = pattern;

        while (node.Parent is BinaryPatternSyntax or UnaryPatternSyntax or ParenthesizedPatternSyntax)
        {
            node = node.Parent;
        }

        return node.Parent switch
        {
            IsPatternExpressionSyntax isPattern => isPattern.Expression,
            SwitchExpressionArmSyntax { Parent: SwitchExpressionSyntax switchExpression } => switchExpression.GoverningExpression,
            CasePatternSwitchLabelSyntax { Parent: SwitchSectionSyntax { Parent: SwitchStatementSyntax switchStatement } } => switchStatement.Expression,
            _ => null,
        };
    }

    private static bool IsError(ITypeSymbol? type, Types types) =>
        type is not null && SymbolEqualityComparer.Default.Equals(type.WithNullableAnnotation(NullableAnnotation.NotAnnotated), types.Error);

    private static bool IsException(ITypeSymbol? type, Types types)
    {
        for (var current = type; current is not null && current.TypeKind != TypeKind.Error; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current, types.Exception))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The library and BCL types the rule compares against, resolved once per compilation.</summary>
    private sealed class Types(INamedTypeSymbol error, INamedTypeSymbol exception)
    {
        public INamedTypeSymbol Error { get; } = error;

        public INamedTypeSymbol Exception { get; } = exception;
    }
}
