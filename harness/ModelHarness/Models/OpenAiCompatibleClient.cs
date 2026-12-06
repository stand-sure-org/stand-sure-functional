namespace ModelHarness.Models;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using ModelHarness.Models.Wire;

/// <summary>
/// OpenAI-compatible <c>/chat/completions</c> over direct HTTP: Ollama's <c>/v1</c> by default, or a LiteLLM gateway.
/// The only client with a tool loop (the with-skill condition).
/// </summary>
/// <remarks>
/// The tool loop sends the conversation, runs every requested tool through <see cref="IToolExecutor"/>, appends the results
/// and repeats until the model answers without a tool call or <c>maxToolTurns</c> requests have been made (then the answer
/// is the last text, stop reason <c>max_tool_turns</c>, not truncated: the last turn's calls are not run, and never answering is the model's failure). A call written as Qwen-style text instead of
/// a structured <c>tool_calls</c> entry is recovered by <see cref="TextToolCallParser"/> and flagged. Token counts sum all turns; a provider that
/// omits <c>usage</c> counts as zero. Never throws except on cancellation.
/// </remarks>
public sealed class OpenAiCompatibleClient(
    HttpClient http,
    string? apiKey,
    ILogger logger,
    Uri? baseAddress = null,
    int maxToolTurns = OpenAiCompatibleClient.DefaultMaxToolTurns) : IToolChatClient
{
    public const int DefaultMaxToolTurns = 8;

    public const string MaxToolTurnsStopReason = "max_tool_turns";

    /// <summary>
    /// Tools were offered and the answer ends in an opened <c>&lt;tool_call&gt;</c> with no call: the provider swallowed a call
    /// it could not parse (Ollama with qwen3-coder). Recorded as truncated, so it is not scored as the model's failure.
    /// </summary>
    public const string ToolCallLostStopReason = "tool_call_lost";

    /// <summary>Ollama's OpenAI-compatible endpoint.</summary>
    public static readonly Uri DefaultBaseAddress = new("http://localhost:11434/v1");

    private readonly Uri endpoint = new(
        (baseAddress ?? DefaultBaseAddress).ToString().TrimEnd('/') + "/chat/completions",
        UriKind.Absolute);

    public string Family => "openai-compatible";

    public Task<ModelResponse> CompleteAsync(ModelRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        return this.RunAsync(request, null, ct);
    }

    public Task<ModelResponse> CompleteWithToolsAsync(ModelRequest request, IToolExecutor tools, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(tools);
        return this.RunAsync(request, tools, ct);
    }

    private async Task<ModelResponse> RunAsync(ModelRequest request, IToolExecutor? tools, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        logger.RequestStarted(this.Family, request.ModelId);
        var stopwatch = Stopwatch.StartNew();
        var toolDefinitions = tools is null ? null : ToWire(tools.Tools);
        List<ToolInvocation>? calls = tools is null ? null : [];
        var inputTokens = 0;
        var outputTokens = 0;

        List<OpenAiMessage> messages =
        [
            new() { Role = "system", Content = request.System },
            new() { Role = "user", Content = request.User },
        ];

        for (var turn = 1; ; turn++)
        {
            var (dto, error) = await this.SendAsync(request.ModelId, messages, toolDefinitions, ct).ConfigureAwait(false);

            if (error is not null)
            {
                return this.Failed(request.ModelId, error, stopwatch.Elapsed, calls);
            }

            var choice = dto?.Choices?.FirstOrDefault();

            if (choice is null)
            {
                return this.Failed(request.ModelId, "unexpected response shape", stopwatch.Elapsed, calls);
            }

            inputTokens += dto!.Usage?.PromptTokens ?? 0;
            outputTokens += dto.Usage?.CompletionTokens ?? 0;
            var text = choice.Message?.Content ?? string.Empty;
            var requested = choice.Message?.ToolCalls ?? [];
            var assistantContent = choice.Message?.Content;
            var fromText = false;

            if (tools is not null && requested.Count == 0)
            {
                var (textCalls, preamble) = TextToolCallParser.Parse(text);

                if (textCalls.Count > 0)
                {
                    fromText = true;
                    assistantContent = preamble.Length == 0 ? null : preamble;

                    requested =
                    [
                        .. textCalls.Select((c, i) => new OpenAiToolCall
                        {
                            Id = $"text_call_{turn}_{i}",
                            Type = "function",
                            Function = new OpenAiFunctionCall { Name = c.Name, Arguments = c.Arguments },
                        }),
                    ];
                }
            }

            if (tools is null || requested.Count == 0)
            {
                logger.RequestCompleted(this.Family, request.ModelId, stopwatch.ElapsedMilliseconds);
                var lost = tools is not null && text.TrimEnd().EndsWith("<tool_call>", StringComparison.Ordinal);

                return new ModelResponse(request.ModelId,
                    text,
                    inputTokens,
                    outputTokens,
                    stopwatch.Elapsed,
                    null,
                    lost ? ToolCallLostStopReason : choice.FinishReason,
                    lost || string.Equals(choice.FinishReason, "length", StringComparison.Ordinal),
                    calls);
            }

            if (turn >= maxToolTurns)
            {
                // The model would never see these results, so they are not run: readSkill reflects only what it read.
                // Not truncated: a model that keeps calling tools and never answers has failed, and stays in the compile rate.
                logger.RequestCompleted(this.Family, request.ModelId, stopwatch.ElapsedMilliseconds);

                return new ModelResponse(request.ModelId,
                    text,
                    inputTokens,
                    outputTokens,
                    stopwatch.Elapsed,
                    null,
                    MaxToolTurnsStopReason,
                    Truncated: false,
                    calls);
            }

            messages.Add(new OpenAiMessage { Role = "assistant", Content = assistantContent, ToolCalls = requested });

            for (var i = 0; i < requested.Count; i++)
            {
                var call = requested[i];
                var name = call.Function?.Name ?? string.Empty;
                var arguments = call.Function?.Arguments ?? string.Empty;
                var result = await tools.ExecuteAsync(name, arguments, ct).ConfigureAwait(false);
                calls!.Add(new ToolInvocation(name, arguments, result.Content.Length, result.DeliveredSkill, fromText));
                logger.ToolCalled(this.Family, request.ModelId, name, result.Content.Length);

                messages.Add(new OpenAiMessage
                {
                    Role = "tool",
                    ToolCallId = call.Id ?? $"call_{turn}_{i}",
                    Content = result.Content,
                });
            }
        }
    }

    private async Task<(OpenAiResponse? Response, string? Error)> SendAsync(
        string modelId,
        List<OpenAiMessage> messages,
        List<OpenAiTool>? tools,
        CancellationToken ct)
    {
        var dto = new OpenAiRequest { Model = modelId, Messages = messages, Tools = tools, Stream = false };

        try
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, this.endpoint)
            {
                Content = new StringContent(
                    JsonSerializer.Serialize(dto, HarnessJson.Default.OpenAiRequest),
                    Encoding.UTF8,
                    "application/json"),
            };

            if (!string.IsNullOrEmpty(apiKey))
            {
                message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            }

            using var response = await http.SendAsync(message, ct).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return (null, $"HTTP {(int)response.StatusCode} from {this.Family}");
            }

            var parsed = JsonSerializer.Deserialize(body, HarnessJson.Default.OpenAiResponse)
                         ?? throw new JsonException("empty body");

            if (parsed.Error is not null)
            {
                return (null, HttpCall.Parsed.ProviderError(parsed.Error.Type, parsed.Error.Message).Error);
            }

            return (parsed, null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return (null, "request timed out");
        }
        catch (HttpRequestException ex)
        {
            return (null, $"transport error: {ex.GetType().Name}");
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            return (null, "malformed response body");
        }
    }

    private ModelResponse Failed(string modelId, string error, TimeSpan latency, List<ToolInvocation>? calls)
    {
        logger.RequestFailed(this.Family, modelId, error);
        return HttpCall.Fail(modelId, error, latency) with { ToolCalls = calls };
    }

    private static List<OpenAiTool> ToWire(IReadOnlyList<ToolDefinition> tools)
    {
        return
        [
            .. tools.Select(t =>
            {
                using var schema = JsonDocument.Parse(t.ParametersJson);

                return new OpenAiTool
                {
                    Function = new OpenAiFunctionDefinition
                    {
                        Name = t.Name,
                        Description = t.Description,
                        Parameters = schema.RootElement.Clone(),
                    },
                };
            }),
        ];
    }
}
