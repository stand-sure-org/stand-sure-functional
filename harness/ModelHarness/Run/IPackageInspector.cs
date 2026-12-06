namespace ModelHarness.Run;

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

/// <summary>Runs <c>dotnet-inspect package</c> with the given arguments (the first is the package). Never throws except on cancellation.</summary>
public interface IPackageInspector
{
    Task<InspectorOutput> InspectAsync(IReadOnlyList<string> arguments, CancellationToken ct);
}
