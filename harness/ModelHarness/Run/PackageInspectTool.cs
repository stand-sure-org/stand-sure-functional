namespace ModelHarness.Run;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using ModelHarness.Models;

/// <summary>
/// The with-skill tool, <c>inspect_package</c>: <c>dotnet-inspect package</c> on the locally packed library, the way an
/// agent with dotnet-inspect would look at a referenced package. Only the referenced package resolves; it maps to the
/// local <c>.nupkg</c>, so a run needs no network.
/// </summary>
/// <remarks>
/// The description lists the sections dotnet-inspect itself reports, Skills among them, without pointing at it: whether the
/// model goes looking is what with-skill measures. Bad arguments come back as <c>error: ...</c> text, never as a throw.
/// </remarks>
public sealed class PackageInspectTool(
    string packageId,
    string nupkgPath,
    IPackageInspector inspector,
    string skillName = "stand-sure-functional") : IToolExecutor
{
    public const string ToolName = "inspect_package";

    /// <summary>Cap on text sent back (the packaged skill is about 9 KB).</summary>
    public const int MaxOutputChars = 16_000;

    private const string Truncation = "\n[output truncated]";

    private static readonly string[] Sections =
    [
        "Audit: Findings", "Dependencies", "Dependency Hierarchy", "Ecosystem Dependencies", "Files", "Licenses", "Manifest",
        "Nuspec", "Package Info", "README", "Signals", "Signature", "Skills", "SourceLink: Availability", "SourceLink: Files",
        "SourceLink: Integrity", "SourceLink: Missing Files", "Target Frameworks",
    ];

    public IReadOnlyList<ToolDefinition> Tools { get; } =
    [
        new(ToolName,
            "Runs `dotnet-inspect package <package> [-S <section>] [--print]` on a NuGet package this project references. "
            + "With no section it prints a short package tree. Sections: " + string.Join(", ", Sections) + ". "
            + "--print prints the one document behind a single matching section row.",
            """
            {"type":"object","properties":{
              "package":{"type":"string","description":"Package id, e.g. Contoso.Widgets"},
              "section":{"type":"string","description":"Optional section name (-S), e.g. Files"},
              "print":{"type":"boolean","description":"Optional: print the document behind the selected row (--print)"}},
             "required":["package"]}
            """),
    ];

    public async Task<ToolResult> ExecuteAsync(string name, string arguments, CancellationToken ct)
    {
        if (!string.Equals(name, ToolName, StringComparison.Ordinal))
        {
            return Error($"unknown tool '{name}'; the only tool is {ToolName}");
        }

        if (!TryParse(arguments, out var package, out var section, out var print, out var problem))
        {
            return Error(problem);
        }

        if (!string.Equals(package, packageId, StringComparison.OrdinalIgnoreCase))
        {
            return new ToolResult($"Package '{package}' not found. This project references {packageId}.", false);
        }

        List<string> argv = [nupkgPath];

        if (section is not null)
        {
            if (!IsSafeSection(section))
            {
                return Error($"invalid section '{section}'");
            }

            argv.Add("-S");
            argv.Add(section);
        }

        if (print)
        {
            argv.Add("--print");
        }

        var output = await inspector.InspectAsync(argv, ct).ConfigureAwait(false);
        var text = output.Text.Length > MaxOutputChars ? output.Text[..MaxOutputChars] + Truncation : output.Text;
        var delivered = output.Succeeded && text.Contains($"name: {skillName}", StringComparison.Ordinal);
        return new ToolResult(text, delivered);
    }

    private static ToolResult Error(string message) => new($"error: {message}", false);

    /// <summary>Section names are words, spaces, ':' , '*' and ','; never an option (leading '-') or anything shell-like.</summary>
    private static bool IsSafeSection(string section) =>
        section.Length is > 0 and <= 64
        && !section.StartsWith('-')
        && section.All(c => char.IsLetterOrDigit(c) || c is ' ' or ':' or '*' or ',' or '-');

    private static bool TryParse(string arguments, out string package, out string? section, out bool print, out string problem)
    {
        package = string.Empty;
        section = null;
        print = false;
        problem = string.Empty;

        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(arguments) ? "{}" : arguments);
            var root = doc.RootElement;

            if (root.ValueKind != JsonValueKind.Object)
            {
                problem = "arguments must be a JSON object";
                return false;
            }

            if (!root.TryGetProperty("package", out var p) || p.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(p.GetString()))
            {
                problem = "'package' is required";
                return false;
            }

            package = p.GetString()!.Trim();

            if (root.TryGetProperty("section", out var s) && s.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(s.GetString()))
            {
                section = s.GetString()!.Trim();
            }

            print = root.TryGetProperty("print", out var pr) && pr.ValueKind == JsonValueKind.True;
            return true;
        }
        catch (JsonException)
        {
            problem = "arguments are not valid JSON";
            return false;
        }
    }
}
