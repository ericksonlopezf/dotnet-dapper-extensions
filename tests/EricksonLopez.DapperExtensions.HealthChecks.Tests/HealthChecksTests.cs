// Copyright © Erickson Lopez. MIT License.
using System;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.DapperExtensions.Testing.Common;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace EricksonLopez.DapperExtensions.HealthChecks.Tests;

public sealed class HealthChecksTests
{
    private static readonly string[] _customTags = ["custom_tag"];
    private static readonly string[] _customPgTags = ["custom_pg"];
    private static readonly string[] _customSqlServerTags = ["custom_sqlserver"];
    private static readonly string[] _customOracleTags = ["custom_oracle"];
    private static readonly string[] _customMySqlTags = ["custom_mysql"];
    private static readonly string[] _customSqliteTags = ["custom_sqlite"];

    private static readonly string[] _defaultPgExpected = ["db", "postgresql", "sql"];
    private static readonly string[] _defaultSqlServerExpected = ["db", "sqlserver", "sql"];
    private static readonly string[] _defaultOracleExpected = ["db", "oracle", "sql"];
    private static readonly string[] _defaultMySqlExpected = ["db", "mysql", "sql"];
    private static readonly string[] _defaultSqliteExpected = ["db", "sqlite", "sql"];

#nullable disable
    private sealed class NonDbConnection : IDbConnection
    {
        public bool WasOpened { get; private set; }
        public bool WasDisposed { get; private set; }
        public string DatabaseValue { get; set; }

        public string ConnectionString { get; set; } = string.Empty;
        public int ConnectionTimeout => 30;
        public string Database => DatabaseValue;
        public ConnectionState State { get; set; } = ConnectionState.Closed;

        public IDbTransaction BeginTransaction() => throw new NotImplementedException();
        public IDbTransaction BeginTransaction(IsolationLevel il) => throw new NotImplementedException();
        public void ChangeDatabase(string databaseName) => throw new NotImplementedException();
        public void Close() => State = ConnectionState.Closed;
        public IDbCommand CreateCommand()
        {
            var cmd = Substitute.For<IDbCommand>();
            var paramCol = Substitute.For<IDataParameterCollection>();
            cmd.Parameters.Returns(paramCol);
            cmd.ExecuteScalar().Returns(1);
            return cmd;
        }

        public void Open()
        {
            WasOpened = true;
            State = ConnectionState.Open;
        }

        public void Dispose()
        {
            WasDisposed = true;
        }
    }
#nullable restore

    [Fact]
    public void DapperHealthCheckOptions_DefaultValues_And_Setters()
    {
        var options = new DapperHealthCheckOptions();

        options.CommandText.Should().Be("SELECT 1;");
        options.DegradedThreshold.Should().Be(TimeSpan.FromMilliseconds(500));
        options.Timeout.Should().Be(TimeSpan.FromSeconds(5));

        options.CommandText = "SELECT 42;";
        options.DegradedThreshold = TimeSpan.FromSeconds(1);
        options.Timeout = TimeSpan.FromSeconds(10);

        options.CommandText.Should().Be("SELECT 42;");
        options.DegradedThreshold.Should().Be(TimeSpan.FromSeconds(1));
        options.Timeout.Should().Be(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void DapperHealthCheck_Constructor_Guards()
    {
        Func<CancellationToken, Task<IDbConnection>> nullFactory = null!;
        var act = () => new DapperHealthCheck(nullFactory);
        act.Should().Throw<ArgumentNullException>().WithParameterName("connectionFactory");

        var check = new DapperHealthCheck(ct => Task.FromResult<IDbConnection>(new SqliteConnection("Data Source=:memory:")));
        check.Should().NotBeNull();
    }

    [Fact]
    public async Task CheckHealthAsync_ReturnsHealthy_WhenQuerySucceedsWithinThreshold()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var check = new DapperHealthCheck(
            ct => Task.FromResult<IDbConnection>(connection),
            new DapperHealthCheckOptions
            {
                CommandText = "SELECT 1;",
                DegradedThreshold = TimeSpan.FromSeconds(10)
            });

        var context = new HealthCheckContext();
        var result = await check.CheckHealthAsync(context, CancellationToken.None);

        result.Status.Should().Be(HealthStatus.Healthy);
        result.Description.Should().StartWith("Database probe succeeded in ");
        result.Description.Should().EndWith("ms.");
        result.Data.Should().ContainKey("latency_ms");
        result.Data.Should().ContainKey("database");
        result.Data["database"].Should().Be("main");
    }

    [Fact]
    public async Task CheckHealthAsync_WithNullDatabaseName_SetsEmptyStringInData()
    {
        var fakeConn = new TestAdoConnection { CustomDatabase = null! };
        fakeConn.SetState(ConnectionState.Open);
        var check = new DapperHealthCheck(
            ct => Task.FromResult<IDbConnection>(fakeConn),
            new DapperHealthCheckOptions { DegradedThreshold = TimeSpan.FromSeconds(10) });

        var context = new HealthCheckContext();
        var result = await check.CheckHealthAsync(context, CancellationToken.None);

        result.Status.Should().Be(HealthStatus.Healthy);
        result.Data["database"].Should().Be(string.Empty);
    }

    [Fact]
    public async Task CheckHealthAsync_ReturnsDegraded_WhenLatencyExceedsThreshold()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var check = new DapperHealthCheck(
            ct => Task.FromResult<IDbConnection>(connection),
            new DapperHealthCheckOptions
            {
                CommandText = "SELECT 1;",
                DegradedThreshold = TimeSpan.Zero
            });

        var context = new HealthCheckContext();
        var result = await check.CheckHealthAsync(context, CancellationToken.None);

        result.Status.Should().Be(HealthStatus.Degraded);
        result.Description.Should().StartWith("Database response latency (");
        result.Description.Should().Contain("exceeded degraded threshold (0.0ms).");
        result.Data.Should().ContainKey("latency_ms");
        result.Data.Should().ContainKey("database");
    }

    [Fact]
    public async Task CheckHealthAsync_OpensClosedDbConnection_Asynchronously()
    {
        var fakeConn = new TestAdoConnection(initialState: ConnectionState.Closed);

        var check = new DapperHealthCheck(
            ct => Task.FromResult<IDbConnection>(fakeConn),
            new DapperHealthCheckOptions());

        var context = new HealthCheckContext();
        var result = await check.CheckHealthAsync(context, CancellationToken.None);

        result.Status.Should().Be(HealthStatus.Healthy);
        fakeConn.Spy.WasOpenAsyncCalled.Should().BeTrue();
        fakeConn.Spy.WasDisposeAsyncCalled.Should().BeTrue();
    }

