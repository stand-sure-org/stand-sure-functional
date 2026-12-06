namespace ModelHarness.Models;

/// <summary>A function the model may call: name, description and a JSON Schema object for its arguments.</summary>
public sealed record ToolDefinition(string Name, string Description, string ParametersJson);
