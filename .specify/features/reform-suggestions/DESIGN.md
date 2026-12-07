# Design: Reform suggestions (SSF2xxx)

**Version:** 1.1
**Date:** 2026-12-07
**Changes:** 1.0 SSF2001 and SSF2002. 1.1 own category; SSF2001 forms for reference types and tasks.

## Where the rules live

In the existing analyzer assembly (`src/StandSure.Functional.Analyzers`, netstandard2.0, Roslyn 4.14), packed into the
core package. SSF2xxx differs from SSF1xxx in one principle: it fires on code that builds. So:

- Default severity **Info**. Not printed by `dotnet build`, never turned into an error by `TreatWarningsAsErrors`; shown
  as an IDE suggestion. A consumer who wants it in build output (for an agent, say) raises it:
  `dotnet_diagnostic.SSF2001.severity = warning`. A blanket `dotnet_analyzer_diagnostic.severity = warning` raises it
  too; that is the consumer's explicit choice.
- Category `StandSureFunctional.Suggestions`, used by no other analyzer. A consumer's bulk setting for a shared
  category (`dotnet_analyzer_diagnostic.category-Design.severity = warning`, aimed at the CA rules) would otherwise raise
  these to warnings, and to errors under `TreatWarningsAsErrors`. A package test checks this, with `AnalysisMode=All`.

## The member

Both rules look at the nearest enclosing function: method, local function, lambda, anonymous method, accessor, operator.
It must return `StandSure.Functional.Result<T>`, or `Task<Result<T>>` / `ValueTask<Result<T>>` (any `async` form).
Library types are resolved by metadata name. Code in a nested lambda or local function belongs to that function, not to
the outer member.

## SSF2001: `try`/`catch` in a `Result`-returning member

**Fires on:** a `try` statement with at least one `catch` clause that does not catch `OperationCanceledException` (or a
subclass). Reported on the `try` keyword.

**Skipped:** `try`/`finally` without `catch`; a `try` whose only catches are for cancellation (rethrowing cancellation is
correct, and `Try` does the same).

**Message:** `{0} returns a Result; instead of try/catch, wrap the call in Try.Run (Try.RunAsync when awaiting) and turn
the exception into an Error with MapError (MapErrorAsync on a task): MapError(error => error.Exception is SomeException x ?
handled : error)`. `{0}` is the member name in quotes (`'Load'`) or `The lambda`.

For a reference type, `Try.Run` returns `Result<T?>`, which does not convert to `Result<T>` without CS8619. The help page
shows both ways out (a trailing `!` when the call cannot return `null`, a `Bind` null check when it can), and tests
compile each form shown.

## SSF2002: `throw` in a `Result`-returning member

**Fires on:** a `throw` statement or expression with an operand, whose exception type is not:

- the `ArgumentException` family (guards: a caller bug, not an expected failure; owner, 2026-12-07);
- the `OperationCanceledException` family;
- `System.Diagnostics.UnreachableException` (an assertion, like a guard).

**Skipped:** a bare `throw;`; any `throw` inside a `catch` of a `try` that SSF2001 reports (one suggestion per site is
enough; a `throw` in a cancellation-only `catch` is still reported); and property or field initializers, which run in
the constructor, not in the member.

**Message:** `{0} returns a Result; return a failure instead of throwing: return Error.{1}("code", message)`, where
`{1}` maps the exception type: `KeyNotFoundException`/`FileNotFoundException` → `NotFound`, `UnauthorizedAccessException`
→ `Forbidden`, `TimeoutException` → `Unavailable`, `FormatException`/`ValidationException` (by name) → `Validation`,
otherwise `Unexpected`.

## Testing

- Analyzer tests (in-memory, hand-rolled runner): firing and skipped cases for each rule; nested lambdas; async; the
  consumer's own `Result`; broken code never throws (AD0001).
- Package test: a consumer with `TreatWarningsAsErrors` and a `try`/`catch` in a `Result` method builds, and SSF2001 is
  not in the output. With `dotnet_diagnostic.SSF2001.severity = warning` in `.editorconfig`, it is.
