namespace StandSure.Functional.Analyzers;

using System.Collections.Generic;
using System.Linq;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

/// <summary>A member SSF4001 measures: the name it reports, where it reports it, and the code it scores.</summary>
internal sealed class MeasuredMember
{
    private MeasuredMember(string name, SyntaxToken at, params SyntaxNode?[] parts)
    {
        this.Name = name;
        this.Location = at.GetLocation();
        this.Parts = parts.Where(part => part is not null).Select(part => part!).ToList();
    }

    public string Name { get; }

    public Location Location { get; }

    public IReadOnlyList<SyntaxNode> Parts { get; }

    /// <summary>The member for a declaration, or <c>null</c> when it has no code of its own (a property with accessors, say).</summary>
    public static MeasuredMember? From(SyntaxNode node)
    {
        var member = node switch
        {
            MethodDeclarationSyntax m => new MeasuredMember(m.Identifier.ValueText, m.Identifier, m.Body, m.ExpressionBody),
            ConstructorDeclarationSyntax c => new MeasuredMember(c.Identifier.ValueText, c.Identifier, c.Initializer, c.Body, c.ExpressionBody),
            DestructorDeclarationSyntax d => new MeasuredMember("~" + d.Identifier.ValueText, d.Identifier, d.Body, d.ExpressionBody),
            OperatorDeclarationSyntax o => new MeasuredMember("operator " + o.OperatorToken.Text, o.OperatorToken, o.Body, o.ExpressionBody),
            ConversionOperatorDeclarationSyntax c => ForConversion(c),
            AccessorDeclarationSyntax a => ForAccessor(a),
            PropertyDeclarationSyntax p => new MeasuredMember(p.Identifier.ValueText, p.Identifier, p.ExpressionBody),
            IndexerDeclarationSyntax i => new MeasuredMember("this[]", i.ThisKeyword, i.ExpressionBody),
            _ => null,
        };

        return member is { Parts.Count: > 0 } ? member : null;
    }

    private static MeasuredMember ForConversion(ConversionOperatorDeclarationSyntax node)
    {
        var name = node.ImplicitOrExplicitKeyword.Text + " operator " + node.Type;

        return new MeasuredMember(name, node.OperatorKeyword, node.Body, node.ExpressionBody);
    }

    private static MeasuredMember ForAccessor(AccessorDeclarationSyntax node)
    {
        var owner = node.Parent?.Parent switch
        {
            PropertyDeclarationSyntax p => p.Identifier.ValueText,
            EventDeclarationSyntax e => e.Identifier.ValueText,
            IndexerDeclarationSyntax => "this[]",
            _ => "?",
        };

        return new MeasuredMember(owner + "." + node.Keyword.ValueText, node.Keyword, node.Body, node.ExpressionBody);
    }
}
