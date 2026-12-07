# Plan: `[WrapWith]` generator

**Version:** 1.0
**Date:** 2026-12-07

Complexity 13 overall; split in two.

## PR 1: attribute, sync `Invoke`, SSF3001–SSF3003 (complexity 8)

1. Red, from the consumer down: a package test where a consumer project writes `[WrapWith]`, a wrapper and a
   `PlaceCore`, builds under `TreatWarningsAsErrors`, and the wrapper runs.
2. `WrapWithAttribute` in the library (`[Conditional]`, methods only); PublicAPI for both target frameworks; approval
   snapshot.
3. Shared eligibility function; equatable models; the generator (sync `Invoke` only; `Task<T>` reported as not yet
   supported).
4. Generator tests: output compiles warning-free (nested, generic with constraints, static, defaults, nullable, tuple
   names, `params`, many parameters); runs call the wrapper; one pinned output; incrementality.
5. Analyzer for SSF3001–SSF3003 with the shared function; tests; release tracking; help pages.
6. functional-core DESIGN ID table (SSF3xxx range), README, CLAUDE.md layout. Release build with 0 warnings; PR.

## PR 2: `Task<T>` and `InvokeAsync` (complexity 5)

Done: `Task<T>` calls `InvokeAsync`; `Task`, `ValueTask` and `ValueTask<T>` stay SSF3002 with their own messages.

Async methods, `PlaceCoreAsync` naming, async wrapper tests, docs.
