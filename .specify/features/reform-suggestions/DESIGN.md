# Design: Reform suggestions (SSF2xxx)

**Version:** 1.4
**Date:** 2026-12-08
**Changes:** 1.0 SSF2001 and SSF2002. 1.1 own category; SSF2001 forms for reference types and tasks. 1.2 code fixes
(second assembly; SSF2002 fix in PLAN PR 2, SSF2001 in PR 3). 1.3 the SSF2001 fix designed. 1.4 the SSF2001 fix in `async` members.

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

## Code fixes (1.2)

### Where they live

`src/StandSure.Functional.CodeFixes` (netstandard2.0, `Microsoft.CodeAnalysis.CSharp.Workspaces` 4.14, the analyzer's
Roslyn). The analyzer assembly must not reference Workspaces (RS1038), so the fixes ship as a second dll packed beside it
at `analyzers/dotnet/cs/`. The compiler finds no analyzer in it and never loads Workspaces; the IDE and `dotnet format`
load both. The fix assembly does not reference the analyzer assembly: diagnostic ids are constants (a test pins them to
`Descriptors`), and what the fix needs from the analyzer travels in `Diagnostic.Properties` (SSF2002 passes the `Error`
factory name, so the mapping lives in one place).

### The guard every fix shares

A fix is offered only when the rewritten member has no error or warning the original did not have (compared by id over
the member's span, SSF ids excluded). That rules out what syntax cannot see: a `return` inside `finally` (CS0157), a
throw expression that is not target-typed (`x ?? throw ...`, CS0019), a captured `ref` local, a name collision. It
cannot see behavior, so the rules below cover that.

### SSF2002: `throw` → `return Error.X(...)`

- `throw new KeyNotFoundException($"No order {id}.");` becomes `return Error.NotFound("find.not_found", $"No order {id}.");`.
  A throw expression is replaced in place (`cond ? order : Error.NotFound(...)`, target-typed to the `Result`).
- **code:** `<member>.<kind>`, both snake_case (`FindOrder` + `NotFound` → `find_order.not_found`), a constant as
  `error.code` must be. The member is the nearest named method, local function, property or operator, without a
  trailing `Async`.
- **message:** the argument for the exception constructor's `message` parameter; for an operand that is not a `new` (`throw ex;`),
  `ex.Message`; otherwise `"<Member> failed."`.
- `Error` is written as `Error` when that name means the library's type at the site (the package's global using),
  else `global::StandSure.Functional.Error`. (The simplifier keeps the full name inside a target-typed conditional.)
- **Not offered:**
  - inside a `try` block with a catch that could catch the exception: a bare `catch`, or a catch type that is a base or
    a subclass of the thrown type (or a type parameter). A throw in a lambda or local function counts every `try` in
    the member, since it may be called from any of them.
    Turning that throw into a `return` would skip the handler.
  - a throw expression whose value is not the function's return (through parentheses, conditional branches and switch
    arms to an expression body, a `return` or a lambda body): `object o = c ? x : throw ...` would compile and keep the
    `Error` as a value.
  - when a dropped constructor argument (other than the message) has a side effect: an invocation, `new`, assignment,
    `await`, increment or decrement.
  - when the guard above fails.
- Title: `Return Error.NotFound instead of throwing`. Fix All: document, project, solution.

### SSF2001: `try`/`catch` → `Try.Run(...).MapError(...)` (1.3)

- **Shape:** the `try` block is one `return expr;`, there is no `finally`, and each `catch` block is one `return e;`
  where `e`'s type is the library's `Error` (by symbol). The `try` statement is replaced in place by
  `return Try.Run(() => expr).MapError(...);`, on one line; the member is not converted to an expression body.
- **MapError's lambda:** one catch gives `error => error.Exception is T ex ? e : error` (`&& filter` for a `when`, no
  designation for `catch (T)`, `error => e` for a bare `catch`). Several give `error => error.Exception switch { T ex
  when f => e, ..., _ => error }` in source order; a final unfiltered bare `catch` is the `_` arm. A filter after `&&`
  and an `e` in a conditional branch are parenthesized unless they bind tighter.
