namespace ModelHarness.Models;

/// <summary>What a tool returned to the model.</summary>
/// <param name="Content">The text sent back as the tool message.</param>
/// <param name="DeliveredSkill">True when <paramref name="Content"/> is the packaged agent skill (with-skill's key signal).</param>
public sealed record ToolResult(string Content, bool DeliveredSkill);
