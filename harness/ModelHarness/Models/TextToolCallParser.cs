namespace ModelHarness.Models;

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

/// <summary>
/// Recovers tool calls a model wrote as Qwen-style text, <c>&lt;function=NAME&gt;&lt;parameter=KEY&gt;VALUE&lt;/parameter&gt;&lt;/function&gt;</c>,
/// when the provider (Ollama with qwen3-coder) did not parse them into <c>tool_calls</c>. The same recovery Qwen-Agent and
/// vLLM's qwen3_coder parser do. Only complete, closed <c>function</c> blocks count.
/// </summary>
internal static partial class TextToolCallParser
{
    /// <summary>A parsed call: tool name and its arguments as a JSON object.</summary>
    internal readonly record struct TextCall(string Name, string Arguments);

    /// <summary>The calls in <paramref name="text"/>, in order, and the prose before the first one.</summary>
    public static (IReadOnlyList<TextCall> Calls, string Preamble) Parse(string text)
    {
        // A block inside a ``` fence is an example in the answer, not a call.
        var fences = Fence().Matches(text);
        var matches = FunctionBlock().Matches(text)
            .Where(m => !fences.Any(f => m.Index >= f.Index && m.Index < f.Index + f.Length))
            .ToList();

        if (matches.Count == 0)
        {
            return ([], text);
        }

        List<TextCall> calls = [];

        foreach (var match in matches)
        {
            calls.Add(new TextCall(match.Groups["name"].Value, ToJsonObject(match.Groups["body"].Value)));
        }

        var preamble = text[..matches[0].Index].Replace("<tool_call>", string.Empty, System.StringComparison.Ordinal).Trim();
        return (calls, preamble);
    }

    /// <summary>Each parameter becomes a property; a value that is a JSON literal (true, 3, {...}) keeps its type, anything else is a string.</summary>
    private static string ToJsonObject(string body)
    {
        using var stream = new MemoryStream();

        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();

            foreach (Match parameter in Parameter().Matches(body))
            {
                var value = parameter.Groups["value"].Value.Trim();
                writer.WritePropertyName(parameter.Groups["key"].Value);

                if (IsJsonValue(value))
                {
                    using var doc = JsonDocument.Parse(value);
                    doc.RootElement.WriteTo(writer);
                }
                else
                {
                    writer.WriteStringValue(value);
                }
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static bool IsJsonValue(string value)
    {
        if (value.Length == 0 || value[0] is '"')
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(value);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>A fenced code block; an unclosed fence runs to the end of the text.</summary>
    [GeneratedRegex(@"```.*?(?:```|\z)", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex Fence();

    [GeneratedRegex(@"<function=(?<name>[A-Za-z0-9_.\-]+)>(?<body>.*?)</function>", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex FunctionBlock();

    [GeneratedRegex(@"<parameter=(?<key>[A-Za-z0-9_.\-]+)>(?<value>.*?)</parameter>", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex Parameter();
}
