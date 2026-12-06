namespace ModelHarness.Models.Wire;

using System.Collections.Generic;

internal sealed class OpenAiRequest
{
    public required string Model { get; init; }

    public required List<OpenAiMessage> Messages { get; init; }

    public List<OpenAiTool>? Tools { get; init; }

    public required bool Stream { get; init; }
}
