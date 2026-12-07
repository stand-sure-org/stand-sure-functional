# Decision: Compile-time method wrapping

**Version:** 1.1 (owner: agent summary and `ValueTask` scope)
**Date:** 2026-12-07

## Question

Plan step 5, in the owner's words: "Any opportunities for an attribute that does code gen to wrap methods (thinking
Castle Windsor Dynamic Proxy idea but at compile time) in a boilerplate call -- gen could be macro-like in that it runs
once and then we have editable code or it could be continuous and with editing only via attribute values."

## Mechanisms (C# 15 / .NET 10–11, Roslyn 4.14 as pinned for the analyzer)

The deciding property is **where the wrap happens**.

| | Partial member + source generator | Interceptors | Run-once refactoring |
|---|---|---|---|
| Wraps at | The definition: every caller goes through it | Each call site, and only call sites compiled in the same project as the generated code | The definition, as ordinary source |
| Other projects, tests, DI, reflection | Wrapped | **Not wrapped** | Wrapped |
| Editing later | Through attribute values only (continuous) | Through attribute values only | Plain code, edited by hand |
| User writes | A `partial` declaration with the attribute, and the body under a second name (`PlaceCore`) | Nothing on the callee; the generator finds calls | Invokes "Wrap with ..." once in the IDE |
| Status | Stable. Partial methods with bodies (C# 9), partial properties (C# 13), constructors and events (C# 14) | Stable since SDK 9.0.2xx ([Roslyn feature doc](https://github.com/dotnet/roslyn/blob/main/docs/features/interceptors.md)); the project must list the namespace in `<InterceptorsNamespaces>`. `GetInterceptableLocation` is in Roslyn 4.14 (checked) | A `CodeRefactoringProvider`: needs `Microsoft.CodeAnalysis.Workspaces`, in a second assembly (the same one SSF2xxx code fixes need) |
| Serves | People and agents: the attribute is the whole API, the build does the rest | Calls the user cannot annotate (a third-party client) | People in an IDE; agents rarely invoke refactorings, even over LSP |
| Precedent | `[LoggerMessage]`, `[GeneratedRegex]`, `[JsonSerializable]` | ASP.NET minimal APIs (request delegate generator), Dapper.AOT | IDE "generate" actions |

"Dynamic Proxy at compile time" is the first column: a proxy wraps every caller. Interceptors only redirect calls the
generator can see, so a wrapper applied with them silently disappears for a caller in another project.

## Evidence: what boilerplate would be wrapped?

Counts are approximate. The harness figures are regex over the stored answers (754 marked as compiling), not the Roslyn
recompile used for SSF2xxx; the human figures are text search over the same local repositories as step 4, totals only.

| Boilerplate | Library's own source | Harness (with-library) | Owner's repos (11) | Other repos (30) |
|---|---|---|---|---|
| `Try.Run` as a member's whole body | | 23 | | |
| `.MapError(e => e.Wrap(code, message))` (context as a failure moves up) | | 183 | | |
| Telemetry span (`using var activity = Source.StartActivity();`) | 35 | 0 | 29 (2 repos) | 1 |
| Delegate guard (`ResultErrors.IsMissing` → failure) | 36 | | | |
| Timing (`Stopwatch.StartNew`) | | | 11 | 16 |
| Retry (Polly and similar) | | | 8 | 1 |
| `[LoggerMessage]` (an existing generator of this shape) | | | 286 (5 repos) | 29 |

What this says:

- **The library's own wrappers are one-liners.** An attribute saves nothing over `Try.Run(...)` or
  `.MapError(e => e.Wrap(...))`; it would hide them.
- **Cross-cutting boilerplate in people's code is small**: spans, timing and retry, in a few repositories each.
- **The densest boilerplate is the library's own** spans and guards (35 and 36), but those methods follow rules tuned
  in review: no span in iterators, `*Core` methods that start no nested span, adapters with none. Generating them would
  put a carefully reviewed surface behind a generator. It is an option, not the lead.
- **`[LoggerMessage]` use (286 in the owner's code)** shows the owner is at home with attribute-plus-generated-body. It
  shows the UX is accepted, not that the feature is needed.

## Options

**(a) Continuous: a partial-member generator that calls a wrapper the user supplies.** The Castle model, at compile time:

```csharp
public partial class OrderService
{
    [WrapWith(typeof(Traced))]                       // the user's wrapper class
    public partial Result<Order> Place(Cart cart);

    private Result<Order> PlaceCore(Cart cart) { ... }   // the real body, by convention <Name>Core
}

// generated
public partial Result<Order> Place(Cart cart) =>
    Traced.Invoke(static (self, cart) => self.PlaceCore(cart), this, cart, new CallInfo(nameof(Place), "OrderService"));
```

The wrapper is a static method with a fixed shape (sync and async variants), like Castle's `IInterceptor` but resolved
at compile time: no reflection, no virtual dispatch, AOT-safe. The library could ship a few wrappers of its own (span,
`Try`, error context), but the evidence above says those are the least needed.

**(b) Run-once: a "Wrap with ..." refactoring** that inserts the boilerplate into the method body as ordinary code. It
shares the second (Workspaces) assembly with SSF2xxx code fixes, so building it also delivers that infrastructure.

**(c) Interceptors**, only for calls the user cannot annotate (wrapping a third-party client's methods at the call
sites in this project). Narrow, and surprising if used for the general case.

**(d) Stop.** Record that the library's boilerplate is already one-liners and that people's cross-cutting boilerplate
is small, and leave wrapping to existing tools (`[LoggerMessage]`, middleware, decorators through DI).

## Constraints any option must meet

- **It ships in the core package**, like the analyzer, so it runs in every consumer's build and IDE. It must do nothing
  unless its attribute is present: `ForAttributeWithMetadataName` gives that cheaply.
- **Where the attribute type lives** is an open choice:
  - a public type in the library adds a PublicAPI entry and ships in the runtime dll;
  - a generator-emitted `internal` attribute gives CS0436 duplicates across projects joined by `InternalsVisibleTo`;
  - `[Conditional("...")]` on the attribute keeps it out of compiled metadata, which suits a build-time-only marker.
- **Interceptors need an opt-in** (`<InterceptorsNamespaces>`), which the package's `buildTransitive` props could add,
  but then it would be on for every consumer.
- Generator output must compile under `TreatWarningsAsErrors` and nullable, with no warnings, in both target
  frameworks.

## Decisions

| Decision | Choice | By |
|---|---|---|
| Continuous or run-once | Continuous: option (a), a partial-member generator | Owner, 2026-12-07 |
| Whose boilerplate | A wrapper the user supplies (Castle model); no built-in wrappers in v1 | Owner, 2026-12-07 |
| Mention in `docs/llm-api-summary.md` (the agent skill and harness prompt) | No. Agents do not reach for it unprompted, SSF3001–3003 teach it at build time, and no harness task needs a wrapper. Revisit only with a harness task that does, so one added line can be measured | Owner, 2026-12-07 |
| `ValueTask<T>` support | No. The library has no `ValueTask` APIs, and the main hazard (awaiting one instance twice) would sit in the user's wrapper, where only CA2012 can see it, and CA2012 is not a warning at the default analysis level | Owner, 2026-12-07 |
