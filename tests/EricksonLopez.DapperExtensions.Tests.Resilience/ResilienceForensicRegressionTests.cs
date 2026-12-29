// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Diagnostics.Metrics;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.DapperExtensions.Resilience;
using EricksonLopez.DapperExtensions.Testing.Common;
using EricksonLopez.DapperExtensions.UnitOfWork;
using NSubstitute;
using Polly.Timeout;
using Xunit;

namespace EricksonLopez.DapperExtensions.Resilience.UnitTests;

public sealed class ResilienceForensicRegressionTests
{
    [Fact]
    public async Task ExecuteInSavepointWithRetryAsync_WhenRollbackThrowsOnDeadConnection_PreservesPrimaryException()
    {
        var uow = Substitute.For<IUnitOfWork>();
        var sp = Substitute.For<ISavepoint>();
        uow.CreateSavepointAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(sp);
        sp.RollbackAsync(Arg.Any<CancellationToken>())
            .Returns<Task>(_ => throw new InvalidOperationException("Connection is broken and cannot roll back."));

        var primaryEx = new TestDbException("08006: connection_failure", sqlState: "08006");
        var pipeline = SqlResilienceDefaults.ConservativePipeline(
            PostgreSqlTransientErrorDetector.Default,
            timeProvider: new FakeTimeProvider { AutoTriggerDelays = true });

        int attempts = 0;
        var act = async () => await uow.ExecuteInSavepointWithRetryAsync(pipeline, (_, _) =>
        {
            attempts++;
            throw primaryEx;
        });

        var thrown = await act.Should().ThrowAsync<TestDbException>();
        thrown.Which.Should().BeSameAs(primaryEx);
        attempts.Should().Be(2); // Initial attempt + 1 conservative retry because primaryEx was NOT masked!
    }

    [Fact]
    public void TransientDetectors_HandleAggregateException_OperationCanceled_TimeoutRejected_MariaDbCodes_AndPermanentPhrases()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var canceledWrappingTimeout = new OperationCanceledException("Caller canceled", new TimeoutException(), cts.Token);

        PostgreSqlTransientErrorDetector.Default.IsTransient(canceledWrappingTimeout).Should().BeFalse();
        SqlServerTransientErrorDetector.Default.IsTransient(canceledWrappingTimeout).Should().BeFalse();
        MySqlTransientErrorDetector.Default.IsTransient(canceledWrappingTimeout).Should().BeFalse();
        OracleTransientErrorDetector.Default.IsTransient(canceledWrappingTimeout).Should().BeFalse();
        SqliteTransientErrorDetector.Default.IsTransient(canceledWrappingTimeout).Should().BeFalse();

        // Polly TimeoutRejectedException is classified as transient
        var timeoutRejected = new TimeoutRejectedException("Per-attempt timeout");
        PostgreSqlTransientErrorDetector.Default.IsTransient(timeoutRejected).Should().BeTrue();
        SqlServerTransientErrorDetector.Default.IsTransient(timeoutRejected).Should().BeTrue();

        // AggregateException: all transient -> true; mixed permanent + transient -> false
        var allTransientAgg = new AggregateException(
            new TestDbException("Deadlock", sqlState: "40P01"),
            new TimeoutException());
        PostgreSqlTransientErrorDetector.Default.IsTransient(allTransientAgg).Should().BeTrue();

        var mixedAgg = new AggregateException(
            new TestDbException("Deadlock", sqlState: "40P01"),
            new TestDbException("Syntax error", sqlState: "42601"));
        PostgreSqlTransientErrorDetector.Default.IsTransient(mixedAgg).Should().BeFalse();

        // MariaDB statement timeout 1969 & Galera 1047 + MariaDB pipeline factories
        MySqlTransientErrorDetector.Default.IsTransient(new TestDbException("Query execution was interrupted (max_statement_time exceeded)", errorCode: 1969)).Should().BeTrue();
        MySqlTransientErrorDetector.Default.IsTransient(new TestDbException("WSREP has not yet prepared node for application use", errorCode: 1047)).Should().BeTrue();
        SqlResilienceDefaults.ForMariaDb().Should().NotBeNull();
        SqlResilienceDefaults.ForMariaDbWithCircuitBreaker().Should().NotBeNull();
        SqlResilienceDefaults.ForMariaDbPipeline().Should().NotBeNull();
        SqlResilienceDefaults.ForMariaDbWithCircuitBreakerPipeline().Should().NotBeNull();

