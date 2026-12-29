// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace EricksonLopez.DapperExtensions.HealthChecks;

/// <summary>
/// Provides a database health check that validates connectivity by executing a lightweight query via Dapper.
/// </summary>
public sealed class DapperHealthCheck : IHealthCheck
{
    internal readonly struct ConnectionLease
    {
        public ConnectionLease(IDbConnection connection, AsyncServiceScope? scope, bool disposeConnection)
        {
            Connection = connection;
            Scope = scope;
            DisposeConnection = disposeConnection;
        }

        public IDbConnection Connection { get; }

        public AsyncServiceScope? Scope { get; }

        public bool DisposeConnection { get; }
    }

    internal static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IDbConnection, IDisposable> ScopedConnections = new();

    private readonly Func<CancellationToken, Task<ConnectionLease>> _leaseFactory;
    private readonly DapperHealthCheckOptions _options;
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="DapperHealthCheck"/> class.
    /// </summary>
    /// <param name="connectionFactory">The asynchronous factory that supplies an open or openable database connection.</param>
    /// <param name="options">The optional health check configuration parameters.</param>
    /// <param name="timeProvider">The optional time provider for time virtualization.</param>
    /// <exception cref="ArgumentNullException"><paramref name="connectionFactory"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><see cref="DapperHealthCheckOptions.CommandText"/> is null, empty, or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="DapperHealthCheckOptions.DegradedThreshold"/> is negative, or <see cref="DapperHealthCheckOptions.Timeout"/> is non-positive and not <see cref="System.Threading.Timeout.InfiniteTimeSpan"/>.</exception>
    public DapperHealthCheck(
        Func<CancellationToken, Task<IDbConnection>> connectionFactory,
        DapperHealthCheckOptions? options = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);

