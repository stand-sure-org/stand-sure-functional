namespace StandSure.Functional.CodeFixes;

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

/// <summary>
/// SSF2001 fix, for the narrow shape only: a <c>try</c> whose block is one <c>return expr;</c>, with no <c>finally</c>,
/// whose catches each <c>return</c> an <c>Error</c>, becomes <c>return Try.Run(() => expr).MapError(...);</c>. It changes
/// which exceptions escape (a typed catch let others through, which <c>Try</c> now captures; a catch-all caught
/// cancellation, which <c>Try</c> lets through), and the title says so. Synchronous members only.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(TryCatchInResultMemberCodeFix))]
[Shared]
internal sealed class TryCatchInResultMemberCodeFix : CodeFixProvider
{
    /// <summary>One key for every SSF2001 fix, so Fix All applies them together.</summary>
    public const string EquivalenceKey = "SSF2001.UseTry"; // gitleaks:allow (a code-action id, not a secret)

    private const string Title = "Use Try.Run and MapError (changes which exceptions escape)";

    private static readonly string[] ParameterNames = ["error", "failure", "err", "error1", "error2", "error3"];

    /// <inheritdoc />
    public override ImmutableArray<string> FixableDiagnosticIds { get; } = ImmutableArray.Create(DiagnosticIds.TryCatchInResultMember);

