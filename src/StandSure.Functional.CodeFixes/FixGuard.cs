namespace StandSure.Functional.CodeFixes;

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

/// <summary>
/// The check every fix shares: the rewritten member may have no error or warning that the original did not have
/// (compared by id over the member, SSF ids excluded). It catches what syntax cannot see, such as a <c>return</c> in a
/// <c>finally</c> or a throw expression that is not target-typed. It says nothing about behavior.
/// </summary>
internal static class FixGuard
{
    /// <summary>
    /// The document with <paramref name="fixedRoot"/> when its copy of <paramref name="member"/> (tracked with
    /// <c>TrackNodes</c>) adds no diagnostic; otherwise <see langword="null"/>.
    /// </summary>
    public static async Task<Document?> CheckAsync(
        Document document,
        SyntaxNode member,
        SyntaxNode fixedRoot,
        CancellationToken cancellationToken)
    {
        var model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);

        if (model is null)
        {
            return null;
        }

        var fixedDocument = document.WithSyntaxRoot(fixedRoot);
        var fixedModel = await fixedDocument.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        var fixedMember = fixedRoot.GetCurrentNode(member);

        if (fixedModel is null || fixedMember is null)
        {
            return null;
        }

        var before = Counts(model.GetDiagnostics(member.Span, cancellationToken));
        var after = Counts(fixedModel.GetDiagnostics(fixedMember.Span, cancellationToken));

        foreach (var pair in after)
        {
            if (!before.TryGetValue(pair.Key, out var count) || pair.Value > count)
            {
                return null;
            }
        }

        return fixedDocument;
    }

    /// <summary>The member the guard compares: the outermost declaration inside a type that holds <paramref name="node"/>.</summary>
    public static SyntaxNode? Member(SyntaxNode node)
    {
        SyntaxNode? member = null;

        for (var current = node; current is not null; current = current.Parent)
        {
            if (current is MemberDeclarationSyntax and not BaseTypeDeclarationSyntax and not BaseNamespaceDeclarationSyntax)
            {
                member = current;
            }
        }

        return member;
    }

    private static Dictionary<string, int> Counts(IEnumerable<Diagnostic> diagnostics)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var diagnostic in diagnostics)
        {
            if (diagnostic.Severity < DiagnosticSeverity.Warning || diagnostic.Id.StartsWith("SSF", StringComparison.Ordinal))
            {
                continue;
            }

            counts[diagnostic.Id] = counts.TryGetValue(diagnostic.Id, out var count) ? count + 1 : 1;
        }

        return counts;
    }
}
