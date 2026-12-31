# Observability: StandSure.Functional

When something in your service starts failing, the first questions are which failure, how often, and in which request.
StandSure.Functional answers all three without any code from you: each `Error` is counted when it is created and marked
on the trace that was running at the time.

It is a library, so it has no process of its own. It uses only the BCL (`ActivitySource` and `Meter`), and your app
decides what to collect and where to send it.

- **Service name (`service.name`):** your app's. The library's `ActivitySource` and `Meter` are both named `StandSure.Functional`.
- **Health endpoint:** N/A, library.
- **Log location:** N/A. The library writes no logs.

```mermaid
flowchart LR
    E["Error created<br/>(factory, Try, failed check)"] --> C["Counter<br/>functional.failures"]
    E --> V["Event on the current span<br/>functional.failure"]
    M["Map, Bind, Match, ...<br/>runs your delegate"] --> S["Span named after the method"]
    C --> O["Your OpenTelemetry setup"]
    V --> O
    S --> O
    O --> B["Prometheus, Tempo, or any other backend"]
```

## Turn it on

Nothing is collected until you subscribe. In an app that uses `OpenTelemetry.Extensions.Hosting` and the OTLP exporter:

```csharp
builder.Services.AddOpenTelemetry()
    .WithMetrics(metrics => metrics.AddMeter("StandSure.Functional").AddOtlpExporter())
    .WithTracing(tracing => tracing.AddSource("StandSure.Functional").AddOtlpExporter());
```

For a console app, see [`samples/StandSure.Functional.Samples`](../samples/StandSure.Functional.Samples/Program.cs). It
runs three failing scenarios and exports them to a local collector: `dotnet run --project samples/StandSure.Functional.Samples`.

You can subscribe to either one alone. With only the meter, you get the counts and no library spans. Failure events don't
need the library's source: they go on whatever span is current, so they appear on your own spans too.

With no subscriber, a method that would start a span costs one listener check.

## Configuration

| Setting | Default | Purpose |
| --- | --- | --- |
| `AppContext` switch `StandSure.Functional.EmitErrorDetails` | off | Adds each error's message and metadata to its events, and to `Error.ToString()` |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | your exporter's default | Read by the OpenTelemetry exporter in your app, not by this library |

Messages and metadata can hold personal data, so they stay out of telemetry until you turn the switch on:

```csharp
AppContext.SetSwitch("StandSure.Functional.EmitErrorDetails", true);
```

## Emitted metrics

| Metric | Type | Unit | Tags | Meaning |
| --- | --- | --- | --- | --- |
| `functional.failures` | counter | `{failure}` | `error.kind`, `error.code` | Root failures, one per `Error` created |

A failure counts once, however far it travels. Returning the same `Error` through three layers, wrapping it, or
collecting it with others adds nothing, so `Combine` of three failures counts three. Two errors are never counted:
one read back from JSON, and the placeholder inside `default(Result<T>)`.

`error.kind` is one of `Validation`, `NotFound`, `Conflict`, `Unauthorized`, `Forbidden`, `Unavailable` or `Unexpected`.
`error.code` is the code you gave the error. **Keep codes constant.** `user.not_found` is one series, but
`$"user.{id}.not_found"` is a new series for every user. Put ids and values in `Metadata`.

These codes come from the library itself:

| Code | Kind | What happened |
| --- | --- | --- |
| `exception.unhandled` | `Unexpected` | `Try` or `Error.FromException` turned an exception into a failure |
| `result.ensure_failed` | `Validation` | `Ensure` failed and you gave it no error of your own |
| `result.null_delegate`, `result.null_task`, `result.null_source` | `Unexpected` | A null reached the library: a bug in the calling code |
| `try.async_delegate` | `Unexpected` | `Try.Run` was given an async delegate; use `Try.RunAsync` |

## Emitted trace events

Each is added to the current span, with `error.kind` and `error.code`:

| Event | When | Extra tag |
| --- | --- | --- |
| `functional.failure` | A root failure was created. The counter goes up at the same moment | |
| `functional.failure.wrapped` | `Error.Wrap` added context to an error | `error.inner.code` |
| `functional.failure.grouped` | One error was created to hold several (`Combine`, `Traverse`, `Error.Validation` with child errors) | `error.errors.count` |

With `EmitErrorDetails` on, each also carries `error.message` and one `error.metadata.<key>` per metadata entry.

## Emitted spans

Every method that runs your delegate starts a span named after itself:

- On `Result<T>`: `Match`, `Map`, `Bind`, `MapError`, `Ensure`, `Tap`, `TapError`
- On `Option<T>`: `Match`, `Map`, `Bind`, `Filter`, `ToResult`
- On `Task<Result<T>>`: `MatchAsync`, `MapAsync`, `BindAsync`, `MapErrorAsync`, `EnsureAsync`, `TapAsync`, `TapErrorAsync`
- Elsewhere: `Traverse`, `Try.Run` (`Run`), `Try.RunAsync` (`RunAsync`)

These spans carry no tags and **no error status**, because the library did its job even when your delegate reported a
failure. A trace view that only highlights failed spans won't show them, so search by event instead. While you subscribe
to them, a failure created inside your delegate lands on that library span, not on its parent.

A long chain makes many short spans. If that is more than you want, subscribe to the meter only, or sample.

## Quick debug queries

**PromQL.** With the usual Prometheus naming, the counter becomes `functional_failures_total` and its tags `error_kind`
and `error_code`:

```promql
# Which failures are happening most?
topk(10, sum by (error_code) (rate(functional_failures_total[5m])))

# Is a dependency down, or did something throw?
sum by (error_kind, error_code) (rate(functional_failures_total{error_kind=~"Unavailable|Unexpected"}[5m]))

# Are we calling the library wrongly? This should stay at zero.
sum(increase(functional_failures_total{error_code=~"result.null_.*|try.async_delegate"}[1h]))
```

**TraceQL** (Grafana Tempo). Find the requests behind a code:

```traceql
{ event:name = "functional.failure" && event.error.code = "user.not_found" }
```

**LogQL.** The library writes no logs, but an `Error` you log prints its kind and code:

```logql
{service_name="<your-service>"} |= "Code = user.not_found"
```

## The short version

1. Subscribe to `StandSure.Functional`: `AddMeter` for counts, `AddSource` for spans.
2. Graph `functional_failures_total` by `error_code`. Alert on the kinds `Unavailable` and `Unexpected`, since
   `Validation` and `NotFound` are often normal traffic.
3. Keep error codes constant, and turn on `EmitErrorDetails` only where messages may leave the process.
