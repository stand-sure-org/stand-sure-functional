namespace ModelHarness.Models.Wire;

using System.Collections.Generic;

internal sealed class OpenAiResponse
{
    public List<OpenAiChoice>? Choices { get; init; }

    public OpenAiUsage? Usage { get; init; }

    public OpenAiError? Error { get; init; }
}
