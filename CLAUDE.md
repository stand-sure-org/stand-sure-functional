# StandSure.Functional

BCL-only C# library (MIT, .NET 10 and .NET 11 / C# 15): `Result<T>`, `Option<T>`, `Error`, `Unit`, `Try`.
Design docs and plan live in `.specify/features/functional-core/` (start with `DECISION.md`, `DESIGN.md`).

## Commands

```bash
dotnet build -c Release     # must produce 0 warnings
dotnet test                 # xUnit v3 on Microsoft.Testing.Platform (set in global.json)
dotnet test --filter-method "*Unit*"   # focused run
```

## Layout

```
src/StandSure.Functional/                  the library (PublicAPI.Shipped/Unshipped.txt tracked here)
src/StandSure.Functional.Analyzers/        SSF1xxx rules, SSF2xxx Info suggestions, [WrapWith] generator + SSF3xxx, SSF4001 cognitive complexity (Info) (netstandard2.0, Roslyn 4.14), packed into the library's .nupkg
src/StandSure.Functional.CodeFixes/        SSF2xxx IDE code fixes (Workspaces 4.14; must not be referenced by the analyzer, RS1038), packed beside it
tests/StandSure.Functional.Tests/          xUnit v3 + AwesomeAssertions
tests/StandSure.Functional.Analyzers.Tests/  analyzer rules and code fixes, in-memory compile/workspace (no network)
tests/StandSure.Functional.ApprovalTests/  public API snapshot
benchmarks/StandSure.Functional.Benchmarks/
harness/ModelHarness/  harness/tasks/ (NN-slug: task.md, Fixture.cs, Probe.cs)  harness/prompts/  harness/results/
docs/llm-api-summary.md                    one page, the with-library prompt
docs/observability.md                      every metric, event and span; update it with FunctionalDiagnostics (org template: stand-sure-org/.github docs/observability.md)
src/StandSure.Functional/skills/           SKILL.frontmatter.md; packed with the summary as skills/stand-sure-functional/SKILL.md
.specify/features/functional-core/  .specify/features/agent-analyzer/  .specify/features/reform-suggestions/  .specify/features/wrapping-generator/  .specify/features/cognitive-complexity/
```

Build config: `Directory.Build.props` (all projects), `src/Directory.Build.props` (docs file + PublicApiAnalyzers, src only),
`Directory.Packages.props` (central package versions), `BannedSymbols.txt`, `nuget.config` (nuget.org only).

## Global Constraints

- The library and `tests/StandSure.Functional.Tests` target `net10.0;net11.0` (`FunctionalTargetFrameworks`; .NET 10 is LTS); everything else is `net11.0` only, the approval snapshot included. `LangVersion` 15 everywhere (not the default on net10.0, and unsupported there by Microsoft). On net10.0 the library compiles internal `[Union]`/`IUnion` polyfills from `src/StandSure.Functional/Polyfills/` under `#if !NET11_0_OR_GREATER`; consumers need no copy. SDK pinned via `global.json` to `11.0.100`, `rollForward: latestFeature`.
- Core package `StandSure.Functional`: zero NuGet runtime dependencies (analyzers are `PrivateAssets=all`).
- Root namespace and package id come from one MSBuild property, `FunctionalRootName` = `StandSure.Functional`, in `Directory.Build.props`.
- `Nullable` enabled, `TreatWarningsAsErrors` true in all configurations. `GenerateDocumentationFile` and PublicApiAnalyzers apply to `src/**` only.
- Ban `System.Console` via `BannedSymbols.txt`. Use ILogger with LoggerMessage source generator where logging is needed (harness only).
- C# style: braces always, early returns and guard clauses, one top-level type per file, file-scoped namespaces.
- The library never throws from its own APIs. `Try` never catches `OperationCanceledException` (including subclasses) or `OutOfMemoryException`.
- Delegate parameters are non-nullable; guard them with `ResultErrors.IsMissing(x)` (not `x is null`) and return a `result.null_delegate` failure. See DESIGN §"Null delegates".
- Failure/absence comes first in every two-branch signature: `Match(onFailure, onSuccess)`, `Match(onNone, onSome)`.
- No throwing `.Value` or `.Error` accessors on `Result<T>`.
- Telemetry source and meter name: `StandSure.Functional`. Event names `functional.failure`, `functional.failure.wrapped` and `functional.failure.grouped`; counter `functional.failures`; tags `error.kind` and `error.code`. Messages and metadata are emitted only when the `AppContext` switch `StandSure.Functional.EmitErrorDetails` is on.
- Spans: every public method that runs caller code starts `using var activity = FunctionalDiagnostics.Source.StartActivity();` on its first line (default name). No status, no tags. Iterators and methods that run no caller code get none. Sync-delegate `*Async` overloads call the combinator's internal `*Core` (no nested span). Extensions that only adapt `void` to `Unit` and forward to the same-named public method (`ResultUnitExtensions`, `OptionUnitExtensions`) start no span. See DESIGN §Telemetry "Spans (v1.3)".
- Tests: xUnit v3 + AwesomeAssertions (never FluentAssertions). TDD: red, green, refactor.
- Package versions: latest stable at implementation time. Stop and flag any package last updated more than 2 years ago.
- Secrets via `fnox` (repo has `fnox.toml`). Never commit keys.
- Commits use `--no-gpg-sign` and go on a feature branch, never `main`. In this repo the commit hook commits as `stand-sure-ai[bot]` and pushes.
- PRs open as drafts (Oui-DELIVER `auto-pr`). Fill in the description, then `gh pr ready`: the Claude review runs on `ready_for_review` and skips drafts. Comment `@claude` for an ad hoc review of a draft.
- Never stage `.agents/`, `.claude/`, `.entire/`, `fnox.toml` unless the owner asks (owner-managed config). Stage explicit paths only.
