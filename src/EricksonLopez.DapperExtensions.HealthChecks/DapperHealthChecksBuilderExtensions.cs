// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace EricksonLopez.DapperExtensions.HealthChecks;

/// <summary>
/// Provides extension methods for registering Dapper database connectivity health checks on <see cref="IHealthChecksBuilder"/>.
/// </summary>
public static class DapperHealthChecksBuilderExtensions
{
    private static readonly string[] _defaultPostgreSqlTags = ["db", "postgresql", "sql"];
    private static readonly string[] _defaultSqlServerTags = ["db", "sqlserver", "sql"];
    private static readonly string[] _defaultOracleTags = ["db", "oracle", "sql"];
    private static readonly string[] _defaultMySqlTags = ["db", "mysql", "sql"];
    private static readonly string[] _defaultMariaDbTags = ["db", "mariadb", "sql"];
    private static readonly string[] _defaultSqliteTags = ["db", "sqlite", "sql"];

    /// <summary>
    /// Adds a Dapper database connectivity health check to the health checks builder.
    /// </summary>
    /// <param name="builder">The health checks builder.</param>
    /// <param name="name">The unique health check registration name.</param>
    /// <param name="connectionFactory">The factory that resolves an <see cref="IDbConnection"/> given the service provider.</param>
    /// <param name="configure">The optional action to configure health check options.</param>
    /// <param name="failureStatus">The health status reported upon probe failure. Defaults to <see cref="HealthStatus.Unhealthy"/>.</param>
    /// <param name="tags">The optional tags applied to filter health check executions.</param>
    /// <returns>The configured <see cref="IHealthChecksBuilder"/> instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> or <paramref name="connectionFactory"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or whitespace, or <see cref="DapperHealthCheckOptions.CommandText"/> is null, empty, or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="DapperHealthCheckOptions.DegradedThreshold"/> or <see cref="DapperHealthCheckOptions.Timeout"/> fails option validation.</exception>
    public static IHealthChecksBuilder AddDapperHealthCheck(
        this IHealthChecksBuilder builder,
        string name,
        Func<IServiceProvider, CancellationToken, Task<IDbConnection>> connectionFactory,
        Action<DapperHealthCheckOptions>? configure = null,
        HealthStatus? failureStatus = null,
        IEnumerable<string>? tags = null)
        => AddDapperHealthCheckCore(builder, name, connectionFactory, disposeFactoryConnection: true, configure, failureStatus, tags);

    /// <summary>
    /// Adds a Dapper database connectivity health check that resolves <see cref="IDbConnection"/> from a scoped service provider.
    /// </summary>
    /// <param name="builder">The health checks builder.</param>
    /// <param name="name">The unique health check registration name.</param>
    /// <param name="configure">The optional action to configure health check options.</param>
    /// <param name="failureStatus">The health status reported upon probe failure. Defaults to <see cref="HealthStatus.Unhealthy"/>.</param>
    /// <param name="tags">The optional tags applied to filter health check executions.</param>
    /// <returns>The configured <see cref="IHealthChecksBuilder"/> instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or whitespace, or <see cref="DapperHealthCheckOptions.CommandText"/> is null, empty, or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="DapperHealthCheckOptions.DegradedThreshold"/> or <see cref="DapperHealthCheckOptions.Timeout"/> fails option validation.</exception>
    public static IHealthChecksBuilder AddDapperHealthCheck(
        this IHealthChecksBuilder builder,
        string name,
        Action<DapperHealthCheckOptions>? configure = null,
        HealthStatus? failureStatus = null,
        IEnumerable<string>? tags = null)
        => AddDapperHealthCheckCore(
            builder,
            name,
            static (sp, _) => Task.FromResult(sp.GetRequiredService<IDbConnection>()),
            disposeFactoryConnection: false,
            configure,
            failureStatus,
            tags);

