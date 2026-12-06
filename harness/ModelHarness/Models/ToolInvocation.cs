namespace ModelHarness.Models;

/// <summary>One tool call made during a with-skill run, as recorded in the JSONL (the result text itself is not stored).</summary>
/// <param name="Name">The tool the model called.</param>
/// <param name="Arguments">The model's arguments, verbatim JSON.</param>
/// <param name="ResultChars">Length of the text sent back.</param>
/// <param name="DeliveredSkill">True when the result was the packaged agent skill.</param>
/// <param name="ParsedFromText">
/// True when the model wrote the call as text (Qwen's <c>&lt;function=...&gt;</c> markup) and the provider did not return it
/// as a structured <c>tool_calls</c> entry; the client parsed it and ran it like any other call.
/// </param>
public sealed record ToolInvocation(string Name, string Arguments, int ResultChars, bool DeliveredSkill, bool ParsedFromText = false);