- **Parameter name:** `error`, else `failure`, `err`, ...: the first with no symbol in scope and no identifier in the
  statement spelling it. A lambda parameter may shadow an outer local since C# 8, so a clash would compile and silently
  rebind a name the catch uses; the guard cannot see it.
- **`Try`** is written bare or as `global::StandSure.Functional.Try`, by the same lookup as `Error`. The lookup uses
  `LookupSymbols`, so a member or local named `Try` or `Error` (which hides the type) also gets the full name.
- **The `!`:** `Try.Run` returns `Result<T?>`. Added only when `expr` is not a value type, the `Result`'s type argument
  is not annotated, and `expr`'s flow state is not-null. When it may be null the fix is not offered (the `Bind` form
  is a judgment call). An unneeded `!` compiles clean, so this rule, not the guard, keeps a real null from hiding.
- **A `null` value is unchanged:** `return expr;` converts through `Result<T>(T value)` (the union conversion), and
  `Try.Run` through `Result.Success(value)`, the same constructor; both keep `null` as a success. The value's type must
  be the `T`, so the `Error` conversion (which wins for an `Error`-typed value) never applies.
- **Title:** `Use Try.Run and MapError (changes which exceptions escape)`. Both directions: a typed catch let other
  exceptions through, which `Try` now captures; a catch-all caught cancellation and out-of-memory, which `Try` lets
  through. Fix All: document, project, solution.
- **`async` members (1.4):** the `T` is the `Task<Result<T>>`'s or `ValueTask<Result<T>>`'s. A try block of
  `return await task;`, where `task` is a `Task<T>` (with `.ConfigureAwait(x)` or not), becomes `return await
  Try.RunAsync(_ => task).MapErrorAsync(...)`, the `ConfigureAwait` moved to the end of the chain. The token parameter is
  unused; it is `_` unless that name is in use (a lone `_` is a real parameter, so it could shadow a local), then `ct`.
  `RunAsync` returns `Result<T>`, so no `!`; the null rule still applies (a maybe-null value into a non-nullable `T`
  would infer `T?`, CS8619). A try block returning a value with no `await` gets the sync `Try.Run` form. Any other
  `await` (a `ValueTask`, an `await` below the top of the `return`, one in a `catch`) is rejected by the guard (CS4034
  in the non-`async` lambdas), not by a separate check.
- **Not offered:**
  - a function that returns by reference, or returns anything but `Result<T>` (or, `async`, a task of one);
  - `expr`'s natural type is not the `T` (`int` into `Result<long>`, a `Result`, a target-typed `new()`);
  - a catch of the `OperationCanceledException` family or `OutOfMemoryException`: `Try` never hands them to `MapError`,
    so the arm is dead and a handled cancellation would start escaping. This includes `catch (OperationCanceledException)
    { throw; }` beside other catches, which dropping would preserve: the narrow shape requires every catch to return an
    `Error`;
  - a catch of `AggregateException` (or a subclass): `Try` rethrows one holding only cancellations, so a handled
    cancellation would start escaping (review, #69);
  - a comment or directive inside the statement outside the kept expressions (it would be dropped);
  - when the guard fails (a captured `ref` parameter, CS1628).

## Testing

- Analyzer tests (in-memory, hand-rolled runner): firing and skipped cases for each rule; nested lambdas; async; the
  consumer's own `Result`; broken code never throws (AD0001).
- Package test: a consumer with `TreatWarningsAsErrors` and a `try`/`catch` in a `Result` method builds, and SSF2001 is
  not in the output. With `dotnet_diagnostic.SSF2001.severity = warning` in `.editorconfig`, it is.
- Code-fix tests (hand-rolled, `AdhocWorkspace`, no `CodeFix.Testing`, which downloads reference assemblies): the fixed
  text for each shape, and that it compiles with no new diagnostics; every "not offered" case; Fix All.
- Package tests: `dotnet format analyzers --diagnostics SSF2002 --severity info` (and `SSF2001`) on a consumer of the
  packed package rewrites the throw (and the `try`/`catch`), which proves the shipped dll is found and both fixes load.
