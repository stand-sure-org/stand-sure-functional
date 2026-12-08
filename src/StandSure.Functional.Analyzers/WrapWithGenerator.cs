namespace StandSure.Functional.Analyzers;

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

/// <summary>
/// Writes the body of each <c>[WrapWith(typeof(W))]</c> partial method: <c>W.Invoke(state, static s =&gt; …Core(…), "Type.Method")</c>.
/// A target <see cref="WrapTargetCheck"/> does not accept is reported instead (SSF3001–SSF3003), at the attribute.
/// </summary>
[Generator(LanguageNames.CSharp)]
internal sealed class WrapWithGenerator : IIncrementalGenerator
{
    /// <summary>The tracking name of the step that turns each attributed method into a model (tests check it is cached).</summary>
    public const string TargetsStep = "WrapWithTargets";

    /// <summary>Namespace, containing types, method, type parameters and parameter types: unique per method, overloads included.</summary>
    private static readonly SymbolDisplayFormat HintFormat = new(
        globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Omitted,
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        memberOptions: SymbolDisplayMemberOptions.IncludeContainingType | SymbolDisplayMemberOptions.IncludeParameters,
        parameterOptions: SymbolDisplayParameterOptions.IncludeType | SymbolDisplayParameterOptions.IncludeParamsRefOut,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes);

