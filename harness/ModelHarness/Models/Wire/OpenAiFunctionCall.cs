namespace ModelHarness.Models.Wire;

/// <summary>A requested call. <c>arguments</c> is a JSON object serialised as a string.</summary>
internal sealed class OpenAiFunctionCall
{
    public string? Name { get; init; }

    public string? Arguments { get; init; }
}
