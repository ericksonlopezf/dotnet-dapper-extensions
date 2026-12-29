// Copyright © Erickson Lopez. MIT License.
using System;
using EricksonLopez.DapperExtensions.Resilience;
using EricksonLopez.DapperExtensions.TypeHandlers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace EricksonLopez.DapperExtensions.DependencyInjection;

/// <summary>
/// Provides extension methods for configuring Dapper extensions services on an <see cref="IServiceCollection"/>.
/// </summary>
public static class DapperExtensionsServiceCollectionExtensions
{
    /// <summary>
    /// Adds Dapper extensions services to the specified service collection.
    /// </summary>
    /// <param name="services">The service collection to configure.</param>
    /// <param name="configure">An optional action to configure options.</param>
    /// <returns>The configured service collection.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><see cref="DapperExtensionsOptions.DefaultProviderKey"/> is non-whitespace and does not match a supported provider key in <see cref="DapperServiceKeys"/>.</exception>
    public static IServiceCollection AddDapperExtensions(
        this IServiceCollection services,
        Action<DapperExtensionsOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        var options = new DapperExtensionsOptions();
        configure?.Invoke(options);

        if (options.RegisterStandardTypeHandlers)
        {
            services.AddDapperTypeHandlers();
        }

        if (options.RegisterTransientErrorDetectors)
        {
            services.AddDapperTransientErrorDetectors();
        }

        if (!string.IsNullOrWhiteSpace(options.DefaultProviderKey))
        {
            var detector = ResolveDetectorByKey(options.DefaultProviderKey);
            services.AddSingleton<ISqlTransientErrorDetector>(detector);
        }

        if (options.RegisterResiliencePipelines)
        {
            services.AddDapperResiliencePipelines();
        }

        return services;
    }

    /// <summary>
    /// Registers standard Dapper type handlers (<see cref="DateOnly"/> and <see cref="TimeOnly"/>) into Dapper's runtime mapping registry.
    /// </summary>
    /// <remarks>
    /// Dapper maintains type handlers in a process-global static registry (<c>SqlMapper</c>); calling this method mutates global state immediately.
    /// </remarks>
    /// <param name="services">The service collection.</param>
    /// <returns>The configured service collection.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> is <see langword="null"/>.</exception>
    public static IServiceCollection AddDapperTypeHandlers(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        DapperTypeHandlerRegistrar.RegisterStandardHandlers();
        return services;
    }