    private static readonly SymbolDisplayFormat TypeFormat = SymbolDisplayFormat.FullyQualifiedFormat
        .AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var targets = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                WrapTargetCheck.AttributeMetadataName,
                static (node, _) => node is MethodDeclarationSyntax,
                static (c, ct) => Outcome(c, ct))
            .Where(static m => m is not null)
            .WithTrackingName(TargetsStep);

        context.RegisterSourceOutput(targets, static (spc, outcome) =>
        {
            if (outcome!.Target is { } model)
            {
                spc.AddSource(model.HintName, SourceText.From(Render(model), Encoding.UTF8));
            }
            else if (outcome.Diagnostic is { } diagnostic)
            {
                spc.ReportDiagnostic(diagnostic.ToDiagnostic());
            }
        });
    }

    private static WrapOutcome? Outcome(GeneratorAttributeSyntaxContext context, CancellationToken cancellationToken)
    {
        if (context.TargetSymbol is not IMethodSymbol method || context.TargetNode is not MethodDeclarationSyntax syntax
            || context.Attributes.Length != 1)
        {
            return null;
        }

        var attribute = context.Attributes[0];
        var check = WrapTargetCheck.Classify(syntax, method, attribute);

        switch (check.Status)
        {
            case WrapTargetStatus.Eligible:
                return WrapOutcome.Generate(Model(syntax, method, check, cancellationToken));
            case WrapTargetStatus.Invalid:
                return null;
        }

        var applied = attribute.ApplicationSyntaxReference?.GetSyntax(cancellationToken) ?? syntax;
        var location = applied.GetLocation();
        var id = check.Status switch
        {
            WrapTargetStatus.MissingCore => "SSF3001",
            WrapTargetStatus.Unsupported => "SSF3002",
            _ => "SSF3003",
        };

        return WrapOutcome.Report(new WrapDiagnostic(
            id, location.SourceTree?.FilePath ?? string.Empty, location.SourceSpan, location.GetLineSpan().Span, method.Name, check.Detail));
    }

    private static WrapTargetModel Model(MethodDeclarationSyntax syntax, IMethodSymbol method, WrapTargetCheck check, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var types = new List<INamedTypeSymbol>();

        for (var type = method.ContainingType; type is not null; type = type.ContainingType)
        {
            types.Insert(0, type);
        }

        var headers = types.Select(t => $"partial {(t.IsRecord ? "record" : "class")} {Escape(t.Name)}{TypeParameters(t.TypeParameters)}").ToImmutableArray();
        var ns = method.ContainingNamespace is { IsGlobalNamespace: false } n ? string.Join(".", n.ToDisplayString().Split('.').Select(Escape)) : null;
        var member = string.Join(".", types.Select(t => t.Name)) + "." + method.Name;

        return new WrapTargetModel(
            HintName(method),
            ns,
            new EquatableArray<string>(headers),
            Signature(syntax, method),
            Body(method, check.Wrapper!, check.Detail, member));
    }

    private static string Signature(MethodDeclarationSyntax syntax, IMethodSymbol method)
    {
        var modifiers = string.Join(" ", syntax.Modifiers.Where(m => !m.IsKind(SyntaxKind.PartialKeyword)).Select(m => m.Text));
        var parameters = string.Join(", ", method.Parameters.Select(p => $"{(p.IsParams ? "params " : string.Empty)}{p.Type.ToDisplayString(TypeFormat)} {Escape(p.Name)}"));
        var constraints = string.Concat(method.TypeParameters.Select(Constraint));

        return $"{(modifiers.Length == 0 ? string.Empty : modifiers + " ")}partial {method.ReturnType.ToDisplayString(TypeFormat)} "
               + $"{Escape(method.Name)}{TypeParameters(method.TypeParameters)}({parameters}){constraints}";
    }

    private static string Body(IMethodSymbol method, INamedTypeSymbol wrapper, string coreName, string member)
    {
        var elements = new List<string>();

        if (!method.IsStatic)
        {
            elements.Add("this");
        }

        elements.AddRange(method.Parameters.Select(p => Escape(p.Name)));

        string state;
        List<string> reads;

        switch (elements.Count)
        {
            case 0:
                state = "default(global::System.ValueTuple)";
                reads = [];
                break;
            case 1:
                state = elements[0];
                reads = ["__state"];
                break;
            default:
                state = "(" + string.Join(", ", elements) + ")";
                reads = Enumerable.Range(1, elements.Count).Select(i => "__state.Item" + i).ToList();
                break;
        }

        var target = method.IsStatic ? method.ContainingType.ToDisplayString(TypeFormat) : reads[0];
        var arguments = string.Join(", ", method.IsStatic ? reads : reads.Skip(1));
        var call = $"{target}.{Escape(coreName)}{TypeParameters(method.TypeParameters)}({arguments})";

        // Task<T> goes to InvokeAsync, which receives the task-returning body and owns the await; the generated method
        // is not async, so it returns the wrapper's task as is.
        var invoke = WrapTargetCheck.ReturnsTaskOfT(method) ? "InvokeAsync" : "Invoke";

        return $"{wrapper.ToDisplayString(TypeFormat)}.{invoke}({state}, static __state => {call}, \"{member}\")";
    }

    private static string Render(WrapTargetModel model)
    {
        var text = new StringBuilder();
        text.Append("// <auto-generated/>\n#nullable enable\n\n");
        var indent = 0;

        if (model.ContainingNamespace is not null)
        {
            text.Append("namespace ").Append(model.ContainingNamespace).Append("\n{\n");
            indent++;
        }

        foreach (var header in model.TypeHeaders)
        {
            Line(text, indent, header);
            Line(text, indent, "{");
            indent++;
        }

        Line(text, indent, model.Signature + " =>");
        Line(text, indent + 1, model.Body + ";");

        while (indent > 0)
        {
            indent--;
            Line(text, indent, "}");
        }

        return text.ToString();
    }

    private static void Line(StringBuilder text, int indent, string line) => text.Append(' ', indent * 4).Append(line).Append('\n');

    private static string TypeParameters(ImmutableArray<ITypeParameterSymbol> parameters) =>
        parameters.IsEmpty ? string.Empty : "<" + string.Join(", ", parameters.Select(p => Escape(p.Name))) + ">";

    private static string Constraint(ITypeParameterSymbol parameter)
    {
        var parts = new List<string>();

        if (parameter.HasReferenceTypeConstraint)
        {
            parts.Add(parameter.ReferenceTypeConstraintNullableAnnotation == NullableAnnotation.Annotated ? "class?" : "class");
        }
        else if (parameter.HasUnmanagedTypeConstraint)
        {
            parts.Add("unmanaged");
        }
        else if (parameter.HasValueTypeConstraint)
        {
            parts.Add("struct");
        }
        else if (parameter.HasNotNullConstraint)
        {
            parts.Add("notnull");
        }

        parts.AddRange(parameter.ConstraintTypes.Select(t => t.ToDisplayString(TypeFormat)));

        if (parameter.HasConstructorConstraint)
        {
            parts.Add("new()");
        }

        return parts.Count == 0 ? string.Empty : $" where {Escape(parameter.Name)} : {string.Join(", ", parts)}";
    }

    private static string Escape(string name) =>
        SyntaxFacts.IsReservedKeyword(SyntaxFacts.GetKeywordKind(name)) ? "@" + name : name;

    private static string HintName(IMethodSymbol method)
    {
        var text = method.ToDisplayString(HintFormat);
        var name = new StringBuilder();

        foreach (var c in text)
        {
            name.Append(char.IsLetterOrDigit(c) || c == '.' ? c : '_');
        }

        // Roslyn compares hint names ignoring case, and the mapping above can merge names (int? and int* both give
        // int_): a case-sensitive hash of the exact text keeps every file distinct.
        return name.Append('.').Append(Fnv1a(text).ToString("x8", CultureInfo.InvariantCulture)).Append(".WrapWith.g.cs").ToString();
    }

    /// <summary>32-bit FNV-1a over the UTF-16 code units: stable across runs and processes, unlike string.GetHashCode.</summary>
    private static uint Fnv1a(string text)
    {
        var hash = 2166136261u;

        foreach (var c in text)
        {
            hash = unchecked((hash ^ c) * 16777619u);
        }

        return hash;
    }
}
