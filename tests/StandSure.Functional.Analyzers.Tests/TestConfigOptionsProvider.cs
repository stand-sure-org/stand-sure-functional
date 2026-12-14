namespace StandSure.Functional.Analyzers.Tests;

using System.Collections.Generic;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

/// <summary>Gives every file the same <c>.editorconfig</c> values, as one <c>[*.cs]</c> section would.</summary>
internal sealed class TestConfigOptionsProvider(IReadOnlyDictionary<string, string> values) : AnalyzerConfigOptionsProvider
{
    private readonly TestConfigOptions options = new(values);

    public override AnalyzerConfigOptions GlobalOptions => this.options;

    public static TestConfigOptionsProvider With(string key, string value) => new(new Dictionary<string, string> { [key] = value });

    public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => this.options;

    public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => this.options;
}