        // Permanent phrases must not false-positive
        SqlServerTransientErrorDetector.Default.IsTransient(new Exception("Non-transient error occurred")).Should().BeFalse();
        SqlServerTransientErrorDetector.Default.IsTransient(new Exception("Invalid connection string format")).Should().BeFalse();
        PostgreSqlTransientErrorDetector.Default.IsTransient(new Exception("JSON serialization failed for payload")).Should().BeFalse();
    }

    [Fact]
    public async Task SqlResilienceDefaults_TelemetryRetriesCounterAndMeterMetadata_EmitOnRetryAcrossAllPipelines()
    {
        var recorded = new List<(long Value, string? Detector, string? Unit, string? Description, string? MeterVersion)>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == "EricksonLopez.DapperExtensions" && instrument.Name == "db.client.resilience.retries")
            {
                meterListener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((instrument, measurement, tags, _) =>
        {
            string? detectorTag = null;
            foreach (var tag in tags)
            {
                if (tag.Key == "detector") detectorTag = tag.Value?.ToString();
            }
            recorded.Add((measurement, detectorTag, instrument.Unit, instrument.Description, instrument.Meter.Version));
        });
        listener.Start();

        var fakeTime = new FakeTimeProvider { AutoTriggerDelays = true };
        var detector = new TelemetryProbeDetector();

        int a1 = 0;
        await SqlResilienceDefaults.Standard(detector, fakeTime).ExecuteAsync(_ =>
        {
            if (++a1 == 1) throw new TimeoutException("retry-std");
            return ValueTask.CompletedTask;
        });

        int a2 = 0;
        (await SqlResilienceDefaults.Standard<int>(detector, fakeTime).ExecuteAsync(_ =>
        {
            if (++a2 == 1) throw new TimeoutException("retry-std-t");
            return ValueTask.FromResult(7);
        })).Should().Be(7);

        int a3 = 0;
        await SqlResilienceDefaults.Aggressive(detector, fakeTime).ExecuteAsync(_ =>
        {
            if (++a3 == 1) throw new TimeoutException("retry-agg");
            return ValueTask.CompletedTask;
        });

        int a4 = 0;
        await SqlResilienceDefaults.Conservative(detector, fakeTime).ExecuteAsync(_ =>
        {
            if (++a4 == 1) throw new TimeoutException("retry-con");
            return ValueTask.CompletedTask;
        });

        var probeEvents = recorded.FindAll(e => e.Detector == nameof(TelemetryProbeDetector));
        probeEvents.Should().HaveCount(4);
        foreach (var entry in probeEvents)
        {
            entry.Value.Should().Be(1);
            entry.Detector.Should().Be(nameof(TelemetryProbeDetector));
            entry.Unit.Should().Be("{retry}");
            entry.Description.Should().Be("Total resilience retries executed for database operations");
            entry.MeterVersion.Should().Be("3.0.0");
        }
    }

    private sealed class TelemetryProbeDetector : ISqlTransientErrorDetector
    {
        public bool IsTransient(Exception exception) => exception is TimeoutException;
    }

    [Fact]
    public async Task ExecuteInSavepointWithRetryAsync_InvalidSavepointName_ThrowsArgumentExceptionWithExpectedMessage()
    {
        var uow = Substitute.For<IUnitOfWork>();
        var pipeline = SqlResilienceDefaults.ConservativePipeline(PostgreSqlTransientErrorDetector.Default);
        var act = async () => await uow.ExecuteInSavepointWithRetryAsync(pipeline, (_, _) => Task.CompletedTask, savepointName: "invalid-name!");
        await act.Should().ThrowAsync<ArgumentException>()
            .WithParameterName("savepointName")
            .WithMessage("*^[a-zA-Z_][a-zA-Z0-9_]*");
    }

    [Fact]
    public void TransientErrorDetectors_AllProvidersAggregateCodesPropertiesExtendedCodesAndPermanentPhrases_ClassifyAccurately()
    {
        ISqlTransientErrorDetector[] allDetectors =
        [
            PostgreSqlTransientErrorDetector.Default,
            SqlServerTransientErrorDetector.Default,
            MySqlTransientErrorDetector.Default,
            OracleTransientErrorDetector.Default,
            SqliteTransientErrorDetector.Default
        ];

        // 1. Empty AggregateException, mixed AggregateException, single-item & nested AggregateException, InnerException Timeout vs OperationCanceled
        foreach (var detector in allDetectors)
        {
            detector.IsTransient(new AggregateException()).Should().BeFalse();
            detector.IsTransient(new AggregateException(new TimeoutException(), new InvalidOperationException("permanent"))).Should().BeFalse();
            detector.IsTransient(new AggregateException(new AggregateException(new TimeoutException()), new TimeoutRejectedException())).Should().BeTrue();
            detector.IsTransient(new InvalidOperationException("outer", new TimeoutException())).Should().BeTrue();
            detector.IsTransient(new InvalidOperationException("outer", new OperationCanceledException())).Should().BeFalse();
        }

        // 2. PostgreSql specific SqlState codes (55P03, 08000, 08003), "00000" fallback, non-5-char fallback, permanent phrase
        PostgreSqlTransientErrorDetector.Default.IsTransient(new TestDbException("lock", sqlState: "55P03")).Should().BeTrue();
        PostgreSqlTransientErrorDetector.Default.IsTransient(new TestDbException("conn", sqlState: "08000")).Should().BeTrue();
        PostgreSqlTransientErrorDetector.Default.IsTransient(new TestDbException("conn", sqlState: "08003")).Should().BeTrue();
        PostgreSqlTransientErrorDetector.Default.IsTransient(new TestDbException("deadlock occurred", sqlState: "00000")).Should().BeTrue();
        PostgreSqlTransientErrorDetector.Default.IsTransient(new TestDbException("deadlock occurred", sqlState: "123456")).Should().BeTrue();
        PostgreSqlTransientErrorDetector.Default.IsTransient(new TestDbException("deadlock occurred", sqlState: "12345")).Should().BeFalse();
        PostgreSqlTransientErrorDetector.Default.IsTransient(new Exception("non-transient deadlock")).Should().BeFalse();
        PostgreSqlTransientErrorDetector.Default.IsTransient(new Exception("invalid connection string")).Should().BeFalse();

        // 3. SqlServer specific Number = -2, Data["Number"], +2 negative check, and provider Number property
        SqlServerTransientErrorDetector.Default.IsTransient(new TestDbException("err", errorCode: -2)).Should().BeTrue();
        SqlServerTransientErrorDetector.Default.IsTransient(new TestDbException("err", errorCode: 2)).Should().BeFalse();
        SqlServerTransientErrorDetector.Default.IsTransient(new FakeProviderNumberException(-2, "err")).Should().BeTrue();
        SqlServerTransientErrorDetector.Default.IsTransient(new FakeProviderNumberException(0, "timeout")).Should().BeTrue();
        SqlServerTransientErrorDetector.Default.IsTransient(new FakeProviderNumberException(547, "timeout")).Should().BeFalse();
        var sqlDataTransient = new TestDbException("err");
        sqlDataTransient.Data["Number"] = -2;
        SqlServerTransientErrorDetector.Default.IsTransient(sqlDataTransient).Should().BeTrue();
        var sqlDataPerm = new TestDbException("timeout");
        sqlDataPerm.Data["Number"] = 547;
        SqlServerTransientErrorDetector.Default.IsTransient(sqlDataPerm).Should().BeFalse();
        SqlServerTransientErrorDetector.Default.IsTransient(new TestDbException("timeout")).Should().BeTrue();

        // 4. MySql specific Data["Number"], Data["ServerErrorStatus"], provider Number property, non-transient/connection string/already open
        MySqlTransientErrorDetector.Default.IsTransient(new FakeProviderNumberException(1213, "err")).Should().BeTrue();
        MySqlTransientErrorDetector.Default.IsTransient(new FakeProviderNumberException(0, "deadlock")).Should().BeTrue();
        MySqlTransientErrorDetector.Default.IsTransient(new FakeProviderNumberException(9999, "deadlock")).Should().BeFalse();
        MySqlTransientErrorDetector.Default.IsTransient(new FakeBadPropertyTypeException("deadlock")).Should().BeTrue();
        var mysqlNum = new TestDbException("err");
        mysqlNum.Data["Number"] = 1213;
        MySqlTransientErrorDetector.Default.IsTransient(mysqlNum).Should().BeTrue();
        var mysqlNumZero = new TestDbException("deadlock");
        mysqlNumZero.Data["Number"] = 0;
        MySqlTransientErrorDetector.Default.IsTransient(mysqlNumZero).Should().BeFalse();
        var mysqlNumPerm = new TestDbException("deadlock");
        mysqlNumPerm.Data["Number"] = 9999;
        MySqlTransientErrorDetector.Default.IsTransient(mysqlNumPerm).Should().BeFalse();
        var mysqlStatusTransient = new TestDbException("err");
        mysqlStatusTransient.Data["ServerErrorStatus"] = 1213;
        MySqlTransientErrorDetector.Default.IsTransient(mysqlStatusTransient).Should().BeTrue();
        var mysqlStatusZero = new TestDbException("deadlock");
        mysqlStatusZero.Data["ServerErrorStatus"] = 0;
        MySqlTransientErrorDetector.Default.IsTransient(mysqlStatusZero).Should().BeFalse();
        var mysqlStatusPerm = new TestDbException("deadlock");
        mysqlStatusPerm.Data["ServerErrorStatus"] = 9999;
        MySqlTransientErrorDetector.Default.IsTransient(mysqlStatusPerm).Should().BeFalse();
        MySqlTransientErrorDetector.Default.IsTransient(new TestDbException("deadlock")).Should().BeTrue();
        MySqlTransientErrorDetector.Default.IsTransient(new TestDbException("non-transient deadlock")).Should().BeFalse();
        MySqlTransientErrorDetector.Default.IsTransient(new TestDbException("connection string deadlock")).Should().BeFalse();
        MySqlTransientErrorDetector.Default.IsTransient(new TestDbException("connection already open deadlock")).Should().BeFalse();

        // 5. Oracle specific Data["Number"] (including index 0 = 60), provider Number property, non-transient/connection string/already open
        OracleTransientErrorDetector.Default.IsTransient(new FakeProviderNumberException(12571, "err")).Should().BeTrue();
        OracleTransientErrorDetector.Default.IsTransient(new FakeProviderNumberException(0, "ORA-00060: deadlock detected")).Should().BeTrue();
        OracleTransientErrorDetector.Default.IsTransient(new FakeProviderNumberException(99999, "ORA-00060: deadlock")).Should().BeFalse();
        OracleTransientErrorDetector.Default.IsTransient(new FakeBadPropertyTypeException("ORA-00060: deadlock")).Should().BeTrue();
        var oraNum0 = new TestDbException("err");
        oraNum0.Data["Number"] = 60;
        OracleTransientErrorDetector.Default.IsTransient(oraNum0).Should().BeTrue();
        var oraNum = new TestDbException("err");
        oraNum.Data["Number"] = 12571;
        OracleTransientErrorDetector.Default.IsTransient(oraNum).Should().BeTrue();
        var oraNumZero = new TestDbException("ORA-00060: deadlock detected");
        oraNumZero.Data["Number"] = 0;
        OracleTransientErrorDetector.Default.IsTransient(oraNumZero).Should().BeFalse();
        var oraNumPerm = new TestDbException("ORA-00060: deadlock");
        oraNumPerm.Data["Number"] = 99999;
        OracleTransientErrorDetector.Default.IsTransient(oraNumPerm).Should().BeFalse();
        OracleTransientErrorDetector.Default.IsTransient(new TestDbException("non-transient ORA-00060")).Should().BeFalse();
        OracleTransientErrorDetector.Default.IsTransient(new TestDbException("connection string ORA-00060")).Should().BeFalse();
        OracleTransientErrorDetector.Default.IsTransient(new TestDbException("connection already open ORA-00060")).Should().BeFalse();

        // 6. Sqlite specific Data["SqliteErrorCode"], Data["SqliteExtendedErrorCode"] (including index 0 = 5), & 0xFF, reflection properties, non-int property, permanent phrases
        var liteExtDirect0 = new TestDbException("err");
        liteExtDirect0.Data["SqliteExtendedErrorCode"] = 5; // index 0
        SqliteTransientErrorDetector.Default.IsTransient(liteExtDirect0).Should().BeTrue();
        var liteExtDirect = new TestDbException("err");
        liteExtDirect.Data["SqliteExtendedErrorCode"] = 261;
        SqliteTransientErrorDetector.Default.IsTransient(liteExtDirect).Should().BeTrue();
        var liteExtData = new TestDbException("err");
        liteExtData.Data["SqliteExtendedErrorCode"] = 2565; // 2565 & 0xFF == 5 (SQLITE_BUSY)
        SqliteTransientErrorDetector.Default.IsTransient(liteExtData).Should().BeTrue();
        var liteExtZero = new TestDbException("database is locked");
        liteExtZero.Data["SqliteExtendedErrorCode"] = 0;
        SqliteTransientErrorDetector.Default.IsTransient(liteExtZero).Should().BeFalse();
        var liteExtPerm = new TestDbException("database is locked");
        liteExtPerm.Data["SqliteExtendedErrorCode"] = 19;
        SqliteTransientErrorDetector.Default.IsTransient(liteExtPerm).Should().BeFalse();
        var liteCodePerm = new TestDbException("database is locked");
        liteCodePerm.Data["SqliteErrorCode"] = 19;
        SqliteTransientErrorDetector.Default.IsTransient(liteCodePerm).Should().BeFalse();
        var liteCodeZero = new TestDbException("database is locked");
        liteCodeZero.Data["SqliteErrorCode"] = 0;
        SqliteTransientErrorDetector.Default.IsTransient(liteCodeZero).Should().BeFalse();
        SqliteTransientErrorDetector.Default.IsTransient(new TestDbException("unable to open database")).Should().BeTrue();

        SqliteTransientErrorDetector.Default.IsTransient(new FakeSqlitePropertyException(5, 0, "err")).Should().BeTrue();
        SqliteTransientErrorDetector.Default.IsTransient(new FakeSqlitePropertyException(19, 0, "database is locked")).Should().BeFalse();
        SqliteTransientErrorDetector.Default.IsTransient(new FakeSqlitePropertyException(0, 5, "err")).Should().BeTrue();
        SqliteTransientErrorDetector.Default.IsTransient(new FakeSqlitePropertyException(0, 2565, "err")).Should().BeTrue();
        SqliteTransientErrorDetector.Default.IsTransient(new FakeSqlitePropertyException(0, 19, "database is locked")).Should().BeFalse();
        SqliteTransientErrorDetector.Default.IsTransient(new FakeSqliteConvertibleException(5L, 0L, "err")).Should().BeTrue();
        SqliteTransientErrorDetector.Default.IsTransient(new FakeBadPropertyTypeException("database is locked")).Should().BeTrue();
        SqliteTransientErrorDetector.Default.IsTransient(new TestDbException("non-transient database is locked")).Should().BeFalse();
        SqliteTransientErrorDetector.Default.IsTransient(new TestDbException("connection string database is locked")).Should().BeFalse();
        SqliteTransientErrorDetector.Default.IsTransient(new TestDbException("connection already open database is locked")).Should().BeFalse();

        // Also cover SqlServer non-int Number property + Data["Number"] = 0
        SqlServerTransientErrorDetector.Default.IsTransient(new FakeBadPropertyTypeException("timeout")).Should().BeTrue();
        var sqlDataZero = new TestDbException("timeout");
        sqlDataZero.Data["Number"] = 0;
        SqlServerTransientErrorDetector.Default.IsTransient(sqlDataZero).Should().BeFalse();
    }

    private sealed class FakeSqlitePropertyException(int code, int extCode, string msg) : DbException(msg)
    {
        public int SqliteErrorCode { get; } = code;
        public int SqliteExtendedErrorCode { get; } = extCode;
    }

    private sealed class FakeSqliteConvertibleException(long code, long extCode, string msg) : DbException(msg)
    {
        public long SqliteErrorCode { get; } = code;
        public long SqliteExtendedErrorCode { get; } = extCode;
    }

    private sealed class FakeProviderNumberException(int number, string msg) : DbException(msg)
    {
        public int Number { get; } = number;
    }

    private sealed class FakeBadPropertyTypeException(string msg) : DbException(msg)
    {
        public object Number { get; } = new();
        public object SqliteErrorCode { get; } = new();
        public object SqliteExtendedErrorCode { get; } = new();
    }
}
