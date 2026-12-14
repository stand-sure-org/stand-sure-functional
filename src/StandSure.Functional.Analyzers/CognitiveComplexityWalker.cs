namespace StandSure.Functional.Analyzers;

using System;
using System.Collections.Generic;
using System.Threading;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

/// <summary>
/// Scores one member's code the way Sonar's cognitive complexity does. Each structure that breaks straight-line reading (if,
/// ternary, switch, loop, catch) adds one plus its nesting depth; else, else if and goto add one; each run of the same logical
/// operator (&amp;&amp;, ||, and, or) adds one; a recursive call adds one. Lambdas and local functions nest without adding.
/// <c>??</c> and <c>?.</c> add nothing.
/// </summary>
internal sealed class CognitiveComplexityWalker : CSharpSyntaxWalker
{
    private readonly SemanticModel model;
    private readonly CancellationToken cancellationToken;
    private readonly List<ISymbol> functions = [];
    private int nesting;
    private int score;

    private CognitiveComplexityWalker(SemanticModel model, ISymbol? member, CancellationToken cancellationToken)
    {
        this.model = model;
        this.cancellationToken = cancellationToken;

        if (member is not null)
        {
            this.functions.Add(member.OriginalDefinition);
        }
    }

    public static int Measure(IEnumerable<SyntaxNode> parts, ISymbol? member, SemanticModel model, CancellationToken cancellationToken)
    {
        var walker = new CognitiveComplexityWalker(model, member, cancellationToken);

        foreach (var part in parts)
        {
            walker.Visit(part);
        }

        return walker.score;
    }

    public override void VisitIfStatement(IfStatementSyntax node)
    {
        this.AddStructure();
        this.Visit(node.Condition);
        this.VisitNested(node.Statement);
        this.VisitElse(node.Else);
    }

    public override void VisitConditionalExpression(ConditionalExpressionSyntax node)
    {
        this.AddStructure();
        this.Visit(node.Condition);
        this.VisitNested(node.WhenTrue);
        this.VisitNested(node.WhenFalse);
    }

    public override void VisitSwitchStatement(SwitchStatementSyntax node)
    {
        this.AddStructure();
        this.Visit(node.Expression);
        this.VisitAllNested(node.Sections);
    }

    public override void VisitSwitchExpression(SwitchExpressionSyntax node)
    {
        this.AddStructure();
        this.Visit(node.GoverningExpression);
        this.VisitAllNested(node.Arms);
    }

    public override void VisitWhileStatement(WhileStatementSyntax node)
    {
        this.AddStructure();
        this.Visit(node.Condition);
        this.VisitNested(node.Statement);
    }

    public override void VisitDoStatement(DoStatementSyntax node)
    {
        this.AddStructure();
        this.VisitNested(node.Statement);
        this.Visit(node.Condition);
    }

    public override void VisitForStatement(ForStatementSyntax node)
    {
        this.AddStructure();
        this.Visit(node.Declaration);
        this.VisitAll(node.Initializers);
        this.Visit(node.Condition);
        this.VisitAll(node.Incrementors);
        this.VisitNested(node.Statement);
    }

    public override void VisitForEachStatement(ForEachStatementSyntax node)
    {
        this.AddStructure();
        this.Visit(node.Expression);
        this.VisitNested(node.Statement);
    }

    public override void VisitForEachVariableStatement(ForEachVariableStatementSyntax node)
    {
        this.AddStructure();
        this.Visit(node.Variable);
        this.Visit(node.Expression);
        this.VisitNested(node.Statement);
    }

    public override void VisitCatchClause(CatchClauseSyntax node)
    {
        this.AddStructure();
        this.VisitNested(node.Filter);
        this.VisitNested(node.Block);
    }

    public override void VisitGotoStatement(GotoStatementSyntax node)
    {
        this.score++;
        base.VisitGotoStatement(node);
    }

    public override void VisitBinaryExpression(BinaryExpressionSyntax node)
    {
        if (node.IsKind(SyntaxKind.LogicalAndExpression) || node.IsKind(SyntaxKind.LogicalOrExpression))
        {
            this.CountSequence(node, SyntaxKind.ParenthesizedExpression);
        }

        base.VisitBinaryExpression(node);
    }

