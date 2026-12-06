namespace ModelHarness.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using AwesomeAssertions;

using Microsoft.Extensions.Logging.Abstractions;

using ModelHarness.Models;


/// <summary>The OpenAI-compatible chat client (Ollama's <c>/v1</c>, LiteLLM) and its tool loop.</summary>
public sealed class OpenAiCompatibleClientTests
{
    private static readonly ModelRequest Request = new("the-model", "sys prompt", "user prompt");

    private const string ToolCallTurn =
        """{"choices":[{"finish_reason":"tool_calls","message":{"role":"assistant","content":"","tool_calls":[{"id":"call_1","type":"function","function":{"name":"inspect_package","arguments":"{\"package\":\"P\"}"}}]}}],"usage":{"prompt_tokens":100,"completion_tokens":7}}""";

    private const string FinalTurn =
        """{"choices":[{"finish_reason":"stop","message":{"role":"assistant","content":"final answer"}}],"usage":{"prompt_tokens":150,"completion_tokens":30}}""";

    private static OpenAiCompatibleClient Client(HttpMessageHandler handler, string? key = null, int maxTurns = 8) =>
        new(new HttpClient(handler), key, NullLogger.Instance, maxToolTurns: maxTurns);

    [Fact]
    public async Task Complete_PostsChatCompletions_ParsesTextAndUsage()
    {
        var handler = new SequenceHandler((HttpStatusCode.OK, FinalTurn));

        var response = await Client(handler).CompleteAsync(Request, TestContext.Current.CancellationToken);

        response.Error.Should().BeNull();
        response.Text.Should().Be("final answer");
        response.InputTokens.Should().Be(150);
        response.OutputTokens.Should().Be(30);
        response.StopReason.Should().Be("stop");
        response.ToolCalls.Should().BeNull("a plain completion offers no tools");
        handler.Requests[0].RequestUri!.ToString().Should().Be("http://localhost:11434/v1/chat/completions");
        handler.Requests[0].Headers.Authorization.Should().BeNull("no key was configured");

        using var doc = JsonDocument.Parse(handler.RequestBodies[0]);
        doc.RootElement.GetProperty("model").GetString().Should().Be("the-model");
        doc.RootElement.TryGetProperty("tools", out _).Should().BeFalse();
        var messages = doc.RootElement.GetProperty("messages");
        messages[0].GetProperty("role").GetString().Should().Be("system");
        messages[0].GetProperty("content").GetString().Should().Be("sys prompt");
        messages[1].GetProperty("role").GetString().Should().Be("user");
        messages[1].GetProperty("content").GetString().Should().Be("user prompt");
    }

    [Fact]
    public async Task ApiKey_IsSentAsBearer()
    {
        var handler = new SequenceHandler((HttpStatusCode.OK, FinalTurn));

        _ = await Client(handler, key: "sk-test").CompleteAsync(Request, TestContext.Current.CancellationToken);

        handler.Requests[0].Headers.Authorization!.Scheme.Should().Be("Bearer");
        handler.Requests[0].Headers.Authorization!.Parameter.Should().Be("sk-test");
    }

    [Fact]
    public async Task MissingUsage_CountsZeroTokens()
    {
        var handler = new SequenceHandler((HttpStatusCode.OK, """{"choices":[{"finish_reason":"stop","message":{"content":"x"}}]}"""));

        var response = await Client(handler).CompleteAsync(Request, TestContext.Current.CancellationToken);

        response.Error.Should().BeNull();
        response.InputTokens.Should().Be(0);
        response.OutputTokens.Should().Be(0);
    }