    [Fact]
    public async Task CheckHealthAsync_OpensClosedNonDbConnection_Synchronously()
    {
        var nonDbConn = new NonDbConnection { DatabaseValue = "NonDb", State = ConnectionState.Closed };

        var check = new DapperHealthCheck(
            ct => Task.FromResult<IDbConnection>(nonDbConn),
            new DapperHealthCheckOptions());

        var context = new HealthCheckContext();
        var result = await check.CheckHealthAsync(context, CancellationToken.None);

        nonDbConn.WasOpened.Should().BeTrue();
        nonDbConn.WasDisposed.Should().BeTrue();
        result.Status.Should().Be(HealthStatus.Unhealthy);
        result.Description.Should().Contain("Async operations require use of a DbConnection");
    }

    [Fact]
    public async Task CheckHealthAsync_WhenConnectionAlreadyOpen_DoesNotCallOpen()
    {
        var fakeConn = new TestAdoConnection(initialState: ConnectionState.Open);

        var check = new DapperHealthCheck(
            ct => Task.FromResult<IDbConnection>(fakeConn),
            new DapperHealthCheckOptions());

        var context = new HealthCheckContext();
        var result = await check.CheckHealthAsync(context, CancellationToken.None);

        result.Status.Should().Be(HealthStatus.Healthy);
        fakeConn.Spy.WasOpenAsyncCalled.Should().BeFalse();
    }

    [Fact]
    public async Task CheckHealthAsync_ReturnsUnhealthy_WhenFactoryThrowsException()
    {
        var expectedEx = new InvalidOperationException("Connection pool exhausted");
        var check = new DapperHealthCheck(
            ct => Task.FromException<IDbConnection>(expectedEx),
            new DapperHealthCheckOptions());

        var context = new HealthCheckContext();
        var result = await check.CheckHealthAsync(context, CancellationToken.None);

        result.Status.Should().Be(HealthStatus.Unhealthy);
        result.Description.Should().Be("Database health probe failed: Connection pool exhausted");
        result.Exception.Should().BeSameAs(expectedEx);
        result.Data.Should().ContainKey("latency_ms");
    }

    [Fact]
    public async Task CheckHealthAsync_ReturnsUnhealthy_WhenTimedOutOrCancelled()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var check = new DapperHealthCheck(
            ct =>
            {
                ct.ThrowIfCancellationRequested();
                return Task.FromResult<IDbConnection>(new TestAdoConnection());
            },
            new DapperHealthCheckOptions
            {
                Timeout = TimeSpan.FromSeconds(5)
            });

        var context = new HealthCheckContext();
        var result = await check.CheckHealthAsync(context, cts.Token);