    /// <summary>
    /// Adds a PostgreSQL database connectivity health check configured with default PostgreSQL settings.
    /// </summary>
    /// <param name="builder">The health checks builder.</param>
    /// <param name="name">The unique health check registration name.</param>
    /// <param name="connectionFactory">The factory that resolves an <see cref="IDbConnection"/> given the service provider.</param>
    /// <param name="configure">The optional action to configure health check options.</param>
    /// <param name="failureStatus">The health status reported upon probe failure. Defaults to <see cref="HealthStatus.Unhealthy"/>.</param>
    /// <param name="tags">The optional tags applied to filter health check executions; defaults to <c>["db", "postgresql", "sql"]</c> when <see langword="null"/>.</param>
    /// <returns>The configured <see cref="IHealthChecksBuilder"/> instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> or <paramref name="connectionFactory"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or whitespace, or configured options are invalid.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="DapperHealthCheckOptions.DegradedThreshold"/> or <see cref="DapperHealthCheckOptions.Timeout"/> fails option validation.</exception>
    public static IHealthChecksBuilder AddPostgreSqlDapperHealthCheck(
        this IHealthChecksBuilder builder,
        string name,
        Func<IServiceProvider, CancellationToken, Task<IDbConnection>> connectionFactory,
        Action<DapperHealthCheckOptions>? configure = null,
        HealthStatus? failureStatus = null,
        IEnumerable<string>? tags = null)
        => builder.AddDapperHealthCheck(name, connectionFactory, configure, failureStatus, tags ?? _defaultPostgreSqlTags);

    /// <summary>
    /// Adds a PostgreSQL database connectivity health check resolving <see cref="IDbConnection"/> from DI.
    /// </summary>
    /// <param name="builder">The health checks builder.</param>
    /// <param name="name">The unique health check registration name.</param>
    /// <param name="configure">The optional action to configure health check options.</param>
    /// <param name="failureStatus">The health status reported upon probe failure. Defaults to <see cref="HealthStatus.Unhealthy"/>.</param>
    /// <param name="tags">The optional tags applied to filter health check executions; defaults to <c>["db", "postgresql", "sql"]</c> when <see langword="null"/>.</param>
    /// <returns>The configured <see cref="IHealthChecksBuilder"/> instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or whitespace, or configured options are invalid.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="DapperHealthCheckOptions.DegradedThreshold"/> or <see cref="DapperHealthCheckOptions.Timeout"/> fails option validation.</exception>
    public static IHealthChecksBuilder AddPostgreSqlDapperHealthCheck(
        this IHealthChecksBuilder builder,
        string name,
        Action<DapperHealthCheckOptions>? configure = null,
        HealthStatus? failureStatus = null,
        IEnumerable<string>? tags = null)
        => builder.AddDapperHealthCheck(name, configure, failureStatus, tags ?? _defaultPostgreSqlTags);

    /// <summary>
    /// Adds a Microsoft SQL Server database connectivity health check configured with default SQL Server settings.
    /// </summary>
    /// <param name="builder">The health checks builder.</param>
    /// <param name="name">The unique health check registration name.</param>
    /// <param name="connectionFactory">The factory that resolves an <see cref="IDbConnection"/> given the service provider.</param>
    /// <param name="configure">The optional action to configure health check options.</param>
    /// <param name="failureStatus">The health status reported upon probe failure. Defaults to <see cref="HealthStatus.Unhealthy"/>.</param>
    /// <param name="tags">The optional tags applied to filter health check executions; defaults to <c>["db", "sqlserver", "sql"]</c> when <see langword="null"/>.</param>
    /// <returns>The configured <see cref="IHealthChecksBuilder"/> instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> or <paramref name="connectionFactory"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or whitespace, or configured options are invalid.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="DapperHealthCheckOptions.DegradedThreshold"/> or <see cref="DapperHealthCheckOptions.Timeout"/> fails option validation.</exception>
    public static IHealthChecksBuilder AddSqlServerDapperHealthCheck(
        this IHealthChecksBuilder builder,
        string name,
        Func<IServiceProvider, CancellationToken, Task<IDbConnection>> connectionFactory,
        Action<DapperHealthCheckOptions>? configure = null,
        HealthStatus? failureStatus = null,
        IEnumerable<string>? tags = null)
        => builder.AddDapperHealthCheck(name, connectionFactory, configure, failureStatus, tags ?? _defaultSqlServerTags);

    /// <summary>
    /// Adds a Microsoft SQL Server database connectivity health check resolving <see cref="IDbConnection"/> from DI.
    /// </summary>
    /// <param name="builder">The health checks builder.</param>
    /// <param name="name">The unique health check registration name.</param>
    /// <param name="configure">The optional action to configure health check options.</param>
    /// <param name="failureStatus">The health status reported upon probe failure. Defaults to <see cref="HealthStatus.Unhealthy"/>.</param>
    /// <param name="tags">The optional tags applied to filter health check executions; defaults to <c>["db", "sqlserver", "sql"]</c> when <see langword="null"/>.</param>
    /// <returns>The configured <see cref="IHealthChecksBuilder"/> instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or whitespace, or configured options are invalid.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="DapperHealthCheckOptions.DegradedThreshold"/> or <see cref="DapperHealthCheckOptions.Timeout"/> fails option validation.</exception>
    public static IHealthChecksBuilder AddSqlServerDapperHealthCheck(
        this IHealthChecksBuilder builder,
        string name,
        Action<DapperHealthCheckOptions>? configure = null,
        HealthStatus? failureStatus = null,
        IEnumerable<string>? tags = null)
        => builder.AddDapperHealthCheck(name, configure, failureStatus, tags ?? _defaultSqlServerTags);

