#if !NET11_0_OR_GREATER
namespace System.Runtime.CompilerServices;

/// <summary>
/// Defines the contract for standard boxing union types. .NET 11 has this type; this internal copy is for the net10.0 build.
/// </summary>
internal interface IUnion
{
    /// <summary>Gets the union's current case value, boxed.</summary>
    object? Value { get; }
}
#endif
