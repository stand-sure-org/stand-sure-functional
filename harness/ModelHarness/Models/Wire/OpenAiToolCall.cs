namespace ModelHarness.Models.Wire;

internal sealed class OpenAiToolCall
{
    public string? Id { get; init; }

    public string? Type { get; init; }

    public OpenAiFunctionCall? Function { get; init; }
}
