namespace StandSure.Functional;

using System;
using System.Diagnostics;

/// <summary>
/// Wraps a <see langword="partial"/> method in a call to <paramref name="wrapper"/>, at compile time. The package's
/// generator writes the method's body, which calls the wrapper's static <c>Invoke</c> method around the real body,
/// written as <c>&lt;Name&gt;Core</c> (<c>PlaceAsync</c> becomes <c>PlaceCoreAsync</c>).
/// </summary>
/// <remarks>
/// <para>The wrapper contract is
/// <c>static TResult Invoke&lt;TState, TResult&gt;(TState state, Func&lt;TState, TResult&gt; next, string member)</c>:
/// call <c>next(state)</c> to run the body; <c>member</c> is <c>"Type.Method"</c>. Every caller goes through the wrapper,
/// from any project, with no reflection and no closure.</para>
/// <para>A method returning <c>Task&lt;T&gt;</c> calls
/// <c>static Task&lt;TResult&gt; InvokeAsync&lt;TState, TResult&gt;(TState state, Func&lt;TState, Task&lt;TResult&gt;&gt; next, string member)</c>
/// instead, which awaits <c>next(state)</c>. The generated method is not <see langword="async"/>; it returns the
/// wrapper's task.</para>
/// <para>The attribute is a build-time marker: it is not emitted into compiled metadata. Misuse is reported as SSF3001
/// to SSF3003.</para>
/// </remarks>
/// <param name="wrapper">The type whose static <c>Invoke</c> (or <c>InvokeAsync</c>) method wraps each call.</param>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
[Conditional("STANDSURE_FUNCTIONAL_WRAPWITH")]
public sealed class WrapWithAttribute(Type wrapper) : Attribute
{
    /// <summary>Gets the type whose static <c>Invoke</c> (or <c>InvokeAsync</c>) method wraps each call.</summary>
    public Type Wrapper { get; } = wrapper;
}
