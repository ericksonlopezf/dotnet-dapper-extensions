// Copyright © Erickson Lopez. MIT License.

namespace EricksonLopez.DapperExtensions.OpenTelemetry;

/// <summary>
/// Represents configuration options for OpenTelemetry instrumentation in Dapper extensions.
/// </summary>
public sealed class DapperOpenTelemetryOptions
{
    /// <summary>
    /// Gets or sets a value indicating whether raw SQL statements should be included in activity tags.
    /// </summary>
    /// <value><see langword="true"/> to record SQL statement tags on activities; otherwise, <see langword="false"/>. The default is <see langword="true"/>.</value>
    public bool CaptureSqlStatements { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether metrics recording is enabled.
    /// </summary>
    /// <value><see langword="true"/> to emit OpenTelemetry metrics; otherwise, <see langword="false"/>. The default is <see langword="true"/>.</value>
    public bool EnableMetrics { get; set; } = true;

    /// <summary>
    /// Gets or sets the maximum length of captured SQL statements before truncation.
    /// </summary>
    /// <value>A character count specifying the truncation limit for recorded SQL statements. The default is <c>4096</c> characters.</value>
    public int MaxStatementLength { get; set; } = 4096;
}
