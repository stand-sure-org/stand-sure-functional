namespace ModelHarness.Run;

using System;
using System.Collections.Generic;
using System.Net.Http;

using Microsoft.Extensions.Logging;

using ModelHarness.Models;

/// <summary>Builds the model clients, reading API keys through <see cref="IEnvironmentReader"/>.</summary>
public static class ClientFactory
{
    /// <summary>Local models can be slow; generous default for the Ollama <see cref="HttpClient"/>.</summary>
    public static readonly TimeSpan DefaultOllamaTimeout = TimeSpan.FromMinutes(10);

    /// <summary>Base URL of the OpenAI-compatible endpoint (a LiteLLM gateway, for example). Default: Ollama's <c>/v1</c>.</summary>
    public const string OpenAiCompatibleBaseUrlVariable = "OPENAI_COMPATIBLE_BASE_URL";

    /// <summary>Optional bearer key for the OpenAI-compatible endpoint (LiteLLM's master or virtual key).</summary>
    public const string OpenAiCompatibleKeyVariable = "OPENAI_COMPATIBLE_API_KEY";

    /// <summary>Timeout for hosted APIs.</summary>
    public static readonly TimeSpan HostedTimeout = TimeSpan.FromMinutes(5);

    /// <summary>A missing key is not an error here: the client reports it per call as a transport error.</summary>
    /// <param name="httpFactory">Creates an <see cref="HttpClient"/> with the given timeout.</param>
    public static Dictionary<string, IModelClient> Create(
        IEnvironmentReader environment,
        ILogger logger,
        Func<TimeSpan, HttpClient> httpFactory,
        TimeSpan ollamaTimeout)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(httpFactory);

        IModelClient[] clients =
        [
            new AnthropicClient(httpFactory(HostedTimeout), environment.Get(AnthropicClient.KeyVariable), logger),
            new GeminiClient(httpFactory(HostedTimeout), environment.Get(GeminiClient.KeyVariable), logger),
            new OllamaClient(httpFactory(ollamaTimeout), logger),
        ];
        var map = new Dictionary<string, IModelClient>(StringComparer.Ordinal);
        foreach (var client in clients)
        {
            map[client.Family] = client;
        }

        // A malformed gateway URL leaves out only this client; baseline and with-library runs are unaffected.
        var baseUrl = environment.Get(OpenAiCompatibleBaseUrlVariable);
        Uri? baseAddress = null;

        if (baseUrl is { Length: > 0 } && (!Uri.TryCreate(baseUrl, UriKind.Absolute, out baseAddress) || baseAddress.Scheme is not ("http" or "https")))
        {
            logger.InvalidBaseUrl(OpenAiCompatibleBaseUrlVariable);
            return map;
        }

        var openAi = new OpenAiCompatibleClient(httpFactory(ollamaTimeout), environment.Get(OpenAiCompatibleKeyVariable), logger, baseAddress);
        map[openAi.Family] = openAi;

        return map;
    }
}