    /// <summary>
    /// Adds an Oracle Database connectivity health check configured with default Oracle settings (<c>SELECT 1 FROM DUAL</c>).
    /// </summary>
    /// <param name="builder">The health checks builder.</param>
    /// <param name="name">The unique health check registration name.</param>
    /// <param name="connectionFactory">The factory that resolves an <see cref="IDbConnection"/> given the service provider.</param>
    /// <param name="configure">The optional action to configure health check options.</param>
    /// <param name="failureStatus">The health status reported upon probe failure. Defaults to <see cref="HealthStatus.Unhealthy"/>.</param>
    /// <param name="tags">The optional tags applied to filter health check executions; defaults to <c>["db", "oracle", "sql"]</c> when <see langword="null"/>.</param>
    /// <returns>The configured <see cref="IHealthChecksBuilder"/> instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> or <paramref name="connectionFactory"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or whitespace, or configured options are invalid.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="DapperHealthCheckOptions.DegradedThreshold"/> or <see cref="DapperHealthCheckOptions.Timeout"/> fails option validation.</exception>
    public static IHealthChecksBuilder AddOracleDapperHealthCheck(
        this IHealthChecksBuilder builder,
        string name,
        Func<IServiceProvider, CancellationToken, Task<IDbConnection>> connectionFactory,
        Action<DapperHealthCheckOptions>? configure = null,
        HealthStatus? failureStatus = null,
        IEnumerable<string>? tags = null)
    {
        return builder.AddDapperHealthCheck(name, connectionFactory, opt =>
        {
            opt.CommandText = "SELECT 1 FROM DUAL";
            configure?.Invoke(opt);
        }, failureStatus, tags ?? _defaultOracleTags);
    }

    /// <summary>
    /// Adds an Oracle Database connectivity health check resolving <see cref="IDbConnection"/> from DI (<c>SELECT 1 FROM DUAL</c>).
    /// </summary>
    /// <param name="builder">The health checks builder.</param>
    /// <param name="name">The unique health check registration name.</param>
    /// <param name="configure">The optional action to configure health check options.</param>
    /// <param name="failureStatus">The health status reported upon probe failure. Defaults to <see cref="HealthStatus.Unhealthy"/>.</param>
    /// <param name="tags">The optional tags applied to filter health check executions; defaults to <c>["db", "oracle", "sql"]</c> when <see langword="null"/>.</param>
    /// <returns>The configured <see cref="IHealthChecksBuilder"/> instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or whitespace, or configured options are invalid.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="DapperHealthCheckOptions.DegradedThreshold"/> or <see cref="DapperHealthCheckOptions.Timeout"/> fails option validation.</exception>
    public static IHealthChecksBuilder AddOracleDapperHealthCheck(
        this IHealthChecksBuilder builder,
        string name,
        Action<DapperHealthCheckOptions>? configure = null,
        HealthStatus? failureStatus = null,
        IEnumerable<string>? tags = null)
    {
        return builder.AddDapperHealthCheck(name, opt =>
        {
            opt.CommandText = "SELECT 1 FROM DUAL";
            configure?.Invoke(opt);
        }, failureStatus, tags ?? _defaultOracleTags);
    }

    /// <summary>
    /// Adds a MySQL database connectivity health check configured with default MySQL settings.
    /// </summary>
    /// <param name="builder">The health checks builder.</param>
    /// <param name="name">The unique health check registration name.</param>
    /// <param name="connectionFactory">The factory that resolves an <see cref="IDbConnection"/> given the service provider.</param>
    /// <param name="configure">The optional action to configure health check options.</param>
    /// <param name="failureStatus">The health status reported upon probe failure. Defaults to <see cref="HealthStatus.Unhealthy"/>.</param>
    /// <param name="tags">The optional tags applied to filter health check executions; defaults to <c>["db", "mysql", "sql"]</c> when <see langword="null"/>.</param>
    /// <returns>The configured <see cref="IHealthChecksBuilder"/> instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> or <paramref name="connectionFactory"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or whitespace, or configured options are invalid.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="DapperHealthCheckOptions.DegradedThreshold"/> or <see cref="DapperHealthCheckOptions.Timeout"/> fails option validation.</exception>
    public static IHealthChecksBuilder AddMySqlDapperHealthCheck(
        this IHealthChecksBuilder builder,
        string name,
        Func<IServiceProvider, CancellationToken, Task<IDbConnection>> connectionFactory,
        Action<DapperHealthCheckOptions>? configure = null,
        HealthStatus? failureStatus = null,
        IEnumerable<string>? tags = null)
        => builder.AddDapperHealthCheck(name, connectionFactory, configure, failureStatus, tags ?? _defaultMySqlTags);

