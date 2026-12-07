# Decision: Reform suggestions (SSF2xxx)

**Version:** 1.0 (owner: suggest inside code that already returns `Result`)
**Date:** 2026-12-07

## Question

Plan step 4, in the owner's words: "Figure out if we can also *suggest* code reforms that would use our library (kinda
like the Rider inspection that simple loops can be shifted to LINQ)."

Unlike SSF1xxx, these rules fire on code that builds. That changes the audience (a person in the IDE, not an agent
reading build output), the severity, and whether code fixes are needed.

## Evidence (harness, 2026-12-07)

Mined with Roslyn from the recorded harness outputs. Scripts were throwaway; counts are per site.

### 1. Code that already uses the library (777 compiled with-library answers, 5 runs)

Clumsy library usage is rare. The library and its one-page summary already steer models to the intended forms.

| Shape | Sites | Verdict |
|---|---|---|
| `Match` with two `void` branches | 33 | Intended API (side-effect `Match`), not a smell |
| `Match<Result<T>>` on an `Option` with a success fallback | 32 | Legitimate; no simpler combinator fits (`ToResult` needs an error, not a fallback) |
| `Map` whose lambda returns a `Result` (nesting) | 0 | Detector's 4 hits were `BindAsync` on `Task<Result<T>>` |
| `.Value` on `Result`/`Option` | 0 | |
| A `Result` discarded as a statement | 0 | |
| `throw` inside a `Result`-returning member | 1 | A rethrow |
| **`try`/`catch` inside a `Result`-returning member** | **103** | **The one real pattern: see below** |

The `try`/`catch` sites: 6 models, but only 2 tasks (04 charge-card, 10 import-contacts), both of which describe a
specific exception the code must translate.

| Catch shape | Sites |
|---|---|
| Specific exception types only | 73 |
| `catch (Exception)` plus specific, with `when` | 26 |
| `catch (Exception)` only | 3 |
| Mixed, async | 1 |

Typical: `try { id = gateway.Charge(...); } catch (PaymentDeclinedException ex) { return Error.Validation(...); }`.

No rewrite with the current API preserves behavior. `Try.Run` catches every exception (except cancellation and
out-of-memory), so code that catches one type and lets the rest propagate would start returning failures for the rest.
The behavior-preserving form needs a filtered `Try` (catch only `TException`, map it to an `Error`), which the library
does not have. That is an API question before it is an analyzer question.

### 2. Code written without the library (420 baseline answers, 1 run)

| Shape | Answers | Note |
|---|---|---|
| Declares a `*Result` type | 305 | Only 65 are general-purpose (`Result`/`Result<T>`); the rest are DTOs (`CreateUserResult`) |
| `return null;` for absence | 32 | |
| `bool TryX(..., out T)` declared | 8 | |

