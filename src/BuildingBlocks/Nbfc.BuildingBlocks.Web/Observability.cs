using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Serilog;
using Serilog.Sinks.Grafana.Loki;

namespace Nbfc.BuildingBlocks.Web;

public static class Observability
{
    /// <summary>Serilog (console + Grafana Loki) and OpenTelemetry tracing (OTLP → Jaeger).</summary>
    public static WebApplicationBuilder AddObservability(this WebApplicationBuilder builder, string serviceName)
    {
        var config = builder.Configuration;
        var environment = builder.Environment.EnvironmentName;

        builder.Services.AddSerilog((_, lc) =>
        {
            lc.ReadFrom.Configuration(config)
                .Enrich.FromLogContext()
                .Enrich.WithProperty("Service", serviceName)
                .WriteTo.Console(outputTemplate:
                    "[{Timestamp:HH:mm:ss} {Level:u3}] {Service} {SourceContext}: {Message:lj} {CorrelationId}{NewLine}{Exception}");

            if (config["Loki:Url"] is { Length: > 0 } lokiUrl)
            {
                // Labels stay low-cardinality; trace/correlation ids remain log fields.
                lc.WriteTo.GrafanaLoki(lokiUrl,
                    labels: [new LokiLabel { Key = "service", Value = serviceName }, new LokiLabel { Key = "env", Value = environment }],
                    propertiesAsLabels: ["level"]);
            }
        });

        builder.Services.AddOpenTelemetry()
            .ConfigureResource(r => r.AddService(serviceName))
            .WithTracing(t =>
            {
                t.AddAspNetCoreInstrumentation(o => o.Filter = ctx => !ctx.Request.Path.StartsWithSegments("/health"))
                    .AddHttpClientInstrumentation()
                    .AddSource("Npgsql", "Nbfc.Messaging", "RabbitMQ.Client.Publisher", "RabbitMQ.Client.Subscriber");

                if (config["Otlp:Endpoint"] is { Length: > 0 } endpoint)
                {
                    t.AddOtlpExporter(o => o.Endpoint = new Uri(endpoint));
                }
            });

        return builder;
    }
}