    /// <summary>
    /// Adds a MySQL database connectivity health check resolving <see cref="IDbConnection"/> from DI.
    /// </summary>
    /// <param name="builder">The health checks builder.</param>
    /// <param name="name">The unique health check registration name.</param>
    /// <param name="configure">The optional action to configure health check options.</param>
    /// <param name="failureStatus">The health status reported upon probe failure. Defaults to <see cref="HealthStatus.Unhealthy"/>.</param>
    /// <param name="tags">The optional tags applied to filter health check executions; defaults to <c>["db", "mysql", "sql"]</c> when <see langword="null"/>.</param>
    /// <returns>The configured <see cref="IHealthChecksBuilder"/> instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or whitespace, or configured options are invalid.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="DapperHealthCheckOptions.DegradedThreshold"/> or <see cref="DapperHealthCheckOptions.Timeout"/> fails option validation.</exception>
    public static IHealthChecksBuilder AddMySqlDapperHealthCheck(
        this IHealthChecksBuilder builder,
        string name,
        Action<DapperHealthCheckOptions>? configure = null,
        HealthStatus? failureStatus = null,
        IEnumerable<string>? tags = null)
        => builder.AddDapperHealthCheck(name, configure, failureStatus, tags ?? _defaultMySqlTags);

    /// <summary>
    /// Adds a MariaDB database connectivity health check configured with default MariaDB settings.
    /// </summary>
    /// <param name="builder">The health checks builder.</param>
    /// <param name="name">The unique health check registration name.</param>
    /// <param name="connectionFactory">The factory that resolves an <see cref="IDbConnection"/> given the service provider.</param>
    /// <param name="configure">The optional action to configure health check options.</param>
    /// <param name="failureStatus">The health status reported upon probe failure. Defaults to <see cref="HealthStatus.Unhealthy"/>.</param>
    /// <param name="tags">The optional tags applied to filter health check executions; defaults to <c>["db", "mariadb", "sql"]</c> when <see langword="null"/>.</param>
    /// <returns>The configured <see cref="IHealthChecksBuilder"/> instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> or <paramref name="connectionFactory"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or whitespace, or configured options are invalid.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="DapperHealthCheckOptions.DegradedThreshold"/> or <see cref="DapperHealthCheckOptions.Timeout"/> fails option validation.</exception>
    public static IHealthChecksBuilder AddMariaDbDapperHealthCheck(
        this IHealthChecksBuilder builder,
        string name,
        Func<IServiceProvider, CancellationToken, Task<IDbConnection>> connectionFactory,
        Action<DapperHealthCheckOptions>? configure = null,
        HealthStatus? failureStatus = null,
        IEnumerable<string>? tags = null)
        => builder.AddDapperHealthCheck(name, connectionFactory, configure, failureStatus, tags ?? _defaultMariaDbTags);

    /// <summary>
    /// Adds a MariaDB database connectivity health check resolving <see cref="IDbConnection"/> from DI.
    /// </summary>
    /// <param name="builder">The health checks builder.</param>
    /// <param name="name">The unique health check registration name.</param>
    /// <param name="configure">The optional action to configure health check options.</param>
    /// <param name="failureStatus">The health status reported upon probe failure. Defaults to <see cref="HealthStatus.Unhealthy"/>.</param>
    /// <param name="tags">The optional tags applied to filter health check executions; defaults to <c>["db", "mariadb", "sql"]</c> when <see langword="null"/>.</param>
    /// <returns>The configured <see cref="IHealthChecksBuilder"/> instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or whitespace, or configured options are invalid.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="DapperHealthCheckOptions.DegradedThreshold"/> or <see cref="DapperHealthCheckOptions.Timeout"/> fails option validation.</exception>
    public static IHealthChecksBuilder AddMariaDbDapperHealthCheck(
        this IHealthChecksBuilder builder,
        string name,
        Action<DapperHealthCheckOptions>? configure = null,
        HealthStatus? failureStatus = null,
        IEnumerable<string>? tags = null)
        => builder.AddDapperHealthCheck(name, configure, failureStatus, tags ?? _defaultMariaDbTags);