The baseline prompt says "Expected failures must not throw; return a value describing the failure", so the hand-rolled
`Result` count measures the task wording, not a habit. Every adoption reform here (`null` to `Option<T>`, `TryX(out)` to
`Option<T>`, a homegrown `Result` to the library's) changes a signature and spreads to callers: not a one-site fix.

### 3. Code written by people (owner's choice, 2026-12-07)

The harness shows how models write new code against a prompt; reforms are about existing code. The owner chose to scan
the C# repositories on their machine first. The scan was syntax-only (most repositories do not restore offline), skipped
tests, generated files and migrations, and ran locally. Only totals are recorded here: some of the code is not the
owner's to publish.

| | Repositories | Non-test files | Methods |
|---|---|---|---|
| Owner's own | 11 | 524 | 1,486 |
| Other (employer and client) | 30 | 14,575 | 36,384 |

| Shape | Own | Other | Spread |
|---|---|---|---|
| `catch (Exception)` that returns a sentinel (`false`, `null`, `default`, `string.Empty`, `Ok(message)`) | 10 | 202 | 6 repos; ~87% of "other" in one legacy codebase |
| `catch` of a specific type that returns a value | 8 | 15 | 3 repos |
| Method returning `T?` with `return null` | 39 | 34 | 13 repos |
| `throw new` of a non-guard exception outside a `catch` | 6 | 1,019 | ~94% in the same legacy codebase |
| `bool TryX(..., out T)` declared | 0 | 0 | |
| Hand-rolled `Result`/`Option` type | 0 | 1 | |
| `(bool, ...)` tuple return | 1 | 23 | 3 repos |
| Uses another Result library (FluentResults, LanguageExt, ErrorOr, OneOf, ...) | 0 | 0 | |

What this says:

- **Swallowing to a sentinel is the real human pattern**, not translating a specific exception. The harness's
  specific-catch shape (103 model sites) barely appears in human code (23 sites), so it does not justify a filtered `Try`.
- **No common shape has a one-site, behavior-preserving fix.** Turning `catch (Exception) { return false; }` into
  `Try.Run` only pays off when the method returns the `Result`, which changes its signature and every caller. It also
  changes behavior: `Try` lets cancellation through, while `catch (Exception)` swallows it.
- **The volume is one legacy codebase.** Outside it, every shape is in single or low double digits.
- Nobody here uses another Result library, so there is no migration reform to offer.

## Constraints any SSF2xxx rule must meet

- **Never fails a build.** The analyzer ships in the core package, so every consumer gets it. A rule on working code
  must be `Info`/`Hidden` or disabled by default (opt-in through `.editorconfig`). To check: whether bulk settings
  (`dotnet_analyzer_diagnostic.severity = warning`, `AnalysisMode=All`) raise such a rule to a warning.
- **Code fixes become the deliverable.** This reverses the SSF1xxx "no code fixes" decision: the audience is in the
  IDE. A code fix needs `Microsoft.CodeAnalysis.Workspaces`, which the analyzer assembly must not reference (RS1038), so
  fixes go in a second assembly packed beside it, on the same Roslyn 4.14.
- **One site, mechanical, behavior unchanged.** A suggestion that changes which exceptions escape, or a signature, is
  not a refactoring.
- The README's analyzer sentence ("never flags code that builds without warnings") must be narrowed to SSF1xxx if any
  SSF2xxx rule ships.

## Options for the owner

1. **Filtered `Try` first.** Add an API that catches one exception type and maps it to an `Error`, letting the rest
   propagate. Then a code fix can turn the 103-site `try`/`catch` shape into it without changing behavior. Evidence is
   6 models but 2 tasks.
2. **Scan the owner's repositories first.** Run the same detectors over the owner's local C# code and decide
   from real reform candidates.
3. **Stop step 4 here.** The answer to "can we" is "not without new API or better evidence"; move to step 5 (the
   wrapping generator).

## Recommendation (superseded, see Outcome)

Stop step 4 without a rule. Neither the model evidence nor the human evidence has a shape that is common across
codebases and fixable at one site without changing behavior. The closest candidate is an opt-in, message-only `Info`
rule on `catch (Exception)` returning a sentinel ("this hides the failure; return a `Result<T>` with `Try.Run`"). It
would mostly fire in one legacy codebase, cannot offer a code fix, and needs the separate code-fix and severity work
above for little gain.

Revisit if the library gains users with a larger body of existing code, or if a later harness measures repair-turn
effects that suggest otherwise.

## Outcome

The owner's reframe (2026-12-07): a `try`/`catch` or a `throw` is an anti-pattern **in code that already uses the
library**. A member that returns `Result<T>` has adopted "expected failures do not throw", so suggesting `Try` and
`Error` inside it changes no signature and no caller. That removes the objection above, which was about pushing the
library into code that does not use it.

- **SSF2001:** `try`/`catch` inside a member that returns `Result<T>` (or a `Task`/`ValueTask` of one). Suggests
  `Try.Run`/`Try.RunAsync` and `MapError`. Evidence: 103 sites from 6 models in otherwise clean library code.
- **SSF2002:** `throw` inside such a member. Suggests `return Error.X("code", message)`. Its support is the contract
  itself (owner's call), not frequency: models already avoid it (1 site), and the 1,025 non-guard throws in the human
  scan are in code that returns no `Result`, where SSF2002 cannot fire. It matters when people adopt the library in
  existing code that throws.

## Decisions

| Decision | Choice | By |
|---|---|---|
| Which option | 2, scan the owner's repositories first | Owner, 2026-12-07 |
| Ship SSF2xxx rules | Yes: SSF2001 (`try`/`catch`) and SSF2002 (`throw`), inside `Result`-returning members | Owner, 2026-12-07 |
| Argument guards (`ArgumentException` family) | Not flagged: they signal caller bugs, not expected failures | Owner, 2026-12-07 |
| Code fixes | Not in v1: messages first, fixes as a later PR (needs a second assembly with Workspaces) | Owner, 2026-12-07 |
| Default severity | Info, enabled: an IDE suggestion; never in `dotnet build` output, never fails a build | Owner, 2026-12-07 |
| `Option`-returning members | Not covered: `Try` produces a `Result`, so there is no matching rewrite; absence is not failure | Builder's call |