        result.Status.Should().Be(HealthStatus.Unhealthy);
        result.Description.Should().Be("Database health probe timed out after 5s.");
    }

    [Fact]
    public async Task CheckHealthAsync_WhenLatencyEqualsDegradedThreshold_ReturnsDegraded()
    {
        var fakeTime = new FakeTimeProvider { AutoTriggerDelays = false };
        var fakeConn = new TestAdoConnection(initialState: ConnectionState.Open);

        var check = new DapperHealthCheck(
            ct =>
            {
                fakeTime.Advance(TimeSpan.FromMilliseconds(500));
                return Task.FromResult<IDbConnection>(fakeConn);
            },
            new DapperHealthCheckOptions
            {
                DegradedThreshold = TimeSpan.FromMilliseconds(500)
            },
            fakeTime);

        var context = new HealthCheckContext();
        var result = await check.CheckHealthAsync(context, CancellationToken.None);

        result.Status.Should().Be(HealthStatus.Degraded);
        result.Description.Should().Contain("exceeded degraded threshold");
    }

    [Fact]
    public void AddDapperHealthCheck_InvalidArguments_ThrowsArgumentException()
    {
        IHealthChecksBuilder nullBuilder = null!;
        var services = new ServiceCollection();
        var builder = services.AddHealthChecks();

        var act1 = () => nullBuilder.AddDapperHealthCheck("test", (sp, ct) => Task.FromResult<IDbConnection>(null!));
        act1.Should().Throw<ArgumentNullException>().WithParameterName("builder");

        var act2 = () => builder.AddDapperHealthCheck(null!, (sp, ct) => Task.FromResult<IDbConnection>(null!));
        act2.Should().Throw<ArgumentNullException>().WithParameterName("name");

        var act3 = () => builder.AddDapperHealthCheck("   ", (sp, ct) => Task.FromResult<IDbConnection>(null!));
        act3.Should().Throw<ArgumentException>().WithParameterName("name");

        var act4 = () => builder.AddDapperHealthCheck("test", null!);
        act4.Should().Throw<ArgumentNullException>().WithParameterName("connectionFactory");
    }

    [Fact]
    public async Task AddDapperHealthCheck_ValidFactory_RegistersAndExecutesHealthCheck()
    {
        var services = new ServiceCollection();
        var builder = services.AddHealthChecks();

        builder.AddDapperHealthCheck(
            "custom_sql",
            (sp, ct) => Task.FromResult<IDbConnection>(new TestAdoConnection(initialState: ConnectionState.Closed)),
            configure: opts =>
            {
                opts.CommandText = "SELECT 99;";
                opts.DegradedThreshold = TimeSpan.FromSeconds(3);
            },
            failureStatus: HealthStatus.Degraded,
            tags: _customTags);

        var spyFactoryConn = new TestAdoConnection(initialState: ConnectionState.Closed);
        builder.AddDapperHealthCheck("factory_dispose", (sp, ct) => Task.FromResult<IDbConnection>(spyFactoryConn));

        var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value;

        var registration = options.Registrations.Single(r => r.Name == "custom_sql");
        registration.FailureStatus.Should().Be(HealthStatus.Degraded);
        registration.Tags.Should().Contain("custom_tag");

        var healthCheck = registration.Factory(provider);
        var result = await healthCheck.CheckHealthAsync(new HealthCheckContext(), CancellationToken.None);
        result.Status.Should().Be(HealthStatus.Healthy);

        var disposeReg = options.Registrations.Single(r => r.Name == "factory_dispose");
        var disposeRes = await disposeReg.Factory(provider).CheckHealthAsync(new HealthCheckContext { Registration = disposeReg });
        disposeRes.Status.Should().Be(HealthStatus.Healthy);
        spyFactoryConn.Spy.WasDisposeAsyncCalled.Should().BeTrue();
    }

    [Fact]
    public void AddPostgreSqlDapperHealthCheck_RegistersWithDefaultTags_AndAllowsOverrides()
    {
        var services = new ServiceCollection();
        var builder = services.AddHealthChecks();

        builder.AddPostgreSqlDapperHealthCheck("pg_default", (sp, ct) => Task.FromResult<IDbConnection>(null!));
        builder.AddPostgreSqlDapperHealthCheck(
            "pg_custom",
            (sp, ct) => Task.FromResult<IDbConnection>(null!),
            tags: _customPgTags);

        var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value;

        var defaultReg = options.Registrations.Single(r => r.Name == "pg_default");
        defaultReg.Tags.Should().BeEquivalentTo(_defaultPgExpected);

        var customReg = options.Registrations.Single(r => r.Name == "pg_custom");
        customReg.Tags.Should().BeEquivalentTo(_customPgTags);
    }

    [Fact]
    public void AddSqlServerDapperHealthCheck_RegistersWithDefaultTags_AndAllowsOverrides()
    {
        var services = new ServiceCollection();
        var builder = services.AddHealthChecks();

        builder.AddSqlServerDapperHealthCheck("sqlserver_default", (sp, ct) => Task.FromResult<IDbConnection>(null!));
        builder.AddSqlServerDapperHealthCheck(
            "sqlserver_custom",
            (sp, ct) => Task.FromResult<IDbConnection>(null!),
            tags: _customSqlServerTags);

        var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value;

        var defaultReg = options.Registrations.Single(r => r.Name == "sqlserver_default");
        defaultReg.Tags.Should().BeEquivalentTo(_defaultSqlServerExpected);

        var customReg = options.Registrations.Single(r => r.Name == "sqlserver_custom");
        customReg.Tags.Should().BeEquivalentTo(_customSqlServerTags);
    }

    [Fact]
    public async Task AddOracleDapperHealthCheck_RegistersWithDefaultQueryAndTags_AndAllowsOverrides()
    {
        var services = new ServiceCollection();
        var builder = services.AddHealthChecks();

        DapperHealthCheckOptions? defaultCapturedOptions = null;
        builder.AddOracleDapperHealthCheck(
            "oracle_default",
            (sp, ct) => Task.FromResult<IDbConnection>(new SqliteConnection("Data Source=:memory:")),
            configure: opt => defaultCapturedOptions = opt);

        DapperHealthCheckOptions? customCapturedOptions = null;
        builder.AddOracleDapperHealthCheck(
            "oracle_custom",
            (sp, ct) => Task.FromResult<IDbConnection>(new SqliteConnection("Data Source=:memory:")),
            configure: opt =>
            {
                customCapturedOptions = opt;
                opt.CommandText = "SELECT 1;";
            },
            tags: _customOracleTags);

        var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value;

        var defaultReg = options.Registrations.Single(r => r.Name == "oracle_default");
        defaultReg.Tags.Should().BeEquivalentTo(_defaultOracleExpected);
        defaultCapturedOptions.Should().NotBeNull();
        defaultCapturedOptions!.CommandText.Should().Be("SELECT 1 FROM DUAL");

        var customReg = options.Registrations.Single(r => r.Name == "oracle_custom");
        customReg.Tags.Should().BeEquivalentTo(_customOracleTags);
        customCapturedOptions.Should().NotBeNull();
        customCapturedOptions!.CommandText.Should().Be("SELECT 1;");

        var check = customReg.Factory(provider);
        var result = await check.CheckHealthAsync(new HealthCheckContext(), CancellationToken.None);
        result.Status.Should().Be(HealthStatus.Healthy);
    }

    [Fact]
    public async Task AddMySqlDapperHealthCheck_RegistersWithDefaultTags_AndAllowsOverrides()
    {
        var services = new ServiceCollection();
        var builder = services.AddHealthChecks();

        builder.AddMySqlDapperHealthCheck("mysql_default", (sp, ct) => Task.FromResult<IDbConnection>(new SqliteConnection("Data Source=:memory:")));
        builder.AddMySqlDapperHealthCheck(
            "mysql_custom",
            (sp, ct) => Task.FromResult<IDbConnection>(new SqliteConnection("Data Source=:memory:")),
            tags: _customMySqlTags);

        var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value;

        var defaultReg = options.Registrations.Single(r => r.Name == "mysql_default");
        defaultReg.Tags.Should().BeEquivalentTo(_defaultMySqlExpected);

        var check = defaultReg.Factory(provider);
        var result = await check.CheckHealthAsync(new HealthCheckContext(), CancellationToken.None);
        result.Status.Should().Be(HealthStatus.Healthy);

        var customReg = options.Registrations.Single(r => r.Name == "mysql_custom");
        customReg.Tags.Should().BeEquivalentTo(_customMySqlTags);
    }

    [Fact]
    public async Task AddSqliteDapperHealthCheck_RegistersWithDefaultTags_AndAllowsOverrides()
    {
        var services = new ServiceCollection();
        var builder = services.AddHealthChecks();

        builder.AddSqliteDapperHealthCheck("sqlite_default", (sp, ct) => Task.FromResult<IDbConnection>(new SqliteConnection("Data Source=:memory:")));
        builder.AddSqliteDapperHealthCheck(
            "sqlite_custom",
            (sp, ct) => Task.FromResult<IDbConnection>(new SqliteConnection("Data Source=:memory:")),
            tags: _customSqliteTags);

        var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value;

        var defaultReg = options.Registrations.Single(r => r.Name == "sqlite_default");
        defaultReg.Tags.Should().BeEquivalentTo(_defaultSqliteExpected);

        var check = defaultReg.Factory(provider);
        var result = await check.CheckHealthAsync(new HealthCheckContext(), CancellationToken.None);
        result.Status.Should().Be(HealthStatus.Healthy);

        var customReg = options.Registrations.Single(r => r.Name == "sqlite_custom");
        customReg.Tags.Should().BeEquivalentTo(_customSqliteTags);
    }

    [Fact]
    public async Task AddProviderDapperHealthChecks_ValidFactories_ExecuteSuccessfully()
    {
        var services = new ServiceCollection();
        var builder = services.AddHealthChecks();

        builder.AddPostgreSqlDapperHealthCheck("pg_exec", (sp, ct) => Task.FromResult<IDbConnection>(new SqliteConnection("Data Source=:memory:")));
        builder.AddSqlServerDapperHealthCheck("sqlserver_exec", (sp, ct) => Task.FromResult<IDbConnection>(new SqliteConnection("Data Source=:memory:")));

        var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value;

        var pgReg = options.Registrations.Single(r => r.Name == "pg_exec");
        var pgCheck = pgReg.Factory(provider);
        var pgResult = await pgCheck.CheckHealthAsync(new HealthCheckContext(), CancellationToken.None);
        pgResult.Status.Should().Be(HealthStatus.Healthy);

        var sqlServerReg = options.Registrations.Single(r => r.Name == "sqlserver_exec");
        var sqlServerCheck = sqlServerReg.Factory(provider);
        var sqlServerResult = await sqlServerCheck.CheckHealthAsync(new HealthCheckContext(), CancellationToken.None);
        sqlServerResult.Status.Should().Be(HealthStatus.Healthy);
    }

    [Fact]
    public void AddProviderDapperHealthChecks_InvalidArguments_ThrowsArgumentException()
    {
        IHealthChecksBuilder nullBuilder = null!;
        var services = new ServiceCollection();
        var builder = services.AddHealthChecks();
        Func<IServiceProvider, CancellationToken, Task<IDbConnection>> nullFactory = null!;

        var act1 = () => nullBuilder.AddDapperHealthCheck("db", (sp, ct) => Task.FromResult<IDbConnection>(null!));
        act1.Should().Throw<ArgumentNullException>().WithParameterName("builder");

        var act2 = () => builder.AddDapperHealthCheck(null!, (sp, ct) => Task.FromResult<IDbConnection>(null!));
        act2.Should().Throw<ArgumentNullException>().WithParameterName("name");

        var act3 = () => builder.AddDapperHealthCheck("   ", (sp, ct) => Task.FromResult<IDbConnection>(null!));
        act3.Should().Throw<ArgumentException>().WithParameterName("name");

        var act4 = () => builder.AddDapperHealthCheck("db", nullFactory);
        act4.Should().Throw<ArgumentNullException>().WithParameterName("connectionFactory");

        // Specific provider guards
        var actPg = () => builder.AddPostgreSqlDapperHealthCheck(null!, (sp, ct) => Task.FromResult<IDbConnection>(null!));
        actPg.Should().Throw<ArgumentNullException>().WithParameterName("name");

        var actSqlServer = () => builder.AddSqlServerDapperHealthCheck(null!, (sp, ct) => Task.FromResult<IDbConnection>(null!));
        actSqlServer.Should().Throw<ArgumentNullException>().WithParameterName("name");

        var actMySql = () => builder.AddMySqlDapperHealthCheck(null!, (sp, ct) => Task.FromResult<IDbConnection>(null!));
        actMySql.Should().Throw<ArgumentNullException>().WithParameterName("name");

        var actSqlite = () => builder.AddSqliteDapperHealthCheck(null!, (sp, ct) => Task.FromResult<IDbConnection>(null!));
        actSqlite.Should().Throw<ArgumentNullException>().WithParameterName("name");

        var actOracle = () => builder.AddOracleDapperHealthCheck(null!, (sp, ct) => Task.FromResult<IDbConnection>(null!));
        actOracle.Should().Throw<ArgumentNullException>().WithParameterName("name");
    }

    [Fact]
    public async Task CheckHealthAsync_ReturnsUnhealthy_WhenProbeTimesOut()
    {
        var options = new DapperHealthCheckOptions
        {
            Timeout = TimeSpan.FromMilliseconds(50)
        };
        var check = new DapperHealthCheck(
            async ct =>
            {
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
                return Substitute.For<IDbConnection>();
            },
            options);

        var context = new HealthCheckContext();
        using var testCts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var result = await check.CheckHealthAsync(context, testCts.Token);
        sw.Stop();

        sw.ElapsedMilliseconds.Should().BeLessThan(1000);
        result.Status.Should().Be(HealthStatus.Unhealthy);
        result.Description.Should().Contain("Database health probe timed out after");
    }

    [Fact]
    public async Task CheckHealthAsync_RespectsRegistrationFailureStatus_OnExceptionAndTimeout()
    {
        var registration = new HealthCheckRegistration(
            "degraded_on_failure",
            _ => Substitute.For<IHealthCheck>(),
            failureStatus: HealthStatus.Degraded,
            tags: null);
        var context = new HealthCheckContext { Registration = registration };

        var failingCheck = new DapperHealthCheck(
            _ => Task.FromException<IDbConnection>(new InvalidOperationException("DB down")),
            new DapperHealthCheckOptions());

        var failResult = await failingCheck.CheckHealthAsync(context, CancellationToken.None);
        failResult.Status.Should().Be(HealthStatus.Degraded);

        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var cancelCheck = new DapperHealthCheck(
            ct =>
            {
                ct.ThrowIfCancellationRequested();
                return Task.FromResult<IDbConnection>(new TestAdoConnection());
            },
            new DapperHealthCheckOptions());

        var cancelResult = await cancelCheck.CheckHealthAsync(context, cts.Token);
        cancelResult.Status.Should().Be(HealthStatus.Degraded);
        cancelResult.Data["cancelled_by_caller"].Should().Be(true);
        cancelResult.Exception.Should().BeAssignableTo<OperationCanceledException>();
    }

    [Fact]
    public async Task AddDapperHealthCheck_ParameterlessOverload_ResolvesScopedIDbConnection_AndDisposesScopeAfterProbe()
    {
        TestAdoConnection? createdConnection = null;
        var services = new ServiceCollection();
        services.AddScoped<IDbConnection>(_ =>
        {
            createdConnection = new TestAdoConnection(initialState: ConnectionState.Closed);
            return createdConnection;
        });

        services.AddHealthChecks()
            .AddDapperHealthCheck("scoped_db");

        using var provider = services.BuildServiceProvider(validateScopes: true);
        var options = provider.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value;
        var registration = options.Registrations.Single(r => r.Name == "scoped_db");

        var check = registration.Factory(provider);
        var result = await check.CheckHealthAsync(new HealthCheckContext { Registration = registration }, CancellationToken.None);

        result.Status.Should().Be(HealthStatus.Healthy);
        createdConnection.Should().NotBeNull();
        createdConnection!.Spy.WasOpenAsyncCalled.Should().BeTrue();
        createdConnection.Spy.WasDisposeAsyncCalled.Should().BeTrue();
    }

    private sealed class AsyncOnlyDisposableResource : IAsyncDisposable
    {
        public bool DisposedAsync { get; private set; }

        public ValueTask DisposeAsync()
        {
            DisposedAsync = true;
            return ValueTask.CompletedTask;
        }
    }

    [Fact]
    public async Task ForensicRegression_SingletonConnectionNotDestroyed_AsyncScopeSupported_MariaDbAndOptionsValidated()
    {
        // 1. Singleton SQLite :memory: connection survives concurrent health probes without being disposed!
        await using var singletonSqlite = new SqliteConnection("Data Source=:memory:");
        await singletonSqlite.OpenAsync();
        await Dapper.SqlMapper.ExecuteAsync(singletonSqlite, "CREATE TABLE keep_alive (Id INT); INSERT INTO keep_alive VALUES (42);");

        AsyncOnlyDisposableResource? lastAsyncResource = null;
        var services = new ServiceCollection();
        services.AddSingleton<IDbConnection>(singletonSqlite);
        services.AddScoped<AsyncOnlyDisposableResource>(_ =>
        {
            lastAsyncResource = new AsyncOnlyDisposableResource();
            return lastAsyncResource;
        });

        services.AddHealthChecks()
            .AddSqliteDapperHealthCheck("sqlite_singleton")
            .AddMariaDbDapperHealthCheck("mariadb_scoped", async (sp, ct) =>
            {
                _ = sp.GetRequiredService<AsyncOnlyDisposableResource>();
                await Task.Yield();
                return (IDbConnection)new SqliteConnection("Data Source=:memory:");
            });

        await using var provider = services.BuildServiceProvider(validateScopes: true);
        var hcOptions = provider.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value;

        var sqliteReg = hcOptions.Registrations.Single(r => r.Name == "sqlite_singleton");
        var sqliteCheck = sqliteReg.Factory(provider);
        var parallelResults = await Task.WhenAll(
            Enumerable.Range(0, 8).Select(_ => sqliteCheck.CheckHealthAsync(new HealthCheckContext { Registration = sqliteReg })));

        parallelResults.Should().OnlyContain(r => r.Status == HealthStatus.Healthy);
        singletonSqlite.State.Should().Be(ConnectionState.Open);
        (await Dapper.SqlMapper.ExecuteScalarAsync<int>(singletonSqlite, "SELECT Id FROM keep_alive")).Should().Be(42);

        // 2. MariaDB check tags & IAsyncDisposable-only scoped service disposed cleanly via CreateAsyncScope
        var mariaReg = hcOptions.Registrations.Single(r => r.Name == "mariadb_scoped");
        mariaReg.Tags.Should().BeEquivalentTo(["db", "mariadb", "sql"]);
        var mariaResult = await mariaReg.Factory(provider).CheckHealthAsync(new HealthCheckContext { Registration = mariaReg });
        mariaResult.Status.Should().Be(HealthStatus.Healthy);
        lastAsyncResource.Should().NotBeNull();
        lastAsyncResource!.DisposedAsync.Should().BeTrue();

        // 3. Invalid options validation (Timeout <= 0, DegradedThreshold < 0, empty CommandText)
        var actBadTimeout = () => new DapperHealthCheck(_ => Task.FromResult<IDbConnection>(singletonSqlite), new DapperHealthCheckOptions { Timeout = TimeSpan.Zero });
        actBadTimeout.Should().Throw<ArgumentOutOfRangeException>().WithMessage("*Timeout must be greater than TimeSpan.Zero or Timeout.InfiniteTimeSpan.*");

        var actBadDegraded = () => new DapperHealthCheck(_ => Task.FromResult<IDbConnection>(singletonSqlite), new DapperHealthCheckOptions { DegradedThreshold = TimeSpan.FromMilliseconds(-1) });
        actBadDegraded.Should().Throw<ArgumentOutOfRangeException>().WithMessage("*DegradedThreshold cannot be negative.*");

        var actBadSql = () => new DapperHealthCheck(_ => Task.FromResult<IDbConnection>(singletonSqlite), new DapperHealthCheckOptions { CommandText = "  " });
        actBadSql.Should().Throw<ArgumentException>().WithMessage("*Health check CommandText cannot be null, empty, or whitespace.*");

        // 4. IncludeExceptionDetails = false redacts raw exception message from Description
        var redactedCheck = new DapperHealthCheck(
            _ => Task.FromException<IDbConnection>(new InvalidOperationException("password=supersecret on 10.0.0.5")),
            new DapperHealthCheckOptions { IncludeExceptionDetails = false });
        var redactedResult = await redactedCheck.CheckHealthAsync(new HealthCheckContext());
        redactedResult.Status.Should().Be(HealthStatus.Unhealthy);
        redactedResult.Description.Should().Be("Database health probe failed.");
        redactedResult.Description.Should().NotContain("supersecret");
    }

    private sealed class FixedTimeProvider(long stepTicks) : TimeProvider
    {
        private long _ticks = TimeSpan.TicksPerSecond * 10;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp()
        {
            long current = _ticks;
            _ticks += stepTicks;
            return current;
        }
    }