    [Fact]
    public async Task ToolLoop_RunsTheTool_SendsTheResultBack_AndReturnsTheFinalText()
    {
        var handler = new SequenceHandler((HttpStatusCode.OK, ToolCallTurn), (HttpStatusCode.OK, FinalTurn));
        var tools = new FakeTools(new ToolResult("files: a, b", DeliveredSkill: true));

        var response = await Client(handler).CompleteWithToolsAsync(Request, tools, TestContext.Current.CancellationToken);

        response.Error.Should().BeNull();
        response.Text.Should().Be("final answer");
        response.InputTokens.Should().Be(250, "tokens are summed across turns");
        response.OutputTokens.Should().Be(37);
        tools.Calls.Should().Equal(("inspect_package", """{"package":"P"}"""));
        response.ToolCalls.Should().ContainSingle();
        response.ToolCalls![0].Name.Should().Be("inspect_package");
        response.ToolCalls[0].Arguments.Should().Be("""{"package":"P"}""");
        response.ToolCalls[0].ResultChars.Should().Be("files: a, b".Length);
        response.ToolCalls[0].DeliveredSkill.Should().BeTrue();

        using var first = JsonDocument.Parse(handler.RequestBodies[0]);
        var tool = first.RootElement.GetProperty("tools")[0];
        tool.GetProperty("type").GetString().Should().Be("function");
        tool.GetProperty("function").GetProperty("name").GetString().Should().Be("inspect_package");
        tool.GetProperty("function").GetProperty("parameters").GetProperty("type").GetString().Should().Be("object");

        using var second = JsonDocument.Parse(handler.RequestBodies[1]);
        var messages = second.RootElement.GetProperty("messages");
        messages.GetArrayLength().Should().Be(4, "system, user, the assistant's tool call, the tool result");
        messages[2].GetProperty("role").GetString().Should().Be("assistant");
        messages[2].GetProperty("tool_calls")[0].GetProperty("id").GetString().Should().Be("call_1");
        messages[3].GetProperty("role").GetString().Should().Be("tool");
        messages[3].GetProperty("tool_call_id").GetString().Should().Be("call_1");
        messages[3].GetProperty("content").GetString().Should().Be("files: a, b");
    }

    // qwen3-coder through Ollama often writes its call as text (no opening <tool_call>), so tool_calls stays empty.
    private const string TextCallTurn =
        """{"choices":[{"finish_reason":"stop","message":{"role":"assistant","content":"Let me look.\n<function=inspect_package>\n<parameter=package>\nStandSure.Functional\n</parameter>\n<parameter=print>\ntrue\n</parameter>\n</function>\n</tool_call>"}}]}""";

    [Fact]
    public async Task ToolLoop_QwenTextToolCall_IsRunAsARealCall_AndFlagged()
    {
        var handler = new SequenceHandler((HttpStatusCode.OK, TextCallTurn), (HttpStatusCode.OK, FinalTurn));
        var tools = new FakeTools(new ToolResult("tree", DeliveredSkill: false));

        var response = await Client(handler).CompleteWithToolsAsync(Request, tools, TestContext.Current.CancellationToken);

        tools.Calls.Should().ContainSingle();
        tools.Calls[0].Name.Should().Be("inspect_package");
        using (var args = JsonDocument.Parse(tools.Calls[0].Arguments))
        {
            args.RootElement.GetProperty("package").GetString().Should().Be("StandSure.Functional");
            args.RootElement.GetProperty("print").GetBoolean().Should().BeTrue("literal values are parsed as JSON");
        }

        response.Text.Should().Be("final answer");
        response.ToolCalls![0].ParsedFromText.Should().BeTrue();

        using var second = JsonDocument.Parse(handler.RequestBodies[1]);
        var messages = second.RootElement.GetProperty("messages");
        messages[2].GetProperty("tool_calls")[0].GetProperty("function").GetProperty("name").GetString().Should().Be("inspect_package");
        messages[3].GetProperty("role").GetString().Should().Be("tool");
        messages[3].GetProperty("tool_call_id").GetString().Should().Be(messages[2].GetProperty("tool_calls")[0].GetProperty("id").GetString());
    }

    [Fact]
    public async Task ToolCallSwallowedByTheProvider_IsTruncatedAsToolCallLost()
    {
        // Ollama + qwen3-coder: the model opens <tool_call>, the provider fails to parse it and drops the body.
        var lost = """{"choices":[{"finish_reason":"stop","message":{"content":"I'll use a functional approach with `Result<T>` types to handle expected failures properly.<tool_call>"}}]}""";
        var handler = new SequenceHandler((HttpStatusCode.OK, lost));

        var response = await Client(handler).CompleteWithToolsAsync(Request, new FakeTools(new ToolResult("r", false)), TestContext.Current.CancellationToken);

        handler.Requests.Should().ContainSingle("nothing is resent: that would change the condition");
        response.Error.Should().BeNull();
        response.Truncated.Should().BeTrue();
        response.StopReason.Should().Be("tool_call_lost");
    }

    [Fact]
    public async Task ClosedFunctionBlockInsideFencedCode_IsNotRun()
    {
        var answer = """{"choices":[{"finish_reason":"stop","message":{"content":"Example:\n```xml\n<function=inspect_package><parameter=package>X</parameter></function>\n```\nDone."}}]}""";
        var handler = new SequenceHandler((HttpStatusCode.OK, answer));
        var tools = new FakeTools(new ToolResult("r", false));

        var response = await Client(handler).CompleteWithToolsAsync(Request, tools, TestContext.Current.CancellationToken);

        handler.Requests.Should().ContainSingle();
        tools.Calls.Should().BeEmpty();
        response.Text.Should().Contain("```xml");
    }

