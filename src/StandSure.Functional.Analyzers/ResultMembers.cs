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
    /// <summary>The nearest enclosing function of <paramref name="node"/>, or <see langword="null"/>.</summary>
    public static SyntaxNode? EnclosingFunction(SyntaxNode node)
    {
        for (var current = node.Parent; current is not null; current = current.Parent)
        {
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
    public static string? ResultReturningName(SyntaxNode function, SemanticModel model, INamedTypeSymbol result, CancellationToken cancellationToken)
    {
        var method = function switch
        {
            AnonymousFunctionExpressionSyntax lambda => model.GetSymbolInfo(lambda, cancellationToken).Symbol as IMethodSymbol,
            BasePropertyDeclarationSyntax property => (model.GetDeclaredSymbol(property, cancellationToken) as IPropertySymbol)?.GetMethod,
            _ => model.GetDeclaredSymbol(function, cancellationToken) as IMethodSymbol,
        };

        if (method is null || !ReturnsResult(method.ReturnType, result))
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

    /// <summary>True when <paramref name="type"/> derives from the type named <paramref name="metadataName"/> (or is it).</summary>
    public static bool DerivesFrom(ITypeSymbol? type, string metadataName)
    {
        for (var current = type; current is not null && current.TypeKind != TypeKind.Error; current = current.BaseType)
        {
            if (FullName(current) == metadataName)
            {
                return true;
            }
        }

        return false;
    }

    private static string FullName(ITypeSymbol type) =>
        type.ContainingNamespace is { IsGlobalNamespace: false } ns ? ns.ToDisplayString() + "." + type.MetadataName : type.MetadataName;

    private static bool ReturnsResult(ITypeSymbol type, INamedTypeSymbol result)
    {
        if (type is not INamedTypeSymbol named)
        {
            return false;
        }

        if (SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, result))
        {
            return true;
        }

        var awaited = FullName(named) is "System.Threading.Tasks.Task`1" or "System.Threading.Tasks.ValueTask`1";
        return awaited && named.TypeArguments.Length == 1 && named.TypeArguments[0] is INamedTypeSymbol inner
               && SymbolEqualityComparer.Default.Equals(inner.OriginalDefinition, result);
    }
}
