// Copyright © Erickson Lopez. MIT License.

namespace EricksonLopez.DapperExtensions.DependencyInjection;

/// <summary>
/// Defines canonical keyed-service identifiers used to register and resolve provider-specific
/// resilience pipelines and transient error detectors in <see cref="Microsoft.Extensions.DependencyInjection.IServiceCollection"/>.
/// </summary>
public static class DapperServiceKeys
{
    /// <summary>
    /// Keyed service identifier for PostgreSQL (<c>"postgresql"</c>).
    /// </summary>
    public const string PostgreSql = "postgresql";

    /// <summary>
    /// Keyed service identifier for Microsoft SQL Server (<c>"sqlserver"</c>).
    /// </summary>
    public const string SqlServer = "sqlserver";

    /// <summary>
    /// Keyed service identifier for MySQL (<c>"mysql"</c>).
    /// </summary>
    public const string MySql = "mysql";

    /// <summary>
    /// Keyed service identifier for MariaDB (<c>"mariadb"</c>).
    /// </summary>
    public const string MariaDb = "mariadb";

    /// <summary>
    /// Keyed service identifier for SQLite (<c>"sqlite"</c>).
    /// </summary>
    public const string Sqlite = "sqlite";

    /// <summary>
    /// Keyed service identifier for Oracle Database (<c>"oracle"</c>).
    /// </summary>
    public const string Oracle = "oracle";
}
