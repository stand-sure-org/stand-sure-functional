namespace StandSure.Functional.CodeFixes;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

/// <summary>How a fix writes the name of a library type such as <c>Error</c> or <c>Try</c>.</summary>
internal static class LibraryTypes
{
    /// <summary>
    /// The bare name when it already means the library's type at <paramref name="position"/> (the global using the
    /// package adds, say) and nothing else by that name, a member or a local, is in scope; otherwise <c>global::StandSure.Functional.Name</c>. The simplifier is not used: it keeps the
    /// full name inside a target-typed conditional.
    /// </summary>
    public static TypeSyntax Name(SemanticModel model, int position, string name)
    {
        var library = model.Compilation.GetTypeByMetadataName("StandSure.Functional." + name);
        // LookupSymbols, not LookupNamespacesAndTypes: a member or local by that name hides the type too.
        var visible = model.LookupSymbols(position, name: name);

        return library is not null && visible.Length == 1 && SymbolEqualityComparer.Default.Equals(visible[0], library)
            ? SyntaxFactory.IdentifierName(name)
            : SyntaxFactory.ParseTypeName("global::StandSure.Functional." + name);
    }
}
