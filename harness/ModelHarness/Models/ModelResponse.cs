namespace ModelHarness.Models;

using System;
using System.Collections.Generic;

public sealed record ModelResponse(
    string ModelId,
    string Text,
    int InputTokens,
    int OutputTokens,
    TimeSpan Latency,
    string? Error,
    string? StopReason = null,
    bool Truncated = false,
    IReadOnlyList<ToolInvocation>? ToolCalls = null);
