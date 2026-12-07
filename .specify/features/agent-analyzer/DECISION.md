# Decision: Agent-facing analyzer (SSF1xxx)

**Date:** 2026-12-07
**Sequencing:** step 3 of `functional-core/DECISION.md` ("Analyzers + code fixes → separate design pass").

## Use case

Coding agents write code against StandSure.Functional and read only the build output. When they guess wrong, the
compiler error names the symptom (`CS8121: An expression of type 'Error' cannot be handled by a pattern of type
'DuplicateContactException'`), not the library's way to do it. The agent then guesses again, or drops the library.

An analyzer can put the library's answer next to the compiler's error, in the same build output.

## Evidence

From the with-library harness records, 2026-11-19 to 2026-11-25 (`harness/results/raw/`, gitignored), counting diagnostics in failed
compilations (the `.reextracted` copy of 2026-11-19 excluded). Latest run: 2026-11-25T13:02, 20 records. The patterns hold in every run, not just the early ones:

| Compiler error | What the model wrote | Diagnostics (latest run / all 5 runs) |
|---|---|---|
| CS8121 | `error is DuplicateContactException ex` (an `Error` matched against an exception type) | 8 / 87 |
| CS1061 | `result.Error`, `error.Error` (accessors the library does not have, by design) | 5 / 23 |
| CS0411 | `Match` with two `List.Add` lambdas; `Match` with a `throw` branch; `Bind(() => ...)` | 3 / 37 |

Ignored `Result` values: 0 in the usage extract of the recent runs.

## Decisions

| Topic | Decision | By |
|---|---|---|
| Packaging | Bundled in the core package under `analyzers/dotnet/cs/`. No separate package; no NuGet dependency added. | Owner, 2026-12-07 |
| Rule principle | **Companion-only.** A rule fires only where the compiler already reports an error or warning at that site, and adds the library's fix to it. Because every consumer gets the analyzer, a rule on code that builds today would break warnings-as-errors builds. | Builder's call |
| Severity | Warning. `dotnet build` does not print Info, and the point is to be read. On a site that already fails, the extra warning changes no outcome. | Builder's call |
| Code fixes | Not in v1. Agents never see IDE fixes; the message carries the fix. | Builder's call |
| Scope of PR 1 | SSF1001 plus packaging, end to end. Each later rule is checked against the current library before it is written: a guessed shape that now compiles drops its rule. | Builder's call |

## Out of scope (v1)

- Rules on code that compiles (discarded `Result`, `.Value` on a checked path, refactoring suggestions). SSF2xxx
  "suggest code reforms" is plan step 4 and needs its own opt-in design, since it would fire on working code.
- Code fixes.

## Success measure

The single-shot harness cannot show the analyzer's effect: the model never sees a build. The measure is one repair turn.
Send the compile diagnostics back to the model once, with and without the SSF messages, and compare the compile rate
after the repair. This is a later harness change; the harness compiles in-process and would run the analyzer through
`CompilationWithAnalyzers`.
