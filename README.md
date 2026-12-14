# StandSure.Functional

`Result<T>`, `Option<T>`, `Error`, `Unit` and `Try` for C# 15 on .NET 10 and .NET 11. No runtime dependencies beyond the BCL. On .NET 10, union `switch` syntax needs the .NET 11 SDK and `<LangVersion>15</LangVersion>`; the methods work without them.

**Coding agents:** the package ships an agent skill, `skills/stand-sure-functional/SKILL.md`, with the whole API and its
traps on one page. Read it before writing code against the library: `dotnet-inspect package StandSure.Functional -S Skills --print`.

## Why

Expected failures (not found, invalid input, a dependency that is down) are ordinary outcomes, not exceptions.
This library makes them values you return, chain and match, so the compiler shows you every place a failure can go.

- `Result<T>` and `Option<T>` are non-boxing C# 15 unions (`readonly struct`), so `switch` on them is exhaustive without a discard.
  An `Option<T>` of a reference type also needs a `null =>` arm under nullable warnings (CS8655), because its value case is `T?`.
  The arm is never taken, since a null value is None. A `Result<T>` needs one only when `T` itself is nullable
  (`Result<string?>`). `Match` needs no such arm.
- On .NET 10 the library carries its own internal `[Union]` and `IUnion`, so `x is IUnion` and an `IUnion` constraint work only on .NET 11.
- Failure comes first in every two-branch call: `Match(onFailure, onSuccess)`, `Match(onNone, onSome)`.
- No library method throws for an expected failure: bad arguments and null delegates become failures. There is no throwing
  `.Value` accessor, and `default(Result<T>)` is a failure, not a crash. Two documented exceptions: JSON (de)serialization of
  malformed input throws `JsonException` (the System.Text.Json contract), and `AddFunctional` validates its argument
  (it throws for `null`, or for options that are already in use).
- `Error` carries a kind, a dotted code, a message, metadata, an inner error chain and child errors. It serializes to plain JSON.
- Failures are recorded once, at creation, through `ActivitySource` and `Meter` named `StandSure.Functional`:
  event `functional.failure` and counter `functional.failures` (tags `error.kind`, `error.code`) for a root failure;
  event `functional.failure.wrapped` for `Wrap`, and `functional.failure.grouped` (tag `error.errors.count`) for a parent
  that holds child errors (`Error.Validation(code, message, errors)`, `Combine`, `Traverse`). Wraps and groups are not
  counted again, so `Combine` of N failures counts N. Prefer the factory overloads `Ensure(predicate, v => error)`,
  `EnsureAsync(..., v => error)` and `ToResult(() => error)`: an `Error` passed directly is built, and recorded, even
  when the check passes.
  Messages and metadata are emitted only when the `AppContext` switch `StandSure.Functional.EmitErrorDetails` is on.
- `error.code` is a metric tag, so keep codes constant (`user.not_found`, not `$"user.{id}.not_found"`): every distinct
  code becomes its own counter series. Put ids and values in `Metadata`, which is emitted only with `EmitErrorDetails` on.
- Every method that runs your delegate (`Map`, `Bind`, `Match`, `Ensure`, `Tap`, `Traverse`, `Try.Run`, the `*Async`
  forms, and the `Option` equivalents) starts a span on the `StandSure.Functional` source, named after the method. The
  spans carry no status and no tags. Subscribe with `AddSource("StandSure.Functional")`; with no subscriber they cost
  one listener check. Failure events raised inside your delegate attach to that span.
- The API names come from measuring what language models write unprompted (see `harness/results/baseline-report.md`).

## Install

```bash
dotnet add package StandSure.Functional
```

The package adds `global using StandSure.Functional;` to your project, so you don't need a using directive.
To opt out, add `<Using Remove="StandSure.Functional" />` to an `ItemGroup` in your project file.

### Verify the package

Every package that CI publishes carries signed build provenance (Sigstore, through GitHub artifact
attestations). It names the repository, workflow and commit that built it. The signing runs inside
the shared Oui-DELIVER build workflow, so name that workflow as the signer. To check a downloaded package:

```bash
gh attestation verify StandSure.Functional.<version>.nupkg -R stand-sure-org/stand-sure-functional \
  --signer-workflow stand-sure-org/Oui-DELIVER/.github/workflows/build-publish.yml
```

Packages published before this was turned on have no attestation.

## Quickstart

```csharp
public sealed record User(int Id, string Email);

public static class Users
{
    public static Result<User> Register(int id, string email)
    {
        if (!email.Contains('@'))
        {
            return Error.Validation("user.email.invalid", "Email must contain '@'.");
        }

        return new User(id, email); // a User converts to a success
    }
}

string message = Users.Register(1, "ada@example.com").Match(
    onFailure: error => $"{error.Code}: {error.Message}",
    onSuccess: user => $"Welcome, user {user.Id}.");
```

Always name the `Match` arguments: failure comes first, and most other libraries put success first.

### Wrapping methods at compile time

`[WrapWith(typeof(W))]` on a `partial` method makes the package's generator write its body: a call to your wrapper
around the real body, `<Name>Core`. Every caller goes through it, with no reflection, proxy or closure:

