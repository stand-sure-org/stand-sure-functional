namespace StandSure.Functional.CodeFixes;

using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

/// <summary>
/// SSF2002 fix: <c>throw new KeyNotFoundException(message)</c> becomes <c>return Error.NotFound("find.not_found", message)</c>
/// (a throw expression becomes the <c>Error</c> in place). Not offered when a local <c>catch</c> could have caught the
/// exception, when a dropped constructor argument has a side effect, or when the result would not compile cleanly.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(ThrowInResultMemberCodeFix))]
[Shared]
internal sealed class ThrowInResultMemberCodeFix : CodeFixProvider
{
    /// <summary>One key for every SSF2002 fix, so Fix All applies them together whatever the <c>Error</c> kind.</summary>
    public const string EquivalenceKey = "SSF2002.ReturnError";

    /// <inheritdoc />
    public override ImmutableArray<string> FixableDiagnosticIds { get; } = ImmutableArray.Create(DiagnosticIds.ThrowInResultMember);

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
            if (!diagnostic.Properties.TryGetValue(DiagnosticIds.ErrorKindProperty, out var kind) || kind is null)
            {
                continue;
            }

            var node = root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
            var site = node.AncestorsAndSelf().FirstOrDefault(n => n is ThrowStatementSyntax or ThrowExpressionSyntax);
            var fixedDocument = site is null
                ? null
                : await FixAsync(context.Document, root, model, site, kind, context.CancellationToken).ConfigureAwait(false);

            if (fixedDocument is null)
            {
                continue;
            }

