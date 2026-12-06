namespace ModelHarness.Run;

using System;
using System.Collections.Generic;

using ModelHarness.Models;
using ModelHarness.Tasks;

/// <summary>Everything one invocation runs: the cross product of models, tasks and runs under one condition.</summary>
/// <param name="RunId">One id per CLI invocation.</param>
/// <param name="Condition"><c>baseline</c>, <c>with-library</c> or <c>with-skill</c>.</param>
/// <param name="SystemPrompt">The already composed system prompt for the condition.</param>
/// <param name="Runs">Repetitions per (model, task); run numbers are 1-based.</param>
public sealed record RunPlan(
    Guid RunId,
    string Condition,
    string SystemPrompt,
    int Runs,
    IReadOnlyList<ModelConfig> Models,
    IReadOnlyList<HarnessTask> Tasks,
    IToolExecutor? Tools = null)
{
    public const string Baseline = "baseline";

    public const string WithLibrary = "with-library";

    /// <summary>The model gets no API summary, only a tool to inspect the packed library (and its agent skill).</summary>
    public const string WithSkill = "with-skill";

    public bool IsWithLibrary => ReferencesLibrary(this.Condition);

    /// <summary>True when solutions compile against the library: with-library and with-skill.</summary>
    public static bool ReferencesLibrary(string condition) =>
        string.Equals(condition, WithLibrary, StringComparison.Ordinal) || string.Equals(condition, WithSkill, StringComparison.Ordinal);
}
