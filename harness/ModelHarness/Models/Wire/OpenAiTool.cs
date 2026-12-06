namespace ModelHarness.Models.Wire;

internal sealed class OpenAiTool
{
    public string Type { get; init; } = "function";

    public required OpenAiFunctionDefinition Function { get; init; }
}
