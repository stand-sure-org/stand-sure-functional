namespace StandSure.Functional.Analyzers;

using System.Threading;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

/// <summary>
/// Finds the function a node belongs to (method, local function, lambda, accessor, operator) and tells whether it
/// returns <c>Result&lt;T&gt;</c>, directly or as a <c>Task</c>/<c>ValueTask</c>. Shared by the SSF2xxx rules.
/// </summary>
internal static class ResultMembers
{
    /// <summary>
    /// The nearest enclosing function of <paramref name="node"/>, or <see langword="null"/>. A property or field
    /// initializer runs in the constructor, not in a member that returns a value, so it has none.
    /// </summary>
    public static SyntaxNode? EnclosingFunction(SyntaxNode node)
    {
        var child = node;

        for (var current = node.Parent; current is not null; child = current, current = current.Parent)
        {
            if (current is PropertyDeclarationSyntax { Initializer: { } initializer } && initializer == child)
            {
                return null;
            }

            if (current is LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax or BaseMethodDeclarationSyntax
                or AccessorDeclarationSyntax or BasePropertyDeclarationSyntax)
            {
                return current;
            }
        }

        return null;
    }

    /// <summary>
    /// The display name for messages ("'Load'", or "The lambda") when <paramref name="function"/> returns a library
    /// <c>Result&lt;T&gt;</c>; otherwise <see langword="null"/>.
    /// </summary>
    public static string? ResultReturningName(SyntaxNode function, SemanticModel model, KnownTypes types, CancellationToken cancellationToken)
    {
        var method = function switch
        {
            AnonymousFunctionExpressionSyntax lambda => model.GetSymbolInfo(lambda, cancellationToken).Symbol as IMethodSymbol,
            BasePropertyDeclarationSyntax property => (model.GetDeclaredSymbol(property, cancellationToken) as IPropertySymbol)?.GetMethod,
            _ => model.GetDeclaredSymbol(function, cancellationToken) as IMethodSymbol,
        };

        if (method is null || !ReturnsResult(method.ReturnType, types))
        {
            return null;
        }

        if (function is AnonymousFunctionExpressionSyntax)
        {
            return "The lambda";
        }

        var name = method.AssociatedSymbol?.Name ?? method.Name;
        return "'" + name + "'";
    }

    /// <summary>True when <paramref name="type"/> is <paramref name="baseType"/> or derives from it.</summary>
    public static bool DerivesFrom(ITypeSymbol? type, INamedTypeSymbol? baseType)
    {
        if (baseType is null)
        {
            return false;
        }

        for (var current = type; current is not null && current.TypeKind != TypeKind.Error; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current, baseType))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>True when the clause catches <c>OperationCanceledException</c> or a subclass, and nothing else.</summary>
    public static bool CatchesCancellation(CatchClauseSyntax clause, SemanticModel model, KnownTypes types, CancellationToken cancellationToken) =>
        clause.Declaration is { Type: { } type }
        && DerivesFrom(model.GetTypeInfo(type, cancellationToken).Type, types.OperationCanceledException);

    /// <summary>True when <paramref name="statement"/> has a catch clause that is not only for cancellation (the SSF2001 test).</summary>
    public static bool HasNonCancellationCatch(TryStatementSyntax statement, SemanticModel model, KnownTypes types, CancellationToken cancellationToken)
    {
        foreach (var clause in statement.Catches)
        {
            if (!CatchesCancellation(clause, model, types, cancellationToken))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ReturnsResult(ITypeSymbol type, KnownTypes types)
    {
        if (type is not INamedTypeSymbol named)
        {
            return false;
        }

        if (SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, types.Result))
        {
            return true;
        }

        var awaited = SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, types.Task)
                      || SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, types.ValueTask);
        return awaited && named.TypeArguments.Length == 1 && named.TypeArguments[0] is INamedTypeSymbol inner
               && SymbolEqualityComparer.Default.Equals(inner.OriginalDefinition, types.Result);
    }
}
