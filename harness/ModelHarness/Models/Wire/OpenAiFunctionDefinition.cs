namespace ModelHarness.Models.Wire;

using System.Text.Json;

internal sealed class OpenAiFunctionDefinition
{
    public required string Name { get; init; }

    public required string Description { get; init; }

    public required JsonElement Parameters { get; init; }
}
