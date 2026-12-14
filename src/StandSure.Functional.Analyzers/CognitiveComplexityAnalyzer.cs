namespace StandSure.Functional.Analyzers;

using System.Collections.Immutable;
using System.Globalization;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

/// <summary>
/// SSF4001 (Info): a member whose cognitive complexity is over the limit. Advisory only: Info never reaches the build output
/// or fails a build under warnings-as-errors. Lambdas and local functions count toward the member that holds them.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
internal sealed class CognitiveComplexityAnalyzer : DiagnosticAnalyzer
{
    /// <summary>The diagnostic property that carries the measured score, for tests and tooling.</summary>
    public const string ScoreProperty = "CognitiveComplexity";

    private static readonly SyntaxKind[] MemberKinds =
    [
        SyntaxKind.MethodDeclaration,
        SyntaxKind.ConstructorDeclaration,
        SyntaxKind.DestructorDeclaration,
        SyntaxKind.OperatorDeclaration,
        SyntaxKind.ConversionOperatorDeclaration,
        SyntaxKind.GetAccessorDeclaration,
        SyntaxKind.SetAccessorDeclaration,
        SyntaxKind.InitAccessorDeclaration,
        SyntaxKind.AddAccessorDeclaration,
        SyntaxKind.RemoveAccessorDeclaration,
        SyntaxKind.PropertyDeclaration,
        SyntaxKind.IndexerDeclaration,
    ];

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Descriptors.CognitiveComplexity);

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(Analyze, MemberKinds);
    }

    private static void Analyze(SyntaxNodeAnalysisContext context)
    {
        var member = MeasuredMember.From(context.Node);

        if (member is null)
        {
            return;
        }

        var limit = ComplexityLimit.Read(context.Options.AnalyzerConfigOptionsProvider.GetOptions(context.Node.SyntaxTree));
        var symbol = context.SemanticModel.GetDeclaredSymbol(context.Node, context.CancellationToken);
        var score = CognitiveComplexityWalker.Measure(member.Parts, symbol, context.SemanticModel, context.CancellationToken);

        if (score <= limit)
        {
            return;
        }

        var properties = ImmutableDictionary<string, string?>.Empty.Add(ScoreProperty, score.ToString(CultureInfo.InvariantCulture));
        context.ReportDiagnostic(Diagnostic.Create(Descriptors.CognitiveComplexity, member.Location, properties, member.Name, score, limit));
    }
}
