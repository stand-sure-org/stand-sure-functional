#if !NET11_0_OR_GREATER
namespace System.Runtime.CompilerServices;

/// <summary>
/// Marks a struct or class as a C# 15 union type. .NET 11 has this type; this internal copy lets the net10.0 build compile
/// the same union declarations, and the compiler recognises it by name in consumers' code too.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = false, Inherited = false)]
internal sealed class UnionAttribute : Attribute
{
}
#endif
