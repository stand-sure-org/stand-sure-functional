namespace ModelHarness.Models;

using System.Threading;
using System.Threading.Tasks;

/// <summary>A client that can run a multi-turn tool loop. The final assistant text is the answer.</summary>
/// <remarks><see cref="ModelResponse.ToolCalls"/> is never null from <see cref="CompleteWithToolsAsync"/>; token counts sum every turn.</remarks>
public interface IToolChatClient : IModelClient
{
    Task<ModelResponse> CompleteWithToolsAsync(ModelRequest request, IToolExecutor tools, CancellationToken ct);
}