    public override void VisitBinaryPattern(BinaryPatternSyntax node)
    {
        this.CountSequence(node, SyntaxKind.ParenthesizedPattern);
        base.VisitBinaryPattern(node);
    }

    public override void VisitInvocationExpression(InvocationExpressionSyntax node)
    {
        if (this.IsRecursive(node))
        {
            this.score++;
        }

        base.VisitInvocationExpression(node);
    }

    public override void VisitLocalFunctionStatement(LocalFunctionStatementSyntax node)
    {
        var symbol = this.model.GetDeclaredSymbol(node, this.cancellationToken);

        if (symbol is null)
        {
            this.VisitNested(node.Body ?? (SyntaxNode?)node.ExpressionBody);
            return;
        }

        this.functions.Add(symbol.OriginalDefinition);
        this.VisitNested(node.Body ?? (SyntaxNode?)node.ExpressionBody);
        this.functions.RemoveAt(this.functions.Count - 1);
    }

    public override void VisitSimpleLambdaExpression(SimpleLambdaExpressionSyntax node) => this.VisitNested(node.Body);

    public override void VisitParenthesizedLambdaExpression(ParenthesizedLambdaExpressionSyntax node) => this.VisitNested(node.Body);

    public override void VisitAnonymousMethodExpression(AnonymousMethodExpressionSyntax node) => this.VisitNested(node.Body);

    private static string? InvokedName(ExpressionSyntax expression) => expression switch
    {
        SimpleNameSyntax name => name.Identifier.ValueText,
        MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText,
        MemberBindingExpressionSyntax binding => binding.Name.Identifier.ValueText,
        _ => null,
    };

    /// <summary>The first operator of a run adds one; one whose parent (past parentheses) is the same operator continues the run.</summary>
    private void CountSequence(SyntaxNode node, SyntaxKind parenthesized)
    {
        var parent = node.Parent;

        while (parent is not null && parent.IsKind(parenthesized))
        {
            parent = parent.Parent;
        }

        if (parent is null || parent.RawKind != node.RawKind)
        {
            this.score++;
        }
    }

    private bool IsRecursive(InvocationExpressionSyntax node)
    {
        var name = InvokedName(node.Expression);

        if (name is null || !this.IsEnclosingName(name))
        {
            return false;
        }

        var bound = this.model.GetSymbolInfo(node, this.cancellationToken).Symbol;
        var target = ((bound as IMethodSymbol)?.ReducedFrom ?? bound)?.OriginalDefinition;

        return target is not null && this.IsEnclosingFunction(target);
    }

    private bool IsEnclosingName(string name)
    {
        for (var i = 0; i < this.functions.Count; i++)
        {
            if (string.Equals(this.functions[i].Name, name, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsEnclosingFunction(ISymbol target)
    {
        for (var i = 0; i < this.functions.Count; i++)
        {
            if (SymbolEqualityComparer.Default.Equals(this.functions[i], target))
            {
                return true;
            }
        }

        return false;
    }

    private void VisitElse(ElseClauseSyntax? clause)
    {
        if (clause is null)
        {
            return;
        }

        this.score++;

        if (clause.Statement is IfStatementSyntax elseIf)
        {
            this.Visit(elseIf.Condition);
            this.VisitNested(elseIf.Statement);
            this.VisitElse(elseIf.Else);
            return;
        }

        this.VisitNested(clause.Statement);
    }

    private void AddStructure() => this.score += 1 + this.nesting;

    private void VisitNested(SyntaxNode? node)
    {
        this.nesting++;
        this.Visit(node);
        this.nesting--;
    }

    private void VisitAllNested(IEnumerable<SyntaxNode> nodes)
    {
        this.nesting++;
        this.VisitAll(nodes);
        this.nesting--;
    }

    private void VisitAll(IEnumerable<SyntaxNode> nodes)
    {
        foreach (var node in nodes)
        {
            this.Visit(node);
        }
    }
}