#nullable disable
    private sealed class NullDatabaseConnection : IDbConnection
    {
        public int CloseCalls { get; private set; }
        public int OpenCalls { get; private set; }
        public int DisposeCalls { get; private set; }
        public int LastCommandTimeout { get; private set; } = -1;
        public string LastCommandText { get; private set; } = string.Empty;
        public ConnectionState State { get; set; } = ConnectionState.Closed;
        public string ConnectionString { get; set; } = string.Empty;
        public int ConnectionTimeout => 30;
        public string Database => null;

        public IDbTransaction BeginTransaction() => throw new NotImplementedException();
        public IDbTransaction BeginTransaction(IsolationLevel il) => throw new NotImplementedException();
        public void ChangeDatabase(string databaseName) => throw new NotImplementedException();
        public void Close() { CloseCalls++; State = ConnectionState.Closed; }
        public void Open() { OpenCalls++; State = ConnectionState.Open; }
        public void Dispose() => DisposeCalls++;
        public IDbCommand CreateCommand()
        {
            var cmd = Substitute.For<IDbCommand>();
            cmd.Parameters.Returns(Substitute.For<IDataParameterCollection>());
            cmd.When(c => c.CommandTimeout = Arg.Any<int>()).Do(ci => LastCommandTimeout = ci.Arg<int>());
            cmd.When(c => c.CommandText = Arg.Any<string>()).Do(ci => LastCommandText = ci.Arg<string>());
            cmd.ExecuteScalar().Returns(1);
            return cmd;
        }
    }
