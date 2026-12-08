# Plan: Reform suggestions

**Version:** 1.3
**Date:** 2026-12-08
**Changes:** 1.1 code fixes split into PR 2 (SSF2002 fix, the assembly) and PR 3 (SSF2001 fix). 1.2 PR 2 done (#68). 1.3 PR 3 done (#69); PR 4, the SSF2001 fix in `async` members.

## PR 1: SSF2001 and SSF2002, messages only (complexity 5)

1. Red tests for both rules (firing, skipped, nested functions, async, consumer's own `Result`, broken code).
2. `ResultMembers` helper; the two analyzers; descriptors (Info, category `Design`); release tracking.
3. Package test: under `TreatWarningsAsErrors` a consumer builds and the output has no SSF2xxx; with `.editorconfig`
   raising them, both appear.
4. Help pages, README (narrow the SSF1xxx sentence, add SSF2xxx), functional-core DESIGN ID table, CLAUDE.md layout.

PR 1 is done (#65).

## PR 2: the code-fix assembly and the SSF2002 fix (complexity 8)

1. Red: code-fix runner (`AdhocWorkspace`), SSF2002 fix cases (statement, expression, code and message forms, each
   "not offered" case, Fix All), id constants pinned to `Descriptors`.
2. `src/StandSure.Functional.CodeFixes` (Workspaces 4.14), the analyzer passes the `Error` kind in `Properties`, the fix.
3. Pack it beside the analyzer; package tests: the dll is in the package, a consumer still builds warning-free, and
   `dotnet format analyzers` applies the fix.
4. Docs: DESIGN 1.2, SSF2002.md (when the fix is offered), README, CLAUDE.md layout.

PR 2 is done (#68).

## PR 3: the SSF2001 fix (complexity 8)

The narrow shape in DESIGN; the title says it changes which exceptions escape (both directions: a typed catch let
others through, which `Try` now captures; a catch-all swallowed cancellation, which `Try` lets through). A trailing `!`
only when the body's value is not null by flow state. Design in DESIGN 1.3.

1. Red: fixed shapes (one catch, filters, several catches, bare catch, `!` and no `!`, lambda, name clash), every
   "not offered" case, Fix All, `Try` qualified, the id pinned.
2. The fix; a shared `LibraryTypes` lookup for `Error` and `Try`.
3. Package test: `dotnet format analyzers --diagnostics SSF2001` on the packed package.
4. Docs: DESIGN 1.3, SSF2001.md, README.

PR 3 is done (#69).

## PR 4: the SSF2001 fix in `async` members (complexity 3)

Owner agreed, 2026-12-08. `return await task;` (a `Task<T>`, `ConfigureAwait` kept) becomes `Try.RunAsync` with
`MapErrorAsync`; a non-awaiting try block in an `async` member gets the sync form. DESIGN 1.4.