```csharp
public partial class OrderService
{
    [WrapWith(typeof(Traced))]
    public partial Result<Order> Place(Cart cart);

    private Result<Order> PlaceCore(Cart cart) { ... }
}

public static class Traced
{
    public static TResult Invoke<TState, TResult>(TState state, Func<TState, TResult> next, string member)
    {
        using var activity = Source.StartActivity(member);   // member is "OrderService.Place"
        return next(state);
    }

    // for methods returning Task<T>: PlaceAsync's body is PlaceCoreAsync
    public static async Task<TResult> InvokeAsync<TState, TResult>(TState state, Func<TState, Task<TResult>> next, string member)
    {
        using var activity = Source.StartActivity(member);
        return await next(state).ConfigureAwait(false);
    }
}
```

Misuse is a build error that says what to fix ([`SSF3001`](https://github.com/stand-sure-org/stand-sure-functional/blob/main/docs/diagnostics/SSF3001.md)–[`SSF3003`](https://github.com/stand-sure-org/stand-sure-functional/blob/main/docs/diagnostics/SSF3003.md)).
`Task<T>` methods are wrapped through `InvokeAsync`; `Task` without a result and `ValueTask` are not supported yet.

## Documentation

- [`docs/llm-api-summary.md`](https://github.com/stand-sure-org/stand-sure-functional/blob/main/docs/llm-api-summary.md): the whole API on one page, with an example per common task and
  the known traps. It is also the page given to language models in the with-library harness condition.
- XML documentation ships with the package; every public member is documented. See [API Docs in GitHub](https://github.com/stand-sure-org/stand-sure-functional/tree/main/src/StandSure.Functional/docs/index.md)

## Using it from coding agents

The package carries an analyzer that puts fixes into the build output, the one thing every agent reads. When the
compiler rejects a common wrong guess, an `SSFnnnn` warning beside the error names what to write instead. For example,
[`SSF1001`](https://github.com/stand-sure-org/stand-sure-functional/blob/main/docs/diagnostics/SSF1001.md) flags an
`Error` matched against an exception type. These `SSF1xxx` rules never flag code that builds without warnings.

In the IDE, `SSF2xxx` suggestions (Info: never in build output, never a build failure) point at a `try`/`catch`
([`SSF2001`](https://github.com/stand-sure-org/stand-sure-functional/blob/main/docs/diagnostics/SSF2001.md)) or a
`throw` ([`SSF2002`](https://github.com/stand-sure-org/stand-sure-functional/blob/main/docs/diagnostics/SSF2002.md))
inside a member that returns a `Result`. Raise them to warnings in `.editorconfig` to show them to an agent.
Both have code fixes (the light bulb, or `dotnet format analyzers --diagnostics SSF2001 SSF2002 --severity info`): SSF2002 turns
the `throw` into a returned `Error`, and SSF2001 turns a simple `try`/`catch` into `Try.Run` with `MapError`.

[`SSF4001`](https://github.com/stand-sure-org/stand-sure-functional/blob/main/docs/diagnostics/SSF4001.md) (Info) scores
each member's cognitive complexity and flags one over the limit (default 15; set
`dotnet_code_quality.SSF4001.max_cognitive_complexity` in `.editorconfig`): a hint to extract methods until each one fits
in your head.

Give the agent a C# language server (LSP) when the tool supports one. It sees inferred types (such as the
`Result<T?>` that `Try.Run` returns for a reference type), nullable warnings as it edits, and the `SSF2xxx` suggestions
without raising their severity.

Agents do not read package internals, and the global using means no source file names the namespace, so a
`PackageReference` alone is invisible to them. Add the block in [`docs/agents/consumer-CLAUDE.md`](https://github.com/stand-sure-org/stand-sure-functional/blob/main/docs/agents/consumer-CLAUDE.md)
to the consuming repository's `CLAUDE.md` and copy the API summary next to it (it ships in the package under `docs/`).
In a small test, that took agents from 0 of 4 to 4 of 4 using the library
([`harness/results/agentic-adoption-2026-11-24.md`](https://github.com/stand-sure-org/stand-sure-functional/blob/main/harness/results/agentic-adoption-2026-11-24.md)).

The same page also ships as an agent skill, `skills/stand-sure-functional/SKILL.md` in the package, for agents that
discover skills in referenced packages. Without a pointer, local models that inspected the package did not find it
([`harness/results/with-skill-2026-12-06.md`](https://github.com/stand-sure-org/stand-sure-functional/blob/main/harness/results/with-skill-2026-12-06.md)).

## Building

```bash
dotnet build -c Release   # 0 warnings; warnings are errors
dotnet test               # all suites, including the package consumer test
```

The library packs itself on every build into `artifacts/packages/` (gitignored).
`tests/StandSure.Functional.PackageTests` restores that package into a throwaway project with no using directives,
with its own package cache, and checks that it compiles.

## Credits

Inspired by [language-ext](https://github.com/louthy/language-ext) by Paul Louth (MIT), whose `Unit`, `Option` and
`Either` shaped how many C# developers think about this. No code was copied; this is an independent, much smaller design.

## License

MIT.

## Built by Claude Code

🤖 This library was built entirely by Claude Code: the code, tests, model-usage harness and docs.
The owner set the direction and approved the design decisions.

![Built by Claude Code](https://raw.githubusercontent.com/stand-sure-org/stand-sure-functional/main/docs/badges/claude-code-badge.svg)