#nullable enable

    [Fact]
    public async Task CheckHealthAsync_NullArgumentsBrokenNonDbInfiniteTimeoutExactDegradedThresholdAndSyncClose_BehaveAsContracted()
    {
        var actNullFactory = () => new DapperHealthCheck(null!);
        actNullFactory.Should().Throw<ArgumentNullException>().WithParameterName("connectionFactory");

        var nullOptsCheck = new DapperHealthCheck(_ => Task.FromResult<IDbConnection>(new TestAdoConnection()), options: null, timeProvider: null);
        (await nullOptsCheck.CheckHealthAsync(new HealthCheckContext())).Status.Should().Be(HealthStatus.Healthy);

        // Null returned from connection factory throws InvalidOperationException caught as Unhealthy
        var nullConnCheck = new DapperHealthCheck(_ => Task.FromResult<IDbConnection>(null!));
        var nullConnRes = await nullConnCheck.CheckHealthAsync(new HealthCheckContext());
        nullConnRes.Status.Should().Be(HealthStatus.Unhealthy);
        nullConnRes.Exception.Should().BeOfType<InvalidOperationException>()
            .Which.Message.Should().Be("The health check connection factory returned null.");

        // Exact boundary latency == DegradedThreshold -> Degraded; InfiniteTimeSpan -> CommandTimeout = 0 (CommandTimeoutSpyConnection)
        var exactConn = new CommandTimeoutSpyConnection();
        var exactServices = new ServiceCollection();
        exactServices.AddSingleton<TimeProvider>(new FixedTimeProvider(TimeSpan.FromMilliseconds(250).Ticks));
        exactServices.AddHealthChecks().AddDapperHealthCheck(
            "exact_threshold",
            (_, _) => Task.FromResult<IDbConnection>(exactConn),
            opts =>
            {
                opts.Timeout = Timeout.InfiniteTimeSpan;
                opts.DegradedThreshold = TimeSpan.FromMilliseconds(250);
                opts.DisposeConnection = true;
            });

        await using var exactSp = exactServices.BuildServiceProvider();
        var exactReg = exactSp.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations.Single(r => r.Name == "exact_threshold");
        var exactRes = await exactReg.Factory(exactSp).CheckHealthAsync(new HealthCheckContext { Registration = exactReg });
        exactRes.Status.Should().Be(HealthStatus.Degraded);
        exactConn.LastCommandTimeout.Should().Be(0);

        // Non-DbConnection Broken -> sync Close + sync Open + sync Dispose; Closed + DisposeConnection=false -> sync Close without Dispose
        var brokenNonDb = new NullDatabaseConnection { State = ConnectionState.Broken };
        var brokenNonDbCheck = new DapperHealthCheck(
            _ => Task.FromResult<IDbConnection>(brokenNonDb),
            new DapperHealthCheckOptions
            {
                Timeout = Timeout.InfiniteTimeSpan,
                DegradedThreshold = TimeSpan.FromMilliseconds(250),
                DisposeConnection = true
            });
        var brokenRes = await brokenNonDbCheck.CheckHealthAsync(new HealthCheckContext());
        brokenRes.Status.Should().Be(HealthStatus.Unhealthy);
        brokenNonDb.CloseCalls.Should().Be(1);
        brokenNonDb.OpenCalls.Should().Be(1);
        brokenNonDb.DisposeCalls.Should().Be(1);

        // Positive fractional timeout rounds up via Math.Ceiling; DisposeConnection=false + NonDbConnection closed -> sync Close() without Dispose()
        var sharedNonDb = new NullDatabaseConnection { State = ConnectionState.Closed };
        var nonDisposeCheck = new DapperHealthCheck(
            _ => Task.FromResult<IDbConnection>(sharedNonDb),
            new DapperHealthCheckOptions
            {
                Timeout = TimeSpan.FromMilliseconds(1200),
                DegradedThreshold = TimeSpan.FromSeconds(5),
                DisposeConnection = false
            });

        var nonDisposeRes = await nonDisposeCheck.CheckHealthAsync(new HealthCheckContext());
        nonDisposeRes.Status.Should().Be(HealthStatus.Unhealthy);
        sharedNonDb.OpenCalls.Should().Be(1);
        sharedNonDb.CloseCalls.Should().Be(1);
        sharedNonDb.DisposeCalls.Should().Be(0);

        // Positive fractional timeout rounds up via Math.Ceiling on DbConnection too (1200ms -> 2s)
        var fracConn = new CommandTimeoutSpyConnection();
        var fracCheck = new DapperHealthCheck(
            _ => Task.FromResult<IDbConnection>(fracConn),
            new DapperHealthCheckOptions { Timeout = TimeSpan.FromMilliseconds(1200), DegradedThreshold = TimeSpan.FromSeconds(5), DisposeConnection = false });
        var fracRes = await fracCheck.CheckHealthAsync(new HealthCheckContext());
        fracRes.Status.Should().Be(HealthStatus.Healthy);
        fracConn.LastCommandTimeout.Should().Be(2);

        // Cancelled caller before sync Open on closed NonDbConnection throws OperationCanceledException cleanly
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var cancelNonDb = new NullDatabaseConnection { State = ConnectionState.Closed };
        var cancelCheck = new DapperHealthCheck(_ => Task.FromResult<IDbConnection>(cancelNonDb));
        var cancelRes = await cancelCheck.CheckHealthAsync(new HealthCheckContext(), cts.Token);
        cancelRes.Status.Should().Be(HealthStatus.Unhealthy);
        cancelRes.Data["cancelled_by_caller"].Should().Be(true);
        cancelNonDb.OpenCalls.Should().Be(0);
    }

    [Fact]
    public async Task AddProviderDapperHealthChecks_DiAndDefaultTagsAndValidation_VerifyAllDialects()
    {
        var optsDefaults = new DapperHealthCheckOptions();
        optsDefaults.CommandText.Should().Be("SELECT 1;");
        optsDefaults.DegradedThreshold.Should().Be(TimeSpan.FromMilliseconds(500));
        optsDefaults.Timeout.Should().Be(TimeSpan.FromSeconds(5));
        optsDefaults.IncludeExceptionDetails.Should().BeTrue();
        optsDefaults.DisposeConnection.Should().BeTrue();

        var services = new ServiceCollection();
        var scopedConn = new TestAdoConnection(initialState: ConnectionState.Closed);
        services.AddScoped<IDbConnection>(_ => scopedConn);

        var builder = services.AddHealthChecks();
        builder.AddPostgreSqlDapperHealthCheck("pg_di")
            .AddPostgreSqlDapperHealthCheck("pg_di_custom", tags: _customPgTags)
            .AddSqlServerDapperHealthCheck("mssql_di")
            .AddSqlServerDapperHealthCheck("mssql_di_custom", tags: _customSqlServerTags)
            .AddOracleDapperHealthCheck("oracle_di")
            .AddOracleDapperHealthCheck("oracle_di_custom", configure: o => o.CommandText = "SELECT 2 FROM DUAL", tags: _customOracleTags)
            .AddOracleDapperHealthCheck("oracle_factory_null_conn", (Func<IServiceProvider, CancellationToken, Task<IDbConnection>>)((_, _) => Task.FromResult<IDbConnection>(null!)))
            .AddMySqlDapperHealthCheck("mysql_di")
            .AddMySqlDapperHealthCheck("mysql_di_custom", tags: _customMySqlTags)
            .AddMariaDbDapperHealthCheck("mariadb_di")
            .AddMariaDbDapperHealthCheck("mariadb_di_custom", tags: _customTags)
            .AddMariaDbDapperHealthCheck("mariadb_factory_custom", (Func<IServiceProvider, CancellationToken, Task<IDbConnection>>)((_, _) => Task.FromResult<IDbConnection>(new TestAdoConnection())), tags: _customTags)
            .AddSqliteDapperHealthCheck("sqlite_di")
            .AddSqliteDapperHealthCheck("sqlite_di_custom", tags: _customSqliteTags);

        AsyncOnlyDisposableResource? throwingScopeResource = null;
        var throwScopeServices = new ServiceCollection();
        throwScopeServices.AddScoped<AsyncOnlyDisposableResource>(_ =>
        {
            throwingScopeResource = new AsyncOnlyDisposableResource();
            return throwingScopeResource;
        });
        throwScopeServices.AddHealthChecks().AddDapperHealthCheck("throwing_factory", (Func<IServiceProvider, CancellationToken, Task<IDbConnection>>)((sp, _) =>
        {
            var _res = sp.GetRequiredService<AsyncOnlyDisposableResource>();
            throw new InvalidOperationException("Factory boom");
        }));
        await using (var throwSp = throwScopeServices.BuildServiceProvider(validateScopes: true))
        {
            var tReg = throwSp.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations.Single(r => r.Name == "throwing_factory");
            var tRes = await tReg.Factory(throwSp).CheckHealthAsync(new HealthCheckContext { Registration = tReg });
            tRes.Status.Should().Be(HealthStatus.Unhealthy);
            tRes.Exception.Should().BeOfType<InvalidOperationException>().Which.Message.Should().Be("Factory boom");
            throwingScopeResource.Should().NotBeNull();
            throwingScopeResource!.DisposedAsync.Should().BeTrue();
        }

        // Internal timeout path (!isCallerCancelled && cts.IsCancellationRequested) -> Exception is null
        var timerTime = new FakeTimeProvider { AutoTriggerDelays = false };
        var timeoutCheck = new DapperHealthCheck(
            ct =>
            {
                timerTime.Advance(TimeSpan.FromSeconds(5));
                ct.ThrowIfCancellationRequested();
                return Task.FromResult<IDbConnection>(new TestAdoConnection());
            },
            new DapperHealthCheckOptions { Timeout = TimeSpan.FromSeconds(5) },
            timerTime);
        var internalTimeoutRes = await timeoutCheck.CheckHealthAsync(new HealthCheckContext(), CancellationToken.None);
        internalTimeoutRes.Status.Should().Be(HealthStatus.Unhealthy);
        internalTimeoutRes.Exception.Should().BeNull();
        internalTimeoutRes.Data["cancelled_by_caller"].Should().Be(false);
        internalTimeoutRes.Data.Should().ContainKey("latency_ms");

        var actInvalidOpts = () => builder.AddDapperHealthCheck("bad_opts", (_, _) => Task.FromResult<IDbConnection>(new NullDatabaseConnection()), o => o.CommandText = "");
        actInvalidOpts.Should().Throw<ArgumentException>().WithParameterName("CommandText");

        await using var sp = services.BuildServiceProvider(validateScopes: true);
        var regs = sp.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations.ToDictionary(r => r.Name);

        regs["pg_di"].Tags.Should().BeEquivalentTo(_defaultPgExpected);
        regs["pg_di_custom"].Tags.Should().BeEquivalentTo(_customPgTags);
        regs["mssql_di"].Tags.Should().BeEquivalentTo(_defaultSqlServerExpected);
        regs["mssql_di_custom"].Tags.Should().BeEquivalentTo(_customSqlServerTags);
        regs["oracle_di"].Tags.Should().BeEquivalentTo(_defaultOracleExpected);
        regs["oracle_di_custom"].Tags.Should().BeEquivalentTo(_customOracleTags);
        regs["mysql_di"].Tags.Should().BeEquivalentTo(_defaultMySqlExpected);
        regs["mysql_di_custom"].Tags.Should().BeEquivalentTo(_customMySqlTags);
        regs["mariadb_di"].Tags.Should().BeEquivalentTo(["db", "mariadb", "sql"]);
        regs["mariadb_di_custom"].Tags.Should().BeEquivalentTo(_customTags);
        regs["mariadb_factory_custom"].Tags.Should().BeEquivalentTo(_customTags);
        regs["sqlite_di"].Tags.Should().BeEquivalentTo(_defaultSqliteExpected);
        regs["sqlite_di_custom"].Tags.Should().BeEquivalentTo(_customSqliteTags);

        var oracleRes = await regs["oracle_di"].Factory(sp).CheckHealthAsync(new HealthCheckContext { Registration = regs["oracle_di"] });
        oracleRes.Status.Should().Be(HealthStatus.Healthy);
        scopedConn.Spy.LastCommandText.Should().Be("SELECT 1 FROM DUAL");

        var oracleCustomRes = await regs["oracle_di_custom"].Factory(sp).CheckHealthAsync(new HealthCheckContext { Registration = regs["oracle_di_custom"] });
        oracleCustomRes.Status.Should().Be(HealthStatus.Healthy);
        scopedConn.Spy.LastCommandText.Should().Be("SELECT 2 FROM DUAL");

        var oracleNullRes = await regs["oracle_factory_null_conn"].Factory(sp).CheckHealthAsync(new HealthCheckContext { Registration = regs["oracle_factory_null_conn"] });
        oracleNullRes.Status.Should().Be(HealthStatus.Unhealthy);
        oracleNullRes.Exception.Should().BeOfType<InvalidOperationException>();
    }

    [Fact]
    public async Task InternalConstructorGuards_ScopedConnections_AndCloseSwallow_BehaveAsContracted()
    {
        _defaultPgExpected.Should().NotBeEmpty();

        var internalCtor = typeof(DapperHealthCheck)
            .GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic)
            .Single(c => c.GetParameters().Length == 3);

        var actNullLease = () => internalCtor.Invoke([null, new DapperHealthCheckOptions(), null]);
        actNullLease.Should().Throw<TargetInvocationException>()
            .WithInnerException<ArgumentNullException>()
            .Which.ParamName.Should().Be("leaseFactory");

        var leaseType = typeof(DapperHealthCheck).GetNestedType("ConnectionLease", BindingFlags.NonPublic)!;
        var validLeaseDelegateType = typeof(Func<,>).MakeGenericType(typeof(CancellationToken), typeof(Task<>).MakeGenericType(leaseType));
        var leaseCtor = leaseType.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Single();
        var taskFromResult = typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(leaseType);
        var dummyLease = leaseCtor.Invoke([new TestAdoConnection(), null, true]);
        var dummyTask = taskFromResult.Invoke(null, [dummyLease])!;
        var validFactory = Delegate.CreateDelegate(
            validLeaseDelegateType,
            dummyTask,
            typeof(HealthChecksTests).GetMethod(nameof(ReturnPrecomputedTask), BindingFlags.Static | BindingFlags.NonPublic)!.MakeGenericMethod(dummyTask.GetType()));

        var actNullOptions = () => internalCtor.Invoke([validFactory, null, null]);
        actNullOptions.Should().Throw<TargetInvocationException>()
            .WithInnerException<ArgumentNullException>()
            .Which.ParamName.Should().Be("options");

        var actEmptyCmd = () => internalCtor.Invoke([validFactory, new DapperHealthCheckOptions { CommandText = "   " }, null]);
        actEmptyCmd.Should().Throw<TargetInvocationException>()
            .WithInnerException<ArgumentException>();

        var scopedTable = (ConditionalWeakTable<IDbConnection, IDisposable>)typeof(DapperHealthCheck)
            .GetField("ScopedConnections", BindingFlags.Static | BindingFlags.NonPublic)!
            .GetValue(null)!;

        var connSyncScope = new TestAdoConnection();
        var syncDisposable = Substitute.For<IDisposable>();
        scopedTable.Add(connSyncScope, syncDisposable);
        var checkSyncScope = new DapperHealthCheck(_ => Task.FromResult<IDbConnection>(connSyncScope));
        (await checkSyncScope.CheckHealthAsync(new HealthCheckContext())).Status.Should().Be(HealthStatus.Healthy);
        syncDisposable.Received(1).Dispose();
        scopedTable.TryGetValue(connSyncScope, out _).Should().BeFalse();

        var connAsyncScope = new TestAdoConnection();
        var asyncScopeSpy = new AsyncLegacyScopeSpy();
        scopedTable.Add(connAsyncScope, asyncScopeSpy);
        var checkAsyncScope = new DapperHealthCheck(_ => Task.FromResult<IDbConnection>(connAsyncScope));
        (await checkAsyncScope.CheckHealthAsync(new HealthCheckContext())).Status.Should().Be(HealthStatus.Healthy);
        asyncScopeSpy.DisposedAsync.Should().BeTrue();
        asyncScopeSpy.DisposedSync.Should().BeFalse();
        scopedTable.TryGetValue(connAsyncScope, out _).Should().BeFalse();

        foreach (var closeEx in new Exception[] { new ObjectDisposedException("conn"), new InvalidOperationException("closing") })
        {
            var throwOnCloseDb = new CloseThrowingDbConnection(closeEx);
            var noDisposeCheck = new DapperHealthCheck(
                _ => Task.FromResult<IDbConnection>(throwOnCloseDb),
                new DapperHealthCheckOptions { DisposeConnection = false });
            var res = await noDisposeCheck.CheckHealthAsync(new HealthCheckContext());
            res.Status.Should().Be(HealthStatus.Healthy);
            throwOnCloseDb.CloseAttempted.Should().BeTrue();
        }
    }

    private static TTask ReturnPrecomputedTask<TTask>(TTask task, CancellationToken _) => task;

    private sealed class AsyncLegacyScopeSpy : IDisposable, IAsyncDisposable
    {
        public bool DisposedSync { get; private set; }
        public bool DisposedAsync { get; private set; }
        public void Dispose() => DisposedSync = true;
        public ValueTask DisposeAsync()
        {
            DisposedAsync = true;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class CloseThrowingDbConnection(Exception closeException) : TestAdoConnection(ConnectionState.Closed)
    {
        public bool CloseAttempted { get; private set; }

        public override void Close()
        {
            CloseAttempted = true;
            throw closeException;
        }

        public override Task CloseAsync()
        {
            CloseAttempted = true;
            return Task.FromException(closeException);
        }
    }

#nullable disable
    private sealed class CommandTimeoutSpyConnection : DbConnection
    {
        private ConnectionState _state = ConnectionState.Closed;
        public int LastCommandTimeout { get; private set; } = -1;
        public override string ConnectionString { get; set; } = string.Empty;
        public override string Database => "SpyDb";
        public override string DataSource => "SpyServer";
        public override string ServerVersion => "1.0";
        public override ConnectionState State => _state;
        public override void ChangeDatabase(string databaseName) { }
        public override void Close() => _state = ConnectionState.Closed;
        public override void Open() => _state = ConnectionState.Open;
        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => throw new NotImplementedException();
        protected override DbCommand CreateDbCommand() => new SpyDbCommand(this);

        private sealed class SpyDbCommand(CommandTimeoutSpyConnection owner) : DbCommand
        {
            private int _timeout;
            public override string CommandText { get; set; } = string.Empty;
            public override int CommandTimeout { get => _timeout; set { _timeout = value; owner.LastCommandTimeout = value; } }
            public override CommandType CommandType { get; set; } = CommandType.Text;
            public override bool DesignTimeVisible { get; set; }
            public override UpdateRowSource UpdatedRowSource { get; set; }
            protected override DbConnection DbConnection { get => owner; set { } }
            protected override DbParameterCollection DbParameterCollection => new SpyParams();
            protected override DbTransaction DbTransaction { get; set; }
            public override void Cancel() { }
            public override int ExecuteNonQuery() => 1;
            public override object ExecuteScalar() => 1;
            public override void Prepare() { }
            protected override DbParameter CreateDbParameter() => throw new NotImplementedException();
            protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) => throw new NotImplementedException();

            private sealed class SpyParams : DbParameterCollection
            {
                public override int Count => 0;
                public override object SyncRoot => this;
                public override int Add(object value) => 0;
                public override void AddRange(Array values) { }
                public override void Clear() { }
                public override bool Contains(object value) => false;
                public override bool Contains(string value) => false;
                public override void CopyTo(Array array, int index) { }
                public override System.Collections.IEnumerator GetEnumerator() => Array.Empty<object>().GetEnumerator();
                public override int IndexOf(object value) => -1;
                public override int IndexOf(string parameterName) => -1;
                public override void Insert(int index, object value) { }
                public override void Remove(object value) { }
                public override void RemoveAt(int index) { }
                public override void RemoveAt(string parameterName) { }
                protected override DbParameter GetParameter(int index) => throw new IndexOutOfRangeException();
                protected override DbParameter GetParameter(string parameterName) => throw new IndexOutOfRangeException();
                protected override void SetParameter(int index, DbParameter value) { }
                protected override void SetParameter(string parameterName, DbParameter value) { }
            }
        }
    }
#nullable enable
}
