# StandSure.Functional

**Make expected failures values the compiler checks, for people and for coding agents.**

A user isn't found. An email is malformed. A dependency is down. None of these is exceptional, yet in most C# code each
one is a `throw` that nothing in the signature warns you about. StandSure.Functional turns them into values you return,
chain and match, so the compiler shows you every place a failure can go.

- **Checked by the compiler.** `Result<T>` and `Option<T>` are C# 15 unions, so the compiler warns about a `switch` that
  forgets the failure.
- **Light.** No runtime dependencies beyond the BCL. Creating or matching a `Result<T>` or an `Option<T>` allocates nothing.
- **Observable from the start.** Every failure is counted, and marked on the current trace, when it is created. You write
  no logging code for it: see [Observability](https://github.com/stand-sure-org/stand-sure-functional/blob/main/docs/observability.md).
- **Easy for coding agents.** The API uses the names language models already reach for, analyzers correct the common
  wrong guesses in the build output, and the package ships its own agent skill.

`Result<T>`, `Option<T>`, `Error`, `Unit` and `Try` for C# 15 on .NET 10 and .NET 11. MIT licensed. See the
[project page](https://standsure.io/stand-sure-functional.html) for the short tour.

**Coding agents:** the package ships an agent skill, `skills/stand-sure-functional/SKILL.md`, with the whole API and its
traps on one page. Read it before writing code against the library: `dotnet-inspect package StandSure.Functional -S Skills --print`.

## Get started in three steps

### 1. Install

The package is on this organization's GitHub Packages feed, not on nuget.org. GitHub asks for a sign-in even for public
packages, so you need a [personal access token (classic)](https://github.com/settings/tokens) with the `read:packages` scope:

```bash
dotnet nuget add source https://nuget.pkg.github.com/stand-sure-org/index.json \
  --name stand-sure-org --username YOUR_GITHUB_USER --password YOUR_TOKEN
dotnet add package StandSure.Functional
```

On Linux and macOS, `dotnet nuget` can't encrypt the token: add `--store-password-in-clear-text`, or keep the token in
an environment variable that your `nuget.config` reads.

The package adds `global using StandSure.Functional;` to your project, so you don't need a using directive.
To opt out, add `<Using Remove="StandSure.Functional" />` to an `ItemGroup` in your project file.
On .NET 10, union `switch` syntax needs the .NET 11 SDK and `<LangVersion>15</LangVersion>`; the methods work without them.

### 2. Return a failure, then match it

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

### 3. Watch the failures, and tell your agent

Subscribe OpenTelemetry to the source and the meter, both named `StandSure.Functional`
([how, and what you get](https://github.com/stand-sure-org/stand-sure-functional/blob/main/docs/observability.md)). Then
[add the snippet for coding agents](#using-it-from-coding-agents) to your repository, so they use the library instead of
writing their own result type.

## How it behaves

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
- Building an `Error` records a failure, so prefer the factory overloads `Ensure(predicate, v => error)`,
  `EnsureAsync(..., v => error)` and `ToResult(() => error)`: an `Error` passed directly is built, and recorded, even
  when the check passes.
- Keep codes constant (`user.not_found`, not `$"user.{id}.not_found"`), because each distinct code is its own metric series.
  Put ids and values in `Metadata`.
- The API names come from measuring what language models write unprompted (see `harness/results/baseline-report.md`).

## Wrapping methods at compile time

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

- [`docs/observability.md`](https://github.com/stand-sure-org/stand-sure-functional/blob/main/docs/observability.md): every metric,
  event and span the library emits, how to turn them on, and queries to start from.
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

## Verify the package

Every package that CI publishes carries signed build provenance (Sigstore, through GitHub artifact
attestations). It names the repository, workflow and commit that built it. The signing runs inside
the shared Oui-DELIVER build workflow, so name that workflow as the signer. To check a downloaded package:

```bash
gh attestation verify StandSure.Functional.<version>.nupkg -R stand-sure-org/stand-sure-functional \
  --signer-workflow stand-sure-org/Oui-DELIVER/.github/workflows/build-publish.yml
```

Packages published before this was turned on have no attestation.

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
