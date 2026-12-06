namespace ModelHarness.Models.Wire;

using System.Collections.Generic;
using System.Text.Json.Serialization;

/// <summary>A chat message, sent and received. <c>content</c> may be null on an assistant message that only calls tools.</summary>
internal sealed class OpenAiMessage
{
    public string? Role { get; init; }

    public string? Content { get; init; }

    [JsonPropertyName("tool_calls")]
    public List<OpenAiToolCall>? ToolCalls { get; init; }

    [JsonPropertyName("tool_call_id")]
    public string? ToolCallId { get; init; }
}
