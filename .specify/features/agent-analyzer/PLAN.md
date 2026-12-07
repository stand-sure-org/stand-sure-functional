# Plan: Agent-facing analyzer

**Version:** 1.0
**Date:** 2026-12-07

## PR 1: SSF1001 and packaging (complexity 8)

1. Analyzer test project with the hand-rolled runner; first test for SSF1001 (red).
2. Analyzer project with release tracking; SSF1001 until green. Cases:
   - `is` type, declaration pattern, switch expression arm, `case` label, nested pattern.
   - Negative: correct use, non-exception type, the consumer's own `Error`.
   - Broken syntax.
3. Pack the dll into the core package. PackageTests:
   - The dll is at `analyzers/dotnet/cs/`.
   - The nuspec lists no dependency.
   - A consumer build prints `SSF1001`.
4. `docs/diagnostics/SSF1001.md`. Update the functional-core DESIGN "Diagnostic IDs" text (the analyzer is bundled, not
   a separate package) and the README (the build output carries hints).
5. Release build with 0 warnings; full test run; PR.

## PR 2: SSF1002 (complexity 5)

Re-check the CS1061 and CS0117 guesses against the current API. Then build the member-guess map.

## PR 3: SSF1003 (complexity 8)

Compile the failing CS0411 snippets from the raw JSONL against the current library first. Write rules only for shapes
that still fail.

## Later

Add a harness repair turn (diagnostics sent back once, with and without SSF messages) to measure the effect.
