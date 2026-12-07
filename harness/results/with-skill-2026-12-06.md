# With-skill, first measurement, 2026-12-06

Command: `run --condition with-skill --runs 5 --tasks 10-import-contacts --models glm-4.7-flash:latest,qwen3-coder:30b`.
Raw records: `harness/results/raw/20261206T211437Z-with-skill.jsonl` (local, gitignored).
Package: `artifacts/packages/StandSure.Functional.1.0.0.nupkg`, packed from `main` with the agent skill (#45).
Both models ran on local Ollama 0.40.19 through `/v1/chat/completions` (family `openai-compatible`, PR #59).

The question: a model is told only that the project references StandSure.Functional and that it can look at
packages with `inspect_package`. Does it find the packaged skill, and does reading it help?

## Result: no run read the skill

| Model | Runs | Called the tool | Read the skill | Compiled | Used the library |
|---|---|---|---|---|---|
| qwen3-coder:30b | 5 | 5 | 0 | 3 of 4 | 0 |
| glm-4.7-flash | 5 | 0 | 0 | 4 of 5 | 0 |

- One qwen3-coder run is excluded from the compile rate: Ollama dropped its tool call (`tool_call_lost`).
- The harness report shows one merged `openai-compatible` row: 9 eligible, 4 used a tool, 0 read the skill. It groups
  by family, so the split above comes from the raw records.
- Every compiled answer was plain C# (exceptions, result-like types of the model's own, `bool TryX(out)`), with no
  StandSure.Functional types. The compile rate is not comparable to with-library, where the same task's local-model
  answers tried the library and failed on overload inference (task 10 re-run: qwen3-coder 0/10).

## What the models did

**qwen3-coder:30b** called `inspect_package` with only the package id in every run. One run made a second call, also
with no section. The default output is a short tree (`StandSure.Functional@1.0.0 ... └─ StandSure.Functional.dll`). No
run asked for any section, Skills included, although the tool description lists all 18. After seeing the tree, the
models wrote code without the library.

All of its calls were written as text (`<function=inspect_package>...`) that Ollama did not parse into `tool_calls`.
The harness recovered them (`parsedFromText`).

**glm-4.7-flash** made structured tool calls in probes but none in the harness. Isolating the cause, first turn only,
counting replies that contained a tool call:

| Request | Tool called |
|---|---|
| Probe script, short tool description | 5 of 8 |
| Probe script, the harness's tool description | 4 of 8 |
| The harness's exact captured request | 1 of 10 |
| The same request, fixture not wrapped in a ```` ```csharp ```` fence | 6 of 10 |

The fence around the fixture code is what stops glm-4.7-flash from looking. Every condition uses that task prompt, so
the 0 of 5 stands as measured: it is the model's behaviour on this prompt, not a harness defect.

**Screened and not run:** qwen3:8b and gemma4 called the tool 0 of 5 times in the probe and answered straight away.

## Reading

Discovery fails before the skill is ever in reach:

1. Some models do not inspect a referenced package at all (glm-4.7-flash on this prompt, qwen3:8b, gemma4).
2. A model that inspects one stops at the default tree. That tree lists only the dll and gives no hint that the
   package carries a skill.

The second point is something the package can change. Options to measure next, each as its own run (the tool
description stays fixed so results remain comparable):

- A line in the packaged README that points at the skill. The package ships a README (dotnet-inspect's README
  section), but it does not mention the skill today.
- Whether dotnet-inspect's default package view could list skills. That is upstream tooling, not this repo.
- A hosted model through the LiteLLM gateway (`OPENAI_COMPATIBLE_BASE_URL`). Its gateway config and keys are the
  owner's to set up.

Five runs per model on one task is small; read the zeros as "not found in practice", not as a rate.

## Round 2, 2026-12-07: README pointer

The README (packed into the `.nupkg`) gained a line near the top naming the skill and the command to print it
(`dotnet-inspect package StandSure.Functional -S Skills --print`). Same command, models and task.
Raw records: `harness/results/raw/20261207T100841Z-with-skill.jsonl` (local, gitignored).
Package: `artifacts/packages/StandSure.Functional.1.0.0.nupkg`, repacked with the new README before the run (the README
as committed in `a73c414`).

| Model | Runs | Called the tool | Read the README | Read the skill | Compiled | Used the library |
|---|---|---|---|---|---|---|
| qwen3-coder:30b | 5 | 5 | 0 | 0 | 3 of 3 | 0 |
| glm-4.7-flash | 5 | 0 | 0 | 0 | 5 of 5 | 0 |

- Two qwen3-coder runs are excluded: one `tool_call_lost`, one request timeout.
- The one run that asked for more than the default tree asked for `Package Info` with `--print`, which dotnet-inspect
  rejects for that section. It then timed out.
- No run asked for the README, so the pointer never reached a model. It stays: people and agents reading the README on
  GitHub or nuget.org do see it.

Every view the models reached hides the skill. The default tree lists only the dll. The `Package Info` section's
Content row reads `buildTransitive, lib`, leaving out `skills/` and `docs/`. Only an explicit `-S Skills` shows the
skill. With dotnet-inspect as the discovery tool, the remaining levers are upstream: list skills in the default view
or in Content. A hosted model may also behave differently; that still needs LiteLLM keys from the owner.
