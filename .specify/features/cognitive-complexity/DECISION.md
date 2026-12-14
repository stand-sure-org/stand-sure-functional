# Decision: Cognitive complexity (SSF4001)

**Version:** 1.0
**Date:** 2026-12-14

## Question

The owner's "someday" idea (2026-12-10): an advisory "this looks too big" analyzer at Info, so it never fails a build
under warnings-as-errors, beside the existing analyzers. It backs the house rule "code that fits in your head" (a method
no longer than one screen; "if you need a comment, then you really need to extract a method").

## Decisions

| Choice | Decision | Why |
|---|---|---|
| Measure | Sonar's cognitive complexity, per member | Scores what makes code hard to read (nesting, breaks in flow), not path count; flat guard clauses stay cheap, which suits early returns |
| Home | `StandSure.Functional.Analyzers`, so it ships in the library's package | Where the owner's analyzers live; no new package or pipeline. Consumers get it too, at Info |
| Id and category | `SSF4001`, `StandSureFunctional.Maintainability` | A new series for code shape; its own category so bulk CA `Maintainability` settings do not raise it |
| Severity | Info, enabled | Shown in the IDE, never in `dotnet build` output, never a failure; raise per repository in `.editorconfig` |
| Limit | 15, `dotnet_code_quality.SSF4001.max_cognitive_complexity` | Sonar's default, so scores compare across tools. On this repo's `src/`, 15 flags 3 of ~360 members and 10 flags 7 |
| Nested functions | Lambdas and local functions count toward their member, one level deeper | As Sonar does; a local function is not a way out of the score |
| Not counted | `??`, `?.`, `try`, `finally` | As Sonar's C# rule |

## Open

- Whether to lower the limit for the owner's own repositories (10 is a reasonable stricter setting), per repository in
  `.editorconfig`.
- Whether the rule should later move to an analyzer package of its own, if consumers of the library find it unwelcome.
