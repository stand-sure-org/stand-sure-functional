namespace StandSure.Functional.Analyzers;

using System.Collections.Immutable;
using System.Linq;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

/// <summary>
/// The one eligibility check for <c>[WrapWith]</c>: the generator writes eligible targets and reports the rest
/// (SSF3001–SSF3003), so a target is always one or the other.
/// </summary>
internal sealed class WrapTargetCheck
{
    public const string AttributeMetadataName = "StandSure.Functional.WrapWithAttribute";

    private WrapTargetCheck(WrapTargetStatus status, string detail, INamedTypeSymbol? wrapper, IMethodSymbol? core)
    {
        this.Status = status;
        this.Detail = detail;
        this.Wrapper = wrapper;
        this.Core = core;
    }

    public WrapTargetStatus Status { get; }

    /// <summary>Gets the message argument: the expected body name, the unsupported part, or what is not partial.</summary>
    public string Detail { get; }

    public INamedTypeSymbol? Wrapper { get; }

    public IMethodSymbol? Core { get; }

    /// <summary>The name the real body must have: <c>Core</c> before a trailing <c>Async</c>, else appended.</summary>
    /// <summary>True for <c>System.Threading.Tasks.Task&lt;T&gt;</c>: such a method calls the wrapper's <c>InvokeAsync</c>.</summary>
    public static bool ReturnsTaskOfT(IMethodSymbol method) =>
        method.ReturnType is INamedTypeSymbol { Name: "Task", IsGenericType: true, TypeArguments.Length: 1 } task
        && task.ContainingNamespace?.ToDisplayString() == "System.Threading.Tasks";

    public static string CoreName(string name) =>
        name.EndsWith("Async", System.StringComparison.Ordinal) && name.Length > "Async".Length
            ? name.Substring(0, name.Length - "Async".Length) + "CoreAsync"
            : name + "Core";

    public static WrapTargetCheck Classify(MethodDeclarationSyntax syntax, IMethodSymbol method, AttributeData attribute)
    {
        if (attribute.ConstructorArguments.Length != 1 || attribute.ConstructorArguments[0].Value is not INamedTypeSymbol wrapper
            || wrapper.TypeKind == TypeKind.Error)
        {
            return new WrapTargetCheck(WrapTargetStatus.Invalid, string.Empty, null, null);
        }

        var notPartial = NotPartial(syntax, method);

        if (notPartial is not null)
        {
            return new WrapTargetCheck(WrapTargetStatus.NotPartial, notPartial, wrapper, null);
        }

        var unsupported = Unsupported(method, wrapper);

        if (unsupported is not null)
        {
            return new WrapTargetCheck(WrapTargetStatus.Unsupported, unsupported, wrapper, null);
        }

        var coreName = CoreName(method.Name);
        var core = method.ContainingType.GetMembers(coreName).OfType<IMethodSymbol>().FirstOrDefault(c => Matches(method, c));

        return core is null
            ? new WrapTargetCheck(WrapTargetStatus.MissingCore, coreName, wrapper, null)
            : new WrapTargetCheck(WrapTargetStatus.Eligible, coreName, wrapper, core);
    }

    private static string? NotPartial(MethodDeclarationSyntax syntax, IMethodSymbol method)
    {
        if (!syntax.Modifiers.Any(SyntaxKind.PartialKeyword))
        {
            return "the method is not partial";
        }

        if (syntax.Body is not null || syntax.ExpressionBody is not null)
        {
            return "the method has a body";
        }

        // The generator's input never contains its own output, so an implementation here was written by the user.
        if (method.PartialImplementationPart is not null)
        {
            return "the method already has an implementation";
        }

        foreach (var type in syntax.Ancestors().OfType<TypeDeclarationSyntax>())
        {
            if (!type.Modifiers.Any(SyntaxKind.PartialKeyword))
            {
                return $"the containing type '{type.Identifier.ValueText}' is not partial";
            }
        }

        return null;
    }

