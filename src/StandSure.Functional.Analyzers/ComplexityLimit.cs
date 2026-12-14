namespace StandSure.Functional.Analyzers;

using System.Globalization;

using Microsoft.CodeAnalysis.Diagnostics;

/// <summary>
/// The SSF4001 limit, read per file from <c>.editorconfig</c>. A member is flagged when its score is over the limit. A missing,
/// negative or unreadable value falls back to the default.
/// </summary>
internal static class ComplexityLimit
{
    /// <summary>Sonar's default for the same measure, so a score means the same thing in both tools.</summary>
    public const int Default = 15;

    /// <summary>The <c>.editorconfig</c> key, in the <c>dotnet_code_quality.&lt;rule&gt;.&lt;option&gt;</c> form the CA rules use.</summary>
    public const string Key = "dotnet_code_quality.SSF4001.max_cognitive_complexity";

    public static int Read(AnalyzerConfigOptions options)
    {
        if (!options.TryGetValue(Key, out var text))
        {
            return Default;
        }

        return int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : Default;
    }
}
