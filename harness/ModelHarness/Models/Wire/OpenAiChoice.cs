namespace ModelHarness.Models.Wire;

using System.Text.Json.Serialization;

internal sealed class OpenAiChoice
{
    public OpenAiMessage? Message { get; init; }

    [JsonPropertyName("finish_reason")]
    public string? FinishReason { get; init; }
}