        _options = options ?? new DapperHealthCheckOptions();
        _options.Validate();
        _timeProvider = timeProvider ?? TimeProvider.System;
        _leaseFactory = async ct =>
        {
            var conn = await connectionFactory(ct).ConfigureAwait(false);
            return new ConnectionLease(conn, scope: null, disposeConnection: true);
        };
    }

    internal DapperHealthCheck(
        Func<CancellationToken, Task<ConnectionLease>> leaseFactory,
        DapperHealthCheckOptions options,
        TimeProvider? timeProvider)
    {
        ArgumentNullException.ThrowIfNull(leaseFactory);
        ArgumentNullException.ThrowIfNull(options);

        options.Validate();
        _leaseFactory = leaseFactory;
        _options = options;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    /// Executes the database health probe query and returns a <see cref="HealthCheckResult"/> reflecting connectivity, latency, or failure details.
    /// </summary>
    /// <param name="context">The health check execution context providing registration settings such as failure status.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests during the probe.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous probe operation. The task result contains
    /// a <see cref="HealthCheckResult"/> indicating <see cref="HealthStatus.Healthy"/>, <see cref="HealthStatus.Degraded"/>, or the configured failure status.
    /// </returns>
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        ITimer? timeoutTimer = null;
        if (_options.Timeout != Timeout.InfiniteTimeSpan)
        {
            timeoutTimer = _timeProvider.CreateTimer(
                static state =>
                {
                    try
                    {
                        ((CancellationTokenSource)state!).Cancel();
                    }
                    catch (ObjectDisposedException)
                    {
                    }
                },
                cts,
                _options.Timeout,
                Timeout.InfiniteTimeSpan);
        }

        var startTimestamp = _timeProvider.GetTimestamp();
        ConnectionLease lease = default;
        IDbConnection? connection = null;
        bool openedByUs = false;

        var failureStatus = context?.Registration?.FailureStatus ?? HealthStatus.Unhealthy;

        try
        {
            lease = await _leaseFactory(cts.Token).ConfigureAwait(false);
            connection = lease.Connection ?? throw new InvalidOperationException("The health check connection factory returned null.");

            var initialState = connection.State;
            if (initialState == ConnectionState.Broken)
            {
                if (connection is DbConnection brokenDbConn)
                {
                    await brokenDbConn.CloseAsync().ConfigureAwait(false);
                }
                else
                {
                    connection.Close();
                }

                initialState = ConnectionState.Closed;
            }

            if (initialState != ConnectionState.Open)
            {
                if (connection is DbConnection dbConn)
                {
                    await dbConn.OpenAsync(cts.Token).ConfigureAwait(false);
                }
                else
                {
                    cts.Token.ThrowIfCancellationRequested();
                    connection.Open();
                }

                openedByUs = true;
            }

            int commandTimeoutSeconds = _options.Timeout == Timeout.InfiniteTimeSpan
                ? 0
                : (int)Math.Clamp(Math.Ceiling(_options.Timeout.TotalSeconds), 1d, int.MaxValue);

            var command = new CommandDefinition(
                _options.CommandText,
                commandTimeout: commandTimeoutSeconds,
                cancellationToken: cts.Token);

            await connection.ExecuteScalarAsync(command).ConfigureAwait(false);

            var latency = _timeProvider.GetElapsedTime(startTimestamp);
            var data = new Dictionary<string, object>
            {
                ["latency_ms"] = latency.TotalMilliseconds,
                ["database"] = connection.Database ?? string.Empty
            };

            if (latency >= _options.DegradedThreshold)
            {
                return HealthCheckResult.Degraded(
                    description: $"Database response latency ({latency.TotalMilliseconds:F1}ms) exceeded degraded threshold ({_options.DegradedThreshold.TotalMilliseconds:F1}ms).",
                    data: data);
            }

            return HealthCheckResult.Healthy(
                description: $"Database probe succeeded in {latency.TotalMilliseconds:F1}ms.",
                data: data);
        }
        catch (OperationCanceledException ex)
        {
            var isCallerCancelled = cancellationToken.IsCancellationRequested;
            return new HealthCheckResult(
                failureStatus,
                description: $"Database health probe timed out after {_options.Timeout.TotalSeconds}s.",
                exception: isCallerCancelled || !cts.IsCancellationRequested ? ex : null,
                data: new Dictionary<string, object>
                {
                    ["cancelled_by_caller"] = isCallerCancelled,
                    ["latency_ms"] = _timeProvider.GetElapsedTime(startTimestamp).TotalMilliseconds
                });
        }
        catch (Exception ex)
        {
            var description = _options.IncludeExceptionDetails
                ? $"Database health probe failed: {ex.Message}"
                : "Database health probe failed.";

            return new HealthCheckResult(
                failureStatus,
                description: description,
                exception: ex,
                data: new Dictionary<string, object>
                {
                    ["latency_ms"] = _timeProvider.GetElapsedTime(startTimestamp).TotalMilliseconds
                });
        }
        finally
        {
            if (timeoutTimer is not null)
            {
                await timeoutTimer.DisposeAsync().ConfigureAwait(false);
            }

            IDisposable? legacyScope = null;
            if (connection is not null && ScopedConnections.TryGetValue(connection, out legacyScope))
            {
                ScopedConnections.Remove(connection);
            }

            if (connection is not null)
            {
                if (lease.DisposeConnection && _options.DisposeConnection)
                {
                    if (connection is IAsyncDisposable asyncDisposable)
                    {
                        await asyncDisposable.DisposeAsync().ConfigureAwait(false);
                    }
                    else
                    {
                        connection.Dispose();
                    }
                }
                else if (openedByUs && connection.State != ConnectionState.Closed)
                {
                    try
                    {
                        if (connection is DbConnection dbConn)
                        {
                            await dbConn.CloseAsync().ConfigureAwait(false);
                        }
                        else
                        {
                            connection.Close();
                        }
                    }
                    catch (Exception ex) when (ex is DbException or InvalidOperationException or ObjectDisposedException)
                    {
                        System.Diagnostics.Debug.WriteLine(ex.ToString());
                    }
                }
            }

            if (lease.Scope is AsyncServiceScope asyncServiceScope)
            {
                await asyncServiceScope.DisposeAsync().ConfigureAwait(false);
            }

            if (legacyScope is IAsyncDisposable asyncLegacyScope)
            {
                await asyncLegacyScope.DisposeAsync().ConfigureAwait(false);
            }
            else
            {
                legacyScope?.Dispose();
            }
        }
    }
}
