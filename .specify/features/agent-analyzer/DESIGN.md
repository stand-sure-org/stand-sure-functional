# Design: Agent-facing analyzer (SSF1xxx)

**Version:** 1.0
**Date:** 2026-12-07
**Changes:** First version. Decisions and evidence are in `DECISION.md`.

## Projects

```
src/StandSure.Functional.Analyzers/          netstandard2.0 analyzer, packed into the core .nupkg
tests/StandSure.Functional.Analyzers.Tests/  xUnit v3 + AwesomeAssertions, hand-rolled runner (no network)
tests/StandSure.Functional.PackageTests/     + a consumer build that must print SSF1001
docs/diagnostics/SSF1001.md                  help page (absolute GitHub URL in the descriptor)
```

### Analyzer project

- `netstandard2.0`, the target the compiler loads analyzers from.
- `Microsoft.CodeAnalysis.CSharp` **4.14.0** through `VersionOverride`, `PrivateAssets="all"`. The repo pins 5.12.0
  for the harness. An analyzer must not reference a newer Roslyn than the consumer's compiler, or the consumer gets
  CS8032 (an error under warnings-as-errors). Measured compilers: SDK 10.0.203 ships Roslyn 5.3.0, 10.0.404 ships 5.9.0,
  11.0.100 ships 5.12.0. Consumers targeting `net10.0` need at least a .NET 10 SDK, and 4.14.0 sits below all of them.
- `EnforceExtendedAnalyzerRules`, `IsRoslynComponent`, `IsPackable=false`.
- Release tracking files `AnalyzerReleases.Shipped.md` and `AnalyzerReleases.Unshipped.md` (RS2008).
- It lives under `src/`, so it inherits the documentation file, PublicApiAnalyzers and the embedded PDB. Analyzer types
  are `internal`, which Roslyn loads, so `PublicAPI.*.txt` stay empty: the analyzer adds no public API.
- `System.Console` stays banned (`BannedSymbols.txt` applies).

### Packing into the core package

- The core csproj has a `ProjectReference` to the analyzer with `ReferenceOutputAssembly="false"` and
  `PrivateAssets="all"`. That gives build order with no assembly reference and no nuspec dependency.
- A pack target asks the analyzer project for its output path (`MSBuild` task, `GetTargetPath`) and adds the dll at
  `analyzers/dotnet/cs/`. It is added once, not per target framework.
- Checked by PackageTests:
  - The dll is at `analyzers/dotnet/cs/StandSure.Functional.Analyzers.dll`.
  - The nuspec lists no dependency.
  - A consumer build prints `SSF1001`.

## Rule shape

- **Companion-only** (DECISION). Each rule's tests assert that the compiler reports its own diagnostic at the same site.
  That turns the principle into a check: a rule that fires on clean code fails its own tests.
- **Library types by metadata name**, resolved once in `RegisterCompilationStartAction`
  (`StandSure.Functional.Error`, `System.Exception`). A consumer's own `Error` type never matches. If the library types
  are missing, nothing is registered.
- **Broken input is the normal case.** The analyzer mostly runs on code that does not compile. Every lookup tolerates
  null symbols and missing nodes; an analyzer exception would surface as AD0001 in every consumer build. The tests
  include incomplete syntax.
- **Severity Warning**, category `Usage`. Help link
  `https://github.com/stand-sure-org/stand-sure-functional/blob/main/docs/diagnostics/{id}.md`.

## SSF1001: an `Error` matched against an exception type

**Fires on:** a type check or pattern whose input is `StandSure.Functional.Error` and whose type derives from
`System.Exception`:
- `error is DuplicateContactException`. The compiler reports CS0184 (warning).
- `error is DuplicateContactException ex`, switch-expression arms (`e switch { DuplicateContactException ex => ... }`),
  `case` labels and nested patterns. The compiler reports CS8121.

`Error` is a class unrelated to `Exception`, so the compiler always reports one of these. That makes the companion
principle hold by construction.

**Does not fire on:**
- `error.Exception is DuplicateContactException`, or `error is { Exception: DuplicateContactException }` (correct use).
- Non-exception types.
- A consumer's own `Error` type.