    /// <inheritdoc />
    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    /// <inheritdoc />
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        var model = await context.Document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);

        if (root is null || model is null)
        {
            return;
        }

        foreach (var diagnostic in context.Diagnostics)
        {
            var node = root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
            var statement = node.AncestorsAndSelf().OfType<TryStatementSyntax>().FirstOrDefault();
            var fixedDocument = statement is null
                ? null
                : await FixAsync(context.Document, root, model, statement, context.CancellationToken).ConfigureAwait(false);

            if (fixedDocument is null)
            {
                continue;
            }

            context.RegisterCodeFix(CodeAction.Create(Title, _ => Task.FromResult(fixedDocument), EquivalenceKey), diagnostic);
        }
    }

    private static async Task<Document?> FixAsync(
        Document document,
        SyntaxNode root,
        SemanticModel model,
        TryStatementSyntax statement,
        CancellationToken cancellationToken)
    {
        var member = FixGuard.Member(statement);
        var valueType = ResultValueType(model, statement, cancellationToken);

        if (member is null || valueType is null || statement.Finally is not null
            || statement.Block.Statements.Count != 1
            || statement.Block.Statements[0] is not ReturnStatementSyntax { Expression: { } value }
            || value is RefExpressionSyntax)
        {
            return null;
        }

        var valueInfo = model.GetTypeInfo(value, cancellationToken);

        if (valueInfo.Type is null || !SymbolEqualityComparer.Default.Equals(valueInfo.Type, valueType))
        {
            return null;
        }

        var bang = valueInfo.Type.IsValueType || valueType.NullableAnnotation == NullableAnnotation.Annotated
            ? string.Empty
            : valueInfo.Nullability.FlowState == NullableFlowState.NotNull ? "!" : null;
        var catches = Catches(model, statement, cancellationToken);

        if (bang is null || catches is null || DropsTrivia(statement, catches.SelectMany(c => c.Kept).Append(value)))
        {
            return null;
        }

        var parameter = ParameterNames.FirstOrDefault(name => IsFree(model, statement, name));

        if (parameter is null)
        {
            return null;
        }

        var tryName = LibraryTypes.Name(model, statement.SpanStart, "Try");
        var text = $"return {tryName}.Run(() => {Text(value)}).MapError({MapError(parameter, catches)}){bang};";
        var replacement = SyntaxFactory.ParseStatement(text)
            .WithLeadingTrivia(statement.GetLeadingTrivia())
            .WithTrailingTrivia(statement.GetTrailingTrivia());

        var tracked = root.TrackNodes(member, statement);
        var fixedRoot = tracked.ReplaceNode(tracked.GetCurrentNode(statement)!, replacement);

        return await FixGuard.CheckAsync(document, member, fixedRoot, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The <c>T</c> of the <c>Result&lt;T&gt;</c> the enclosing function returns; <see langword="null"/> when it returns
    /// anything else (a task of one included: the fix is synchronous only) or is <c>async</c>.
    /// </summary>
    private static ITypeSymbol? ResultValueType(SemanticModel model, SyntaxNode statement, CancellationToken cancellationToken)
    {
        var result = model.Compilation.GetTypeByMetadataName("StandSure.Functional.Result`1");

        return model.GetEnclosingSymbol(statement.SpanStart, cancellationToken) is IMethodSymbol { IsAsync: false, ReturnsByRef: false, ReturnsByRefReadonly: false } method
               && method.ReturnType is INamedTypeSymbol { TypeArguments.Length: 1 } returnType
               && SymbolEqualityComparer.Default.Equals(returnType.OriginalDefinition, result)
            ? returnType.TypeArguments[0]
            : null;
    }

    /// <summary>
    /// Each catch as type, variable, filter and returned <c>Error</c>; <see langword="null"/> when a catch is not one
    /// <c>return</c> of the library's <c>Error</c>, or catches what <c>Try</c> never captures (cancellation, out of
    /// memory), so its arm could never run, or an <c>AggregateException</c>, which <c>Try</c> rethrows when it holds
    /// only cancellations (a handled cancellation would start escaping).
    /// </summary>
    private static List<Catch>? Catches(SemanticModel model, TryStatementSyntax statement, CancellationToken cancellationToken)
    {
        var error = model.Compilation.GetTypeByMetadataName("StandSure.Functional.Error");
        var escaping = new[]
        {
            model.Compilation.GetTypeByMetadataName("System.OperationCanceledException"),
            model.Compilation.GetTypeByMetadataName("System.OutOfMemoryException"),
            model.Compilation.GetTypeByMetadataName("System.AggregateException"),
        };
        var catches = new List<Catch>();

        foreach (var clause in statement.Catches)
        {
            if (clause.Block.Statements.Count != 1
                || clause.Block.Statements[0] is not ReturnStatementSyntax { Expression: { } returned }
                || !SymbolEqualityComparer.Default.Equals(model.GetTypeInfo(returned, cancellationToken).Type, error))
            {
                return null;
            }

            var type = clause.Declaration?.Type;
            var caught = type is null ? null : model.GetTypeInfo(type, cancellationToken).Type;

            if (type is not null && (caught is null || escaping.Any(e => e is not null && Derives(caught, e))))
            {
                return null;
            }

            var identifier = clause.Declaration?.Identifier is { RawKind: (int)SyntaxKind.IdentifierToken } token ? token.ValueText : null;
            catches.Add(new Catch(type, identifier, clause.Filter?.FilterExpression, returned));
        }

        return catches;
    }

    /// <summary>
    /// The <c>MapError</c> lambda. One catch: a conditional on <c>error.Exception is T ex</c> (and the filter). Several:
    /// a switch on <c>error.Exception</c> in source order; a trailing unfiltered bare catch becomes the <c>_</c> arm.
    /// </summary>
    private static string MapError(string parameter, List<Catch> catches)
    {
        if (catches.Count == 1)
        {
            var only = catches[0];
            var test = only.Type is null
                ? only.Filter is null ? null : Grouped(only.Filter)
                : $"{parameter}.Exception is {Text(only.Type)}{Designation(only)}" + (only.Filter is null ? string.Empty : $" && {Grouped(only.Filter)}");

            return test is null
                ? $"{parameter} => {Text(only.Returned)}"
                : $"{parameter} => {test} ? {Grouped(only.Returned)} : {parameter}";
        }

        var arms = new StringBuilder();

        foreach (var clause in catches)
        {
            var pattern = clause.Type is null ? "_" : Text(clause.Type) + Designation(clause);
            var filter = clause.Filter is null ? string.Empty : $" when {Text(clause.Filter)}";
            arms.Append($"{pattern}{filter} => {Text(clause.Returned)}, ");
        }

        var last = catches[catches.Count - 1];

        if (last.Type is not null || last.Filter is not null)
        {
            arms.Append($"_ => {parameter}, ");
        }

        return $"{parameter} => {parameter}.Exception switch {{ {arms.ToString(0, arms.Length - 2)} }}";
    }

    private static string Designation(Catch clause) => clause.Identifier is null ? string.Empty : " " + clause.Identifier;

    private static string Text(SyntaxNode node) => node.WithoutTrivia().ToFullString();

    /// <summary>The expression, in parentheses unless it binds tighter than <c>&amp;&amp;</c> and <c>?:</c>.</summary>
    private static string Grouped(ExpressionSyntax expression) =>
        expression is IdentifierNameSyntax or GenericNameSyntax or MemberAccessExpressionSyntax or InvocationExpressionSyntax
            or ElementAccessExpressionSyntax or LiteralExpressionSyntax or ParenthesizedExpressionSyntax
            or PrefixUnaryExpressionSyntax or InterpolatedStringExpressionSyntax or BaseObjectCreationExpressionSyntax
            or IsPatternExpressionSyntax
            or BinaryExpressionSyntax { RawKind: not ((int)SyntaxKind.LogicalOrExpression or (int)SyntaxKind.CoalesceExpression) }
            ? Text(expression)
            : $"({Text(expression)})";

    /// <summary>
    /// True when the rewrite would drop a comment or directive: anything but whitespace inside the <c>try</c>
    /// statement that is not in an expression the rewrite keeps. The statement's own leading and trailing trivia stay.
    /// </summary>
    private static bool DropsTrivia(TryStatementSyntax statement, IEnumerable<SyntaxNode> kept)
    {
        var keptSpans = kept.Select(k => k.Span).ToList();

        return statement.DescendantTrivia()
            .Where(t => !t.IsKind(SyntaxKind.WhitespaceTrivia) && !t.IsKind(SyntaxKind.EndOfLineTrivia))
            .Any(t => statement.Span.Contains(t.Span) && !keptSpans.Any(span => span.Contains(t.Span)));
    }

    /// <summary>
    /// True when <paramref name="name"/> can be the lambda parameter without shadowing anything the moved code uses:
    /// no symbol by that name is in scope, and no identifier in the statement spells it.
    /// </summary>
    private static bool IsFree(SemanticModel model, TryStatementSyntax statement, string name) =>
        model.LookupSymbols(statement.SpanStart, name: name).IsEmpty
        && !statement.DescendantTokens().Any(t => t.IsKind(SyntaxKind.IdentifierToken) && t.ValueText == name);

    private static bool Derives(ITypeSymbol type, ITypeSymbol baseType)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current, baseType))
            {
                return true;
            }
        }

        return false;
    }

    private sealed class Catch(TypeSyntax? type, string? identifier, ExpressionSyntax? filter, ExpressionSyntax returned)
    {
        public TypeSyntax? Type { get; } = type;

        public string? Identifier { get; } = identifier;

        public ExpressionSyntax? Filter { get; } = filter;

        public ExpressionSyntax Returned { get; } = returned;

        public IEnumerable<SyntaxNode> Kept =>
            new SyntaxNode?[] { this.Type, this.Filter, this.Returned }.Where(n => n is not null).Select(n => n!);
    }
}
