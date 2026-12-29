// Copyright © Erickson Lopez. MIT License.
using System;
using System.Threading;

namespace EricksonLopez.DapperExtensions.HealthChecks;

/// <summary>
/// Represents configuration options for database connectivity health checks.
/// </summary>
public sealed class DapperHealthCheckOptions
{
    /// <summary>
    /// Gets or sets the SQL probe query used to verify database connectivity and readiness.
    /// </summary>
    /// <value>A non-empty SQL query string. The default is <c>"SELECT 1;"</c>.</value>
    public string CommandText { get; set; } = "SELECT 1;";

    /// <summary>
    /// Gets or sets the latency threshold beyond which the database response is flagged as <see cref="Microsoft.Extensions.Diagnostics.HealthChecks.HealthStatus.Degraded"/>.
    /// </summary>
    /// <value>A non-negative <see cref="TimeSpan"/> latency threshold. The default is <c>500</c> milliseconds.</value>
    public TimeSpan DegradedThreshold { get; set; } = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// Gets or sets the timeout duration for the health check query execution.
    /// </summary>
    /// <value>A positive <see cref="TimeSpan"/> timeout or <see cref="System.Threading.Timeout.InfiniteTimeSpan"/>. The default is <c>5</c> seconds.</value>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Gets or sets a value indicating whether raw exception messages are included in <see cref="Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Description"/>.
    /// </summary>
    /// <value><see langword="true"/> to include exception messages in probe failure descriptions; <see langword="false"/> to suppress raw error details for unauthenticated callers. The default is <see langword="true"/>.</value>
    public bool IncludeExceptionDetails { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether connections created by a custom connection factory are disposed after each probe.
    /// </summary>
    /// <value><see langword="true"/> to dispose connections after each probe; <see langword="false"/> when a custom factory returns a shared or singleton connection. The default is <see langword="true"/>.</value>
    public bool DisposeConnection { get; set; } = true;

    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(CommandText))
        {
            throw new ArgumentException("Health check CommandText cannot be null, empty, or whitespace.", nameof(CommandText));
        }

        if (DegradedThreshold < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(DegradedThreshold), DegradedThreshold, "DegradedThreshold cannot be negative.");
        }

        if (Timeout <= TimeSpan.Zero && Timeout != System.Threading.Timeout.InfiniteTimeSpan)
        {
            throw new ArgumentOutOfRangeException(nameof(Timeout), Timeout, "Timeout must be greater than TimeSpan.Zero or Timeout.InfiniteTimeSpan.");
        }
    }
}
