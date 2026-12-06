namespace ModelHarness.Run;

/// <summary>Combined stdout and stderr of one inspection, and whether it exited 0.</summary>
public sealed record InspectorOutput(string Text, bool Succeeded);