            context.RegisterCodeFix(
                CodeAction.Create($"Return Error.{kind} instead of throwing", _ => Task.FromResult(fixedDocument), EquivalenceKey),
                diagnostic);
        }
    }

    private static async Task<Document?> FixAsync(
        Document document,
        SyntaxNode root,
        SemanticModel model,
        SyntaxNode site,
        string kind,
        CancellationToken cancellationToken)
    {
        var operand = site switch
        {
            ThrowStatementSyntax statement => statement.Expression,
            ThrowExpressionSyntax expression => expression.Expression,
            _ => null,
        };
        var member = FixGuard.Member(site);
        var name = MemberName(site);

        if (operand is null || member is null || name is null)
        {
            return null;
        }

        if (site is ThrowExpressionSyntax && !IsReturnedValue(site))
        {
            return null;
        }

        var thrown = model.GetTypeInfo(operand, cancellationToken).Type;

        if (CaughtLocally(site, thrown, model, cancellationToken))
        {
            return null;
        }

        var message = Message(operand, model, name, cancellationToken);

        if (message is null)
        {
            return null;
        }

        var code = SnakeCase.From(name) + "." + SnakeCase.From(kind);
        var error = ErrorCall(ErrorType(model, site.SpanStart), kind, code, message);
        SyntaxNode replacement = site is ThrowStatementSyntax throwStatement
            ? SyntaxFactory.ReturnStatement(
                SyntaxFactory.Token(throwStatement.ThrowKeyword.LeadingTrivia, SyntaxKind.ReturnKeyword, throwStatement.ThrowKeyword.TrailingTrivia),
                error,
                throwStatement.SemicolonToken)
            : error.WithTriviaFrom(site);

        var tracked = root.TrackNodes(member, site);
        var fixedRoot = tracked.ReplaceNode(tracked.GetCurrentNode(site)!, replacement);

        return await FixGuard.CheckAsync(document, member, fixedRoot, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// True when a <c>catch</c> in the member could catch the throw: a bare catch, or a catch type that is a base or a
    /// subclass of the thrown type (or a type parameter). A <c>return</c> there would skip the handler. A throw directly
    /// in the function counts the <c>try</c> blocks around it; a throw in a lambda or local function counts every
    /// <c>try</c> in the member, since it may be called from any of them.
    /// </summary>
    private static bool CaughtLocally(SyntaxNode site, ITypeSymbol? thrown, SemanticModel model, CancellationToken cancellationToken)
    {
        var child = site;
        var nested = false;

        for (var current = site.Parent; current is not null; child = current, current = current.Parent)
        {
            if (current is MemberDeclarationSyntax member)
            {
                return nested && member.DescendantNodes().OfType<TryStatementSyntax>()
                    .Any(statement => CouldCatch(statement, thrown, model, cancellationToken));
            }

            if (current is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax)
            {
                nested = true;
            }

            if (current is TryStatementSyntax statement && child == statement.Block
                && CouldCatch(statement, thrown, model, cancellationToken))
            {
                return true;
            }
        }

        return false;
    }

    private static bool CouldCatch(TryStatementSyntax statement, ITypeSymbol? thrown, SemanticModel model, CancellationToken cancellationToken)
    {
        foreach (var clause in statement.Catches)
        {
            if (clause.Declaration is not { Type: { } type })
            {
                return true;
            }

            var caught = model.GetTypeInfo(type, cancellationToken).Type;

            if (thrown is null || caught is null || Related(thrown, caught))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// True when the throw expression's value is what the function returns: through parentheses, conditional branches
    /// and switch arms to an expression body, a <c>return</c>, or a lambda's body. Elsewhere (<c>object o = c ? x :
    /// throw ...</c>) the <c>Error</c> would compile and become an ordinary value.
    /// </summary>
    private static bool IsReturnedValue(SyntaxNode site)
    {
        var node = site;

        while (true)
        {
            switch (node.Parent)
            {
                case ParenthesizedExpressionSyntax parenthesized:
                    node = parenthesized;
                    continue;
                case ConditionalExpressionSyntax conditional when conditional.WhenTrue == node || conditional.WhenFalse == node:
                    node = conditional;
                    continue;
                case SwitchExpressionArmSyntax arm when arm.Expression == node:
                    node = arm.Parent!;
                    continue;
                case ArrowExpressionClauseSyntax:
                case ReturnStatementSyntax:
                    return true;
                case AnonymousFunctionExpressionSyntax lambda:
                    return lambda.Body == node;
                default:
                    return false;
            }
        }
    }

    private static bool Related(ITypeSymbol thrown, ITypeSymbol caught) =>
        thrown is ITypeParameterSymbol || caught is ITypeParameterSymbol || Derives(thrown, caught) || Derives(caught, thrown);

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

    /// <summary>
    /// The failure's message: the argument for the constructor's <c>message</c> parameter; <c>operand.Message</c> for an operand that
    /// is not a <c>new</c>; else <c>"Member failed."</c>. <see langword="null"/> when a dropped argument or initializer
    /// has a side effect, since dropping it would change what runs.
    /// </summary>
    private static ExpressionSyntax? Message(ExpressionSyntax operand, SemanticModel model, string name, CancellationToken cancellationToken)
    {
        if (operand is not BaseObjectCreationExpressionSyntax creation)
        {
            var target = operand is IdentifierNameSyntax or MemberAccessExpressionSyntax or ThisExpressionSyntax
                ? operand.WithoutTrivia()
                : SyntaxFactory.ParenthesizedExpression(operand.WithoutTrivia());
            return SyntaxFactory.MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, target, SyntaxFactory.IdentifierName("Message"));
        }

        ExpressionSyntax? message = null;
        var arguments = (model.GetOperation(creation, cancellationToken) as IObjectCreationOperation)?.Arguments ?? default;

        if (arguments.IsDefault && creation.ArgumentList is { Arguments.Count: > 0 })
        {
            return null;
        }

        // The operation finds the message; the side-effect check runs over what the call site writes, since a params
        // argument (expanded form) or a default value has no ArgumentSyntax of its own in the operation.
        var messageSyntax = arguments.IsDefault
            ? null
            : arguments.FirstOrDefault(a => a.Parameter is { Name: "message", Type.SpecialType: SpecialType.System_String })?.Syntax as ArgumentSyntax;

        foreach (var argument in creation.ArgumentList?.Arguments ?? default)
        {
            if (argument == messageSyntax)
            {
                message = argument.Expression.WithoutTrivia();
                continue;
            }

            if (HasSideEffect(argument.Expression))
            {
                return null;
            }
        }

        if (creation.Initializer is { } initializer && HasSideEffect(initializer))
        {
            return null;
        }

        return message ?? SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression, SyntaxFactory.Literal(name + " failed."));
    }

    private static bool HasSideEffect(SyntaxNode node) =>
        node.DescendantNodesAndSelf().Any(n => n is InvocationExpressionSyntax or BaseObjectCreationExpressionSyntax
            or AssignmentExpressionSyntax or AwaitExpressionSyntax or PrefixUnaryExpressionSyntax
            {
                RawKind: (int)SyntaxKind.PreIncrementExpression or (int)SyntaxKind.PreDecrementExpression,
            }
            or PostfixUnaryExpressionSyntax);

    /// <summary>
    /// The name the error code starts with: the nearest named method, local function, property or operator, without a
    /// trailing <c>Async</c>.
    /// </summary>
    private static string? MemberName(SyntaxNode site)
    {
        var name = site.Ancestors().Select(n => n switch
        {
            LocalFunctionStatementSyntax local => local.Identifier.ValueText,
            MethodDeclarationSyntax method => method.Identifier.ValueText,
            PropertyDeclarationSyntax property => property.Identifier.ValueText,
            IndexerDeclarationSyntax => "Indexer",
            OperatorDeclarationSyntax => "Operator",
            ConversionOperatorDeclarationSyntax => "Conversion",
            _ => null,
        }).FirstOrDefault(n => n is not null);

        return name is { Length: > 5 } && name.EndsWith("Async", System.StringComparison.Ordinal) ? name.Substring(0, name.Length - 5) : name;
    }

    /// <summary>
    /// <c>Error</c> when that name already means the library's type at <paramref name="position"/> (the global using
    /// the package adds, say); otherwise the full name. The simplifier is not used: it keeps the full name inside a
    /// target-typed conditional.
    /// </summary>
    private static TypeSyntax ErrorType(SemanticModel model, int position)
    {
        var library = model.Compilation.GetTypeByMetadataName("StandSure.Functional.Error");
        var visible = model.LookupNamespacesAndTypes(position, name: "Error");

        return library is not null && visible.Length == 1 && SymbolEqualityComparer.Default.Equals(visible[0], library)
            ? SyntaxFactory.IdentifierName("Error")
            : SyntaxFactory.ParseTypeName("global::StandSure.Functional.Error");
    }

    private static InvocationExpressionSyntax ErrorCall(TypeSyntax error, string kind, string code, ExpressionSyntax message)
    {
        var arguments = SyntaxFactory.SeparatedList(
            new[]
            {
                SyntaxFactory.Argument(SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression, SyntaxFactory.Literal(code))),
                SyntaxFactory.Argument(message),
            },
            new[] { SyntaxFactory.Token(SyntaxKind.CommaToken).WithTrailingTrivia(SyntaxFactory.Space) });

        return SyntaxFactory.InvocationExpression(
            SyntaxFactory.MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, error, SyntaxFactory.IdentifierName(kind)),
            SyntaxFactory.ArgumentList(arguments));
    }
}
