# Plan: Reform suggestions

**Version:** 1.0
**Date:** 2026-12-07

## PR 1: SSF2001 and SSF2002, messages only (complexity 5)

1. Red tests for both rules (firing, skipped, nested functions, async, consumer's own `Result`, broken code).
2. `ResultMembers` helper; the two analyzers; descriptors (Info, category `Design`); release tracking.
3. Package test: under `TreatWarningsAsErrors` a consumer builds and the output has no SSF2xxx; with `.editorconfig`
   raising them, both appear.
4. Help pages, README (narrow the SSF1xxx sentence, add SSF2xxx), functional-core DESIGN ID table, CLAUDE.md layout.

## Later

- Code fixes in a second assembly (`Microsoft.CodeAnalysis.Workspaces`, same Roslyn 4.14), packed beside the analyzer.
  The SSF2002 fix is mechanical (a placeholder code); the SSF2001 fix must say in its title that it changes which
  exceptions escape.