    private static string? Unsupported(IMethodSymbol method, INamedTypeSymbol wrapper)
    {
        if (wrapper.IsUnboundGenericType)
        {
            return "the wrapper is an open generic type";
        }

        for (var type = method.ContainingType; type is not null; type = type.ContainingType)
        {
            if (type.TypeKind != TypeKind.Class)
            {
                return $"'{type.Name}' is a {(type.TypeKind == TypeKind.Struct ? "struct" : "non-class type")}";
            }
        }

        if (method.ReturnsVoid)
        {
            return "it returns void";
        }

        if (method.ReturnsByRef || method.ReturnsByRefReadonly)
        {
            return "it returns by reference";
        }

        if (method.ReturnType.IsRefLikeType)
        {
            return "it returns a ref struct";
        }

        if (IsPointer(method.ReturnType))
        {
            return "it returns a pointer";
        }

        if (method.ReturnType is INamedTypeSymbol { ContainingNamespace: var ns, Name: "Task" or "ValueTask" } task
            && ns?.ToDisplayString() == "System.Threading.Tasks")
        {
            // Task<T> is wrapped through InvokeAsync; the others have no supported wrapper shape yet.
            if (task.Name == "ValueTask")
            {
                return $"it returns {(task.IsGenericType ? "ValueTask<T>" : "ValueTask")} (only Task<T> is supported)";
            }

            if (!task.IsGenericType)
            {
                return "it returns Task without a result (only Task<T> is supported)";
            }
        }

        if (method.IsExtensionMethod)
        {
            return "it is an extension method";
        }

        if (method.TypeParameters.Any(t => t.AllowsRefLikeType))
        {
            return "a type parameter allows ref struct";
        }

        foreach (var parameter in method.Parameters)
        {
            if (parameter.RefKind != RefKind.None || parameter.ScopedKind != ScopedKind.None)
            {
                return $"parameter '{parameter.Name}' is passed by reference";
            }

            if (parameter.Type.IsRefLikeType)
            {
                return $"parameter '{parameter.Name}' is a ref struct";
            }

            if (IsPointer(parameter.Type))
            {
                return $"parameter '{parameter.Name}' is a pointer";
            }
        }

        return null;
    }

    /// <summary>Pointers cannot be type arguments, so they cannot travel in the state tuple (CS0306).</summary>
    private static bool IsPointer(ITypeSymbol type) => type.TypeKind is TypeKind.Pointer or TypeKind.FunctionPointer;

    /// <summary>Same static-ness, type-parameter count, parameter types (with nullability) and return type.</summary>
    private static bool Matches(IMethodSymbol method, IMethodSymbol core)
    {
        if (core.IsStatic != method.IsStatic || core.TypeParameters.Length != method.TypeParameters.Length
            || core.Parameters.Length != method.Parameters.Length || core.RefKind != RefKind.None)
        {
            return false;
        }

        if (!core.IsGenericMethod)
        {
            return SameSignature(method, core);
        }

        // Substituting a bare type parameter drops the annotation a nullable-enabled declaration gives it (an
        // unconstrained T is NotAnnotated there, None in a disabled context), so try both.
        var arguments = method.TypeParameters.CastArray<ITypeSymbol>();
        var annotations = (NullableAnnotation[])[NullableAnnotation.NotAnnotated, NullableAnnotation.None];

        return annotations.Any(a => SameSignature(method, core.Construct(arguments, arguments.Select(_ => a).ToImmutableArray())));
    }

    private static bool SameSignature(IMethodSymbol method, IMethodSymbol constructed)
    {
        var comparer = SymbolEqualityComparer.IncludeNullability;

        if (!comparer.Equals(constructed.ReturnType, method.ReturnType))
        {
            return false;
        }

        for (var i = 0; i < method.Parameters.Length; i++)
        {
            if (constructed.Parameters[i].RefKind != RefKind.None || !comparer.Equals(constructed.Parameters[i].Type, method.Parameters[i].Type))
            {
                return false;
            }
        }

        return true;
    }
}
