namespace StandSure.Functional.Analyzers;

using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

/// <summary>
/// SSF3001–SSF3003: a <c>[WrapWith]</c> the generator cannot write, reported at the attribute. Uses the same
/// <see cref="WrapTargetCheck"/> as the generator, so a target is generated or reported, never both.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
internal sealed class WrapWithAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Descriptors.WrapWithMissingCore, Descriptors.WrapWithUnsupported, Descriptors.WrapWithNotPartial);

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(Start);
    }

    private static void Start(CompilationStartAnalysisContext context)
    {
        var attribute = context.Compilation.GetTypeByMetadataName(WrapTargetCheck.AttributeMetadataName);

        if (attribute is null)
        {
            return;
        }

        context.RegisterSyntaxNodeAction(c => Analyze(c, attribute), SyntaxKind.MethodDeclaration);
    }

    private static void Analyze(SyntaxNodeAnalysisContext context, INamedTypeSymbol attributeType)
    {
        var syntax = (MethodDeclarationSyntax)context.Node;

        if (syntax.AttributeLists.Count == 0 || context.SemanticModel.GetDeclaredSymbol(syntax, context.CancellationToken) is not { } method)
        {
            return;
        }

        foreach (var attribute in method.GetAttributes())
        {
            if (!SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, attributeType)
                || attribute.ApplicationSyntaxReference?.GetSyntax(context.CancellationToken) is not { } applied
                || !syntax.Span.Contains(applied.Span))
            {
                continue;
            }

            var check = WrapTargetCheck.Classify(syntax, method, attribute);
            var descriptor = check.Status switch
            {
                WrapTargetStatus.MissingCore => Descriptors.WrapWithMissingCore,
                WrapTargetStatus.Unsupported => Descriptors.WrapWithUnsupported,
                WrapTargetStatus.NotPartial => Descriptors.WrapWithNotPartial,
                _ => null,
            };

            if (descriptor is not null)
            {
                context.ReportDiagnostic(Diagnostic.Create(descriptor, applied.GetLocation(), method.Name, check.Detail));
            }
        }
    }
}
