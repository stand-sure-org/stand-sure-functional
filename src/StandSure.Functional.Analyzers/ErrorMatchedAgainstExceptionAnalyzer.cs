namespace StandSure.Functional.Analyzers;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

/// <summary>
/// SSF1001: explains CS8121 / CS0184 when an <c>Error</c> is matched against an exception type. The compiler always
/// reports one of those there, because <c>Error</c> is a sealed class unrelated to <see cref="System.Exception"/>.
/// One diagnostic per whole pattern, whose fix keeps the pattern's logic (<c>not</c>, <c>or</c>, designations) and fits
/// where it stands: <c>error.Exception is ...</c> in an <c>is</c>, <c>{ Exception: ... }</c> in a switch arm or <c>case</c>.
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

        context.RegisterSyntaxNodeAction(
            c => Analyze(c, types),
            SyntaxKind.IsExpression,
            SyntaxKind.IsPatternExpression,
            SyntaxKind.SwitchExpressionArm,
            SyntaxKind.CasePatternSwitchLabel,
            SyntaxKind.CaseSwitchLabel);
    }

    private static void Analyze(SyntaxNodeAnalysisContext context, Types types)
    {
        var match = Describe(context.Node);

        if (match is null)
        {
            return;
        }

        var inputType = context.SemanticModel.GetTypeInfo(match.Input, context.CancellationToken).Type;

        if (!IsError(inputType, types) || !NamesExceptionType(match.Tested, context, types))
        {
            return;
        }

        var input = match.Input.ToString();

        // In an `is`, the fix reads a member of the input: parenthesize anything that is not a primary expression
        // (`(Error)o`, `await t`), and use `?.` when the input may be null, as the original test was null-safe.
        var receiver = NeedsParentheses(match.Input) ? $"({input})" : input;
        var mayBeNull = context.SemanticModel.GetTypeInfo(match.Input, context.CancellationToken).Nullability.FlowState == NullableFlowState.MaybeNull;
        var fix = match.Fix(receiver + (mayBeNull ? "?" : string.Empty));

        // The fix and the span it replaces travel with the diagnostic, for tests and a future code fix.
        var properties = ImmutableDictionary.CreateRange(new[]
        {
            new KeyValuePair<string, string?>("Fix", fix),
            new KeyValuePair<string, string?>("FixStart", match.Replaced.SpanStart.ToString(CultureInfo.InvariantCulture)),
            new KeyValuePair<string, string?>("FixLength", match.Replaced.Span.Length.ToString(CultureInfo.InvariantCulture)),
        });

        context.ReportDiagnostic(Diagnostic.Create(
            Descriptors.ErrorMatchedAgainstException, match.Location, properties, input, fix));
    }

    private static bool NeedsParentheses(ExpressionSyntax input) => input is not (
        IdentifierNameSyntax or GenericNameSyntax or MemberAccessExpressionSyntax or InvocationExpressionSyntax
        or ElementAccessExpressionSyntax or ParenthesizedExpressionSyntax or ConditionalAccessExpressionSyntax
        or ThisExpressionSyntax or PostfixUnaryExpressionSyntax);

    /// <summary>The matched value, the tested pattern or type, where to report, and the fix for that position.</summary>
    private static Match? Describe(SyntaxNode node)
    {
        switch (node)
        {
            // error is DuplicateContactException (a type test, CS0184)
            case BinaryExpressionSyntax { Left: { } left, Right: { } right }:
                return new Match(left, right, node.GetLocation(), node, receiver => $"{receiver}.Exception is {right}");

            // error is DuplicateContactException ex
            case IsPatternExpressionSyntax { Expression: { } expression, Pattern: { } pattern }:
                return new Match(expression, pattern, pattern.GetLocation(), node, receiver => $"{receiver}.Exception is {pattern}");

            // error switch { IOException x => ... }
            case SwitchExpressionArmSyntax { Pattern: { } pattern, Parent: SwitchExpressionSyntax { GoverningExpression: { } governing } }:
                return new Match(governing, pattern, pattern.GetLocation(), pattern, _ => $"{{ Exception: {pattern} }}");

            // case IOException x:
            case CasePatternSwitchLabelSyntax { Pattern: { } pattern, Parent: SwitchSectionSyntax { Parent: SwitchStatementSyntax switchStatement } }:
                return new Match(switchStatement.Expression, pattern, pattern.GetLocation(), pattern, _ => $"{{ Exception: {pattern} }}");

            // case IOException:  (a classic label naming a type)
            case CaseSwitchLabelSyntax { Value: { } value, Parent: SwitchSectionSyntax { Parent: SwitchStatementSyntax switchStatement } }:
                return new Match(switchStatement.Expression, value, value.GetLocation(), value, _ => $"{{ Exception: {value} }}");

            default:
                return null;
        }
    }

    /// <summary>
    /// True when the pattern names a type derived from <see cref="System.Exception"/> through and/or/not/parentheses, not
    /// inside property or positional subpatterns, whose input is a member rather than the <c>Error</c>.
    /// </summary>
    private static bool NamesExceptionType(SyntaxNode tested, SyntaxNodeAnalysisContext context, Types types) => tested switch
    {
        BinaryPatternSyntax binary => NamesExceptionType(binary.Left, context, types) || NamesExceptionType(binary.Right, context, types),
        UnaryPatternSyntax unary => NamesExceptionType(unary.Pattern, context, types),
        ParenthesizedPatternSyntax parenthesized => NamesExceptionType(parenthesized.Pattern, context, types),
        DeclarationPatternSyntax declaration => IsExceptionType(declaration.Type, context, types),
        TypePatternSyntax type => IsExceptionType(type.Type, context, types),
        RecursivePatternSyntax { Type: { } recursiveType } => IsExceptionType(recursiveType, context, types),

        // `case IOException:` and `x is IOException` reach here as an expression naming a type.
        ConstantPatternSyntax constant => IsExceptionType(constant.Expression, context, types),
        ExpressionSyntax expression => IsExceptionType(expression, context, types),
        _ => false,
    };

    private static bool IsExceptionType(SyntaxNode node, SyntaxNodeAnalysisContext context, Types types)
    {
        // Only a name that binds to a type: `error is someConstant` is not a type test.
        if (context.SemanticModel.GetSymbolInfo(node, context.CancellationToken).Symbol is not ITypeSymbol type)
        {
            return false;
        }

        for (var current = type; current is not null && current.TypeKind != TypeKind.Error; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current, types.Exception))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsError(ITypeSymbol? type, Types types) =>
        type is not null && SymbolEqualityComparer.Default.Equals(type.WithNullableAnnotation(NullableAnnotation.NotAnnotated), types.Error);

    /// <summary>
    /// A match on a value: its input, the pattern or type tested, where to report, the node the fix replaces, and the fix
    /// built from the receiver text (the input, parenthesized and with <c>?</c> as needed; arms and labels ignore it).
    /// </summary>
    private sealed class Match(ExpressionSyntax input, SyntaxNode tested, Location location, SyntaxNode replaced, Func<string, string> fix)
    {
        public SyntaxNode Replaced { get; } = replaced;

        public ExpressionSyntax Input { get; } = input;

        public SyntaxNode Tested { get; } = tested;

        public Location Location { get; } = location;

        public Func<string, string> Fix { get; } = fix;
    }

    /// <summary>The library and BCL types the rule compares against, resolved once per compilation.</summary>
    private sealed class Types(INamedTypeSymbol error, INamedTypeSymbol exception)
    {
        public INamedTypeSymbol Error { get; } = error;

        public INamedTypeSymbol Exception { get; } = exception;
    }
}