    /// <summary>
    /// Adds a SQLite database connectivity health check configured with default SQLite settings.
    /// </summary>
    /// <param name="builder">The health checks builder.</param>
    /// <param name="name">The unique health check registration name.</param>
    /// <param name="connectionFactory">The factory that resolves an <see cref="IDbConnection"/> given the service provider.</param>
    /// <param name="configure">The optional action to configure health check options.</param>
    /// <param name="failureStatus">The health status reported upon probe failure. Defaults to <see cref="HealthStatus.Unhealthy"/>.</param>
    /// <param name="tags">The optional tags applied to filter health check executions; defaults to <c>["db", "sqlite", "sql"]</c> when <see langword="null"/>.</param>
    /// <returns>The configured <see cref="IHealthChecksBuilder"/> instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> or <paramref name="connectionFactory"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or whitespace, or configured options are invalid.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="DapperHealthCheckOptions.DegradedThreshold"/> or <see cref="DapperHealthCheckOptions.Timeout"/> fails option validation.</exception>
    public static IHealthChecksBuilder AddSqliteDapperHealthCheck(
        this IHealthChecksBuilder builder,
        string name,
        Func<IServiceProvider, CancellationToken, Task<IDbConnection>> connectionFactory,
        Action<DapperHealthCheckOptions>? configure = null,
        HealthStatus? failureStatus = null,
        IEnumerable<string>? tags = null)
        => builder.AddDapperHealthCheck(name, connectionFactory, configure, failureStatus, tags ?? _defaultSqliteTags);

    /// <summary>
    /// Adds a SQLite database connectivity health check resolving <see cref="IDbConnection"/> from DI.
    /// </summary>
    /// <param name="builder">The health checks builder.</param>
    /// <param name="name">The unique health check registration name.</param>
    /// <param name="configure">The optional action to configure health check options.</param>
    /// <param name="failureStatus">The health status reported upon probe failure. Defaults to <see cref="HealthStatus.Unhealthy"/>.</param>
    /// <param name="tags">The optional tags applied to filter health check executions; defaults to <c>["db", "sqlite", "sql"]</c> when <see langword="null"/>.</param>
    /// <returns>The configured <see cref="IHealthChecksBuilder"/> instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or whitespace, or configured options are invalid.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="DapperHealthCheckOptions.DegradedThreshold"/> or <see cref="DapperHealthCheckOptions.Timeout"/> fails option validation.</exception>
    public static IHealthChecksBuilder AddSqliteDapperHealthCheck(
        this IHealthChecksBuilder builder,
        string name,
        Action<DapperHealthCheckOptions>? configure = null,
        HealthStatus? failureStatus = null,
        IEnumerable<string>? tags = null)
        => builder.AddDapperHealthCheck(name, configure, failureStatus, tags ?? _defaultSqliteTags);

    private static IHealthChecksBuilder AddDapperHealthCheckCore(
        IHealthChecksBuilder builder,
        string name,
        Func<IServiceProvider, CancellationToken, Task<IDbConnection>> connectionFactory,
        bool disposeFactoryConnection,
        Action<DapperHealthCheckOptions>? configure,
        HealthStatus? failureStatus,
        IEnumerable<string>? tags)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(connectionFactory);

        var options = new DapperHealthCheckOptions();
        configure?.Invoke(options);
        options.Validate();

        return builder.Add(new HealthCheckRegistration(
            name,
            sp => new DapperHealthCheck(
                async ct =>
                {
                    var scopeFactory = sp.GetService<IServiceScopeFactory>();
                    if (scopeFactory is not null)
                    {
                        AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
                        try
                        {
                            var connection = await connectionFactory(scope.ServiceProvider, ct).ConfigureAwait(false);
                            if (connection is null)
                            {
                                await scope.DisposeAsync().ConfigureAwait(false);
                                return new DapperHealthCheck.ConnectionLease(null!, scope: null, disposeConnection: false);
                            }

                            return new DapperHealthCheck.ConnectionLease(connection, scope, disposeFactoryConnection);
                        }
                        catch
                        {
                            await scope.DisposeAsync().ConfigureAwait(false);
                            throw;
                        }
                    }

                    var directConn = await connectionFactory(sp, ct).ConfigureAwait(false);
                    return new DapperHealthCheck.ConnectionLease(directConn, scope: null, disposeFactoryConnection);
                },
                options,
                sp.GetService<TimeProvider>()),
            failureStatus,
            tags));
    }
}