    [Fact]
    public async Task TextToolCall_IsIgnored_WhenNoToolsWereOffered()
    {
        var handler = new SequenceHandler((HttpStatusCode.OK, TextCallTurn));

        var response = await Client(handler).CompleteAsync(Request, TestContext.Current.CancellationToken);

        handler.Requests.Should().ContainSingle();
        response.Text.Should().Contain("<function=inspect_package>");
    }

    [Fact]
    public async Task CodeThatMentionsFunctionTags_IsNotATextToolCall()
    {
        var answer = """{"choices":[{"finish_reason":"stop","message":{"content":"```csharp\nvar s = \"<function=x>\";\n```"}}]}""";
        var handler = new SequenceHandler((HttpStatusCode.OK, answer));

        var response = await Client(handler).CompleteWithToolsAsync(Request, new FakeTools(new ToolResult("r", false)), TestContext.Current.CancellationToken);

        handler.Requests.Should().ContainSingle("an unclosed tag inside code is not a call");
        response.ToolCalls.Should().BeEmpty();
    }

    [Fact]
    public async Task ToolLoop_WithoutToolCalls_IsOneTurnWithAnEmptyCallList()
    {
        var handler = new SequenceHandler((HttpStatusCode.OK, FinalTurn));

        var response = await Client(handler).CompleteWithToolsAsync(Request, new FakeTools(new ToolResult("unused", false)), TestContext.Current.CancellationToken);

        handler.Requests.Should().ContainSingle();
        response.Text.Should().Be("final answer");
        response.ToolCalls.Should().BeEmpty("tools were offered, none were used");
    }

    [Fact]
    public async Task ToolLoop_StopsAtTheTurnCap_AsTheModelsOwnFailure_WithoutRunningTheLastCalls()
    {
        var handler = new SequenceHandler((HttpStatusCode.OK, ToolCallTurn));
        var tools = new FakeTools(new ToolResult("SKILL", DeliveredSkill: true));

        var response = await Client(handler, maxTurns: 3).CompleteWithToolsAsync(Request, tools, TestContext.Current.CancellationToken);

        handler.Requests.Should().HaveCount(3);
        response.Error.Should().BeNull();
        response.Truncated.Should().BeFalse("a model that never answers has failed; it stays in the compile rate");
        response.StopReason.Should().Be("max_tool_turns");
        response.ToolCalls.Should().HaveCount(2, "the model would never see results of calls made on the last turn");
        tools.Calls.Should().HaveCount(2);
    }

    [Fact]
    public async Task ToolLoop_HttpErrorMidway_ReturnsTheErrorAndTheCallsSoFar()
    {
        var handler = new SequenceHandler((HttpStatusCode.OK, ToolCallTurn), (HttpStatusCode.InternalServerError, "boom"));

        var response = await Client(handler).CompleteWithToolsAsync(Request, new FakeTools(new ToolResult("r", false)), TestContext.Current.CancellationToken);

        response.Error.Should().Contain("500");
        response.Text.Should().BeEmpty();
        response.ToolCalls.Should().ContainSingle();
    }

    [Fact]
    public async Task ProviderErrorBody_IsAnErrorNotAThrow()
    {
        var handler = new SequenceHandler((HttpStatusCode.OK, """{"error":{"message":"model not found"}}"""));

        var response = await Client(handler).CompleteAsync(Request, TestContext.Current.CancellationToken);

        response.Error.Should().Contain("model not found");
    }

    [Fact]
    public void Family_IsOpenAiCompatible()
    {
        Client(new SequenceHandler((HttpStatusCode.OK, FinalTurn))).Family.Should().Be("openai-compatible");
    }

    private sealed class FakeTools(ToolResult result) : IToolExecutor
    {
        public List<(string Name, string Arguments)> Calls { get; } = [];

        public IReadOnlyList<ToolDefinition> Tools { get; } =
        [
            new("inspect_package", "Inspect a package.", """{"type":"object","properties":{"package":{"type":"string"}},"required":["package"]}"""),
        ];

        public Task<ToolResult> ExecuteAsync(string name, string arguments, CancellationToken ct)
        {
            this.Calls.Add((name, arguments));
            return Task.FromResult(result);
        }
    }
}
