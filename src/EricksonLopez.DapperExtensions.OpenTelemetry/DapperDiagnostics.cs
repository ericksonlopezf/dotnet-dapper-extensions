// Copyright © Erickson Lopez. MIT License.
using System;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Threading;

namespace EricksonLopez.DapperExtensions.OpenTelemetry;

/// <summary>
/// Provides diagnostic sources, meters, and semantic convention constants for OpenTelemetry instrumentation in Dapper extensions.
/// </summary>
public static class DapperDiagnostics
{
    /// <summary>
    /// Defines the diagnostic source name for tracing and metrics.
    /// </summary>
    public const string SourceName = "EricksonLopez.DapperExtensions";

    /// <summary>
    /// Defines the diagnostic instrumentation version.
    /// </summary>
    public const string Version = "3.0.0";

    /// <summary>
    /// Gets the shared <see cref="System.Diagnostics.ActivitySource"/> instance for distributed tracing.
    /// </summary>
    public static readonly ActivitySource ActivitySource = new(SourceName, Version);

    /// <summary>
    /// Gets the shared <see cref="System.Diagnostics.Metrics.Meter"/> instance for database metrics.
    /// </summary>
    public static readonly Meter Meter = new(SourceName, Version);

    /// <summary>
    /// Gets the histogram instrument recording the execution duration of database commands in milliseconds.
    /// </summary>
    public static readonly Histogram<double> CommandDurationHistogram = Meter.CreateHistogram<double>(
        name: "db.client.commands.duration",
        unit: "ms",
        description: "Duration of database command executions in milliseconds");

    /// <summary>
    /// Gets the counter instrument tracking the total number of executed database commands.
    /// </summary>
    public static readonly Counter<long> CommandExecutionsCounter = Meter.CreateCounter<long>(
        name: "db.client.commands.count",
        unit: "{command}",
        description: "Total count of executed database commands");

    /// <summary>
    /// Gets the counter instrument tracking the total rows affected by high-throughput bulk operations.
    /// </summary>
    public static readonly Counter<long> BulkRowsCounter = Meter.CreateCounter<long>(
        name: "db.client.bulk.rows",
        unit: "{row}",
        description: "Total rows affected by bulk operations");

    /// <summary>
    /// Gets the counter instrument tracking resilience retry executions across pipelines.
    /// </summary>
    public static readonly Counter<long> ResilienceRetriesCounter = Meter.CreateCounter<long>(
        name: "db.client.resilience.retries",
        unit: "{retry}",
        description: "Total resilience retries executed for database operations");

    /// <summary>
    /// Defines the OpenTelemetry semantic convention attribute name for the database system identifier.
    /// </summary>
    public const string TagDbSystem = "db.system";

    /// <summary>
    /// Defines the OpenTelemetry semantic convention attribute name for the database name.
    /// </summary>
    public const string TagDbName = "db.name";

    /// <summary>
    /// Defines the OpenTelemetry semantic convention attribute name for the executed database statement.
    /// </summary>
    public const string TagDbStatement = "db.statement";

    /// <summary>
    /// Defines the OpenTelemetry semantic convention attribute name for the executed database operation.
    /// </summary>
    public const string TagDbOperation = "db.operation";

    /// <summary>
    /// Defines the OpenTelemetry semantic convention attribute name for the number of rows affected.
    /// </summary>
    public const string TagDbRowsAffected = "db.rows_affected";

    private static DapperOpenTelemetryOptions _options = new();

    /// <summary>
    /// Gets or sets the active configuration options for OpenTelemetry instrumentation.
    /// </summary>
    public static DapperOpenTelemetryOptions Options
    {
        get => Volatile.Read(ref _options);
        set => Volatile.Write(ref _options, value is null ? new DapperOpenTelemetryOptions() : CloneOptions(value));
    }

    /// <summary>
    /// Defines the OpenTelemetry semantic convention attribute name for the database server address.
    /// </summary>
    public const string TagServerAddress = "server.address";

    /// <summary>
    /// Defines the OpenTelemetry semantic convention attribute name for the error classification type.
    /// </summary>
    public const string TagErrorType = "error.type";

    /// <summary>
    /// Records a resilience retry execution in <see cref="ResilienceRetriesCounter"/> when metrics are enabled.
    /// </summary>
    /// <param name="dbSystem">The optional database system identifier tag.</param>
    /// <param name="retryCount">The number of retries to record. Defaults to 1.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="retryCount"/> is negative.</exception>
    public static void RecordResilienceRetry(string? dbSystem = null, long retryCount = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(retryCount);

        if (retryCount == 0 || !Options.EnableMetrics || !ResilienceRetriesCounter.Enabled)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(dbSystem))
        {
            ResilienceRetriesCounter.Add(retryCount, new System.Collections.Generic.KeyValuePair<string, object?>(TagDbSystem, dbSystem));
        }
        else
        {
            ResilienceRetriesCounter.Add(retryCount);
        }
    }

    private static DapperOpenTelemetryOptions CloneOptions(DapperOpenTelemetryOptions source)
        => new()
        {
            CaptureSqlStatements = source.CaptureSqlStatements,
            EnableMetrics = source.EnableMetrics,
            MaxStatementLength = source.MaxStatementLength
        };
}