**Message:** `'{0}' is an Error, not an exception; the caught exception is '{0}.Exception': use '{1}'`. `{0}` is the matched
value; for a switch arm or label, that is the switch's input expression. `{1}` is a fix that fits its position and keeps
the whole pattern (`not`, `or`, designations):

| Position | `{1}` |
|---|---|
| `is` | `{0}.Exception is <pattern>` |
| Switch arm, `case` label | `{ Exception: <pattern> }` |

In an `is`, the receiver is parenthesized unless it is a primary expression (`((Error)o).Exception`, `(await t).Exception`),
and takes `?.` when its flow state is maybe-null (`e?.Exception is ...`): the original test was null-safe, and `e.Exception`
would raise CS8602, an error under warnings-as-errors.

One diagnostic per pattern, however many exception types it names. The fix and the span it replaces travel in the
diagnostic's properties (`Fix`, `FixStart`, `FixLength`). The tests paste each fix back and require no error, no nullable
warning and no further SSF1001.

**Detection:** a syntax-node action on `IsExpression`, `IsPatternExpression`, `SwitchExpressionArm`, `CasePatternSwitchLabel`
and `CaseSwitchLabel`. The input is the matched expression's type. The pattern is searched through `and`/`or`/`not`/parentheses
(not into subpatterns, whose input is a member) for a name that binds to an `Exception` subtype. Verified on code with CS8121.

## Later rules (each re-checked against the current library before it is written)

| ID | Companion to | Shape | Check first |
|---|---|---|---|
| SSF1002 | CS1061 on `Result<T>` | `result.Error`, `result.Failure` | Done: see below |
| SSF1003 | CS0411 on `Match` / `Bind` | side-effect `Match`; `throw` branch; `Bind(() => ...)` | Do the side-effect overloads (v1.6) now cover the `List.Add` shape? |

## SSF1002: `result.Error` on a `Result<T>`

Re-checked against the library on 2026-12-07. The CS1061/CS0117 guesses on library types in the five harness runs:

| Guess | Count | Outcome |
|---|---|---|
| `Unit.Default` | 22 | Compiles now: deprecated alias, SSF0001 |
| `Result<T>.Error` | 14 | **SSF1002** |
| `Error.Error`, `Error.Row`, `Error.Match` | 15 | Out of scope: the model lost track of its own types (an `Error` taken for its tuple or `Result`); no member name helps |
| `Result<T>.Failure` | 1 | **SSF1002** |
| `Error.WithMetadata` | 1 | Out of scope: one guess |

`result.Value` is not covered. It binds (the untyped union payload, `object?`), so flagging it would break the companion
rule. That belongs to an opt-in SSF2xxx rule, if anywhere.

**Fires on:** a simple member access named `Error` or `Failure` whose receiver is a `Result<T>` value (by original
definition), when the member does not bind. A receiver that names the type (`Result<int>.Failure(e)`, CS0117) is a
static-factory guess, not a read, and is skipped. If it binds, for example through a consumer's extension member, there is no CS1061.

**Message:** `Result<T> has no '{0}' member; read the failure with '{1}.TryGetValue(out Error? error)' (true when it failed),
'var (value, error) = {1}' or '{1}.Match(onFailure: error => ..., onSuccess: value => ...)'`. This is a menu rather than a
paste-in fix, so the diagnostic carries no fix span. Tests compile each named form.

## Testing

`tests/StandSure.Functional.Analyzers.Tests`:
- **Runner:** compiles a snippet with `CSharpCompilation`, using the running runtime's trusted platform assemblies plus
  `StandSure.Functional.dll`, and runs the analyzer through `CompilationWithAnalyzers`. No NuGet download at test time
  (Microsoft's analyzer-testing package fetches reference assemblies from NuGet by default).
- **Each case asserts:**
  - The analyzer's diagnostics: id, line and message arguments.
  - The compiler diagnostic at the same site, for the companion check.
  - No AD0001.
- **Roslyn in tests:** the repo's 5.12.0, matching the .NET 11 compiler. The analyzer compiled against 4.14.0 runs on
  it unchanged.