    /// <summary>
    /// Registers provider-specific transient error detector singletons into the service collection
    /// by concrete type, via <see cref="ISqlTransientErrorDetector"/> enumerable registration, and as keyed services using <see cref="DapperServiceKeys"/>.
    /// </summary>
    /// <remarks>
    /// In multi-provider applications, resolve either the concrete detector type (e.g. <see cref="PostgreSqlTransientErrorDetector"/>)
    /// or a keyed <see cref="ISqlTransientErrorDetector"/> using <see cref="DapperServiceKeys"/> rather than an unkeyed single <see cref="ISqlTransientErrorDetector"/>.
    /// </remarks>
    /// <param name="services">The service collection.</param>
    /// <returns>The configured service collection.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> is <see langword="null"/>.</exception>
    public static IServiceCollection AddDapperTransientErrorDetectors(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<SqlServerTransientErrorDetector>(_ => SqlServerTransientErrorDetector.Default);
        services.TryAddSingleton<PostgreSqlTransientErrorDetector>(_ => PostgreSqlTransientErrorDetector.Default);
        services.TryAddSingleton<MySqlTransientErrorDetector>(_ => MySqlTransientErrorDetector.Default);
        services.TryAddSingleton<SqliteTransientErrorDetector>(_ => SqliteTransientErrorDetector.Default);
        services.TryAddSingleton<OracleTransientErrorDetector>(_ => OracleTransientErrorDetector.Default);

        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISqlTransientErrorDetector, SqlServerTransientErrorDetector>(_ => SqlServerTransientErrorDetector.Default));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISqlTransientErrorDetector, PostgreSqlTransientErrorDetector>(_ => PostgreSqlTransientErrorDetector.Default));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISqlTransientErrorDetector, MySqlTransientErrorDetector>(_ => MySqlTransientErrorDetector.Default));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISqlTransientErrorDetector, SqliteTransientErrorDetector>(_ => SqliteTransientErrorDetector.Default));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISqlTransientErrorDetector, OracleTransientErrorDetector>(_ => OracleTransientErrorDetector.Default));

        services.TryAddKeyedSingleton<ISqlTransientErrorDetector>(DapperServiceKeys.SqlServer, (_, _) => SqlServerTransientErrorDetector.Default);
        services.TryAddKeyedSingleton<ISqlTransientErrorDetector>(DapperServiceKeys.PostgreSql, (_, _) => PostgreSqlTransientErrorDetector.Default);
        services.TryAddKeyedSingleton<ISqlTransientErrorDetector>(DapperServiceKeys.MySql, (_, _) => MySqlTransientErrorDetector.Default);
        services.TryAddKeyedSingleton<ISqlTransientErrorDetector>(DapperServiceKeys.MariaDb, (_, _) => MySqlTransientErrorDetector.Default);
        services.TryAddKeyedSingleton<ISqlTransientErrorDetector>(DapperServiceKeys.Sqlite, (_, _) => SqliteTransientErrorDetector.Default);
        services.TryAddKeyedSingleton<ISqlTransientErrorDetector>(DapperServiceKeys.Oracle, (_, _) => OracleTransientErrorDetector.Default);

        return services;
    }

    /// <summary>
    /// Registers shared keyed singleton <see cref="EricksonLopez.Resilience.IResiliencePipeline"/> instances
    /// in the service collection (keyed by <see cref="DapperServiceKeys"/>) so retry and circuit breaker state is shared across requests.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The configured service collection.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> is <see langword="null"/>.</exception>
    public static IServiceCollection AddDapperResiliencePipelines(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddKeyedSingleton<EricksonLopez.Resilience.IResiliencePipeline>(
            DapperServiceKeys.PostgreSql,
            (sp, _) => SqlResilienceDefaults.ForPostgreSqlWithCircuitBreakerPipeline(sp.GetService<TimeProvider>()));
        services.TryAddKeyedSingleton<EricksonLopez.Resilience.IResiliencePipeline>(
            DapperServiceKeys.SqlServer,
            (sp, _) => SqlResilienceDefaults.ForSqlServerWithCircuitBreakerPipeline(sp.GetService<TimeProvider>()));
        services.TryAddKeyedSingleton<EricksonLopez.Resilience.IResiliencePipeline>(
            DapperServiceKeys.MySql,
            (sp, _) => SqlResilienceDefaults.ForMySqlWithCircuitBreakerPipeline(sp.GetService<TimeProvider>()));
        services.TryAddKeyedSingleton<EricksonLopez.Resilience.IResiliencePipeline>(
            DapperServiceKeys.MariaDb,
            (sp, _) => SqlResilienceDefaults.ForMySqlWithCircuitBreakerPipeline(sp.GetService<TimeProvider>()));
        services.TryAddKeyedSingleton<EricksonLopez.Resilience.IResiliencePipeline>(
            DapperServiceKeys.Sqlite,
            (sp, _) => SqlResilienceDefaults.ForSqliteWithCircuitBreakerPipeline(sp.GetService<TimeProvider>()));
        services.TryAddKeyedSingleton<EricksonLopez.Resilience.IResiliencePipeline>(
            DapperServiceKeys.Oracle,
            (sp, _) => SqlResilienceDefaults.ForOracleWithCircuitBreakerPipeline(sp.GetService<TimeProvider>()));

        return services;
    }

    private static ISqlTransientErrorDetector ResolveDetectorByKey(string providerKey)
    {
        return providerKey.Trim().ToLowerInvariant() switch
        {
            DapperServiceKeys.PostgreSql => PostgreSqlTransientErrorDetector.Default,
            DapperServiceKeys.SqlServer => SqlServerTransientErrorDetector.Default,
            DapperServiceKeys.MySql => MySqlTransientErrorDetector.Default,
            DapperServiceKeys.MariaDb => MySqlTransientErrorDetector.Default,
            DapperServiceKeys.Sqlite => SqliteTransientErrorDetector.Default,
            DapperServiceKeys.Oracle => OracleTransientErrorDetector.Default,
            _ => throw new ArgumentException(
                $"Unsupported provider key '{providerKey}'. Use one of the constants in {nameof(DapperServiceKeys)}.",
                nameof(providerKey))
        };
    }
}
