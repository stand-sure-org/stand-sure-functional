namespace ModelHarness.Models;

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

/// <summary>Runs the tools offered to the model. Never throws for bad arguments: errors go back to the model as text.</summary>
public interface IToolExecutor
{
    IReadOnlyList<ToolDefinition> Tools { get; }

    Task<ToolResult> ExecuteAsync(string name, string arguments, CancellationToken ct);
}
