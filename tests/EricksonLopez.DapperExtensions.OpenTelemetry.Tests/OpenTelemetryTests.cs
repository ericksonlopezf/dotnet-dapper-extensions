// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.DapperExtensions.Testing.Common;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;

namespace EricksonLopez.DapperExtensions.OpenTelemetry.Tests;

public class OpenTelemetryTests
{
    private sealed class NpgsqlCustomConnection : TestAdoConnection { }
    private sealed class SqlConnectionCustom : TestAdoConnection { }
    private sealed class MySqlCustomConnection : TestAdoConnection { }
    private sealed class MySqlConnection : TestAdoConnection { }
    private sealed class MariaDbCustomConnection : TestAdoConnection { }
    private sealed class SqliteCustomConnection : TestAdoConnection { }
    private sealed class OracleCustomConnection : TestAdoConnection { }
    private sealed class GenericCustomConnection : TestAdoConnection { }

    public OpenTelemetryTests()
    {
        DapperDiagnostics.Options = new DapperOpenTelemetryOptions();
    }

    private sealed record MetricRecord(string InstrumentName, object Value, Dictionary<string, object?> Tags);

    private static (MeterListener Listener, List<MetricRecord> Records) CreateMeterListener()
    {
        var records = new List<MetricRecord>();
        var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == DapperDiagnostics.SourceName)
            {
                l.EnableMeasurementEvents(instrument);
            }
        };

        listener.SetMeasurementEventCallback<double>((instrument, measurement, tags, _) =>
        {
            var dict = new Dictionary<string, object?>();
            foreach (var tag in tags)
            {
                dict[tag.Key] = tag.Value;
            }
            records.Add(new MetricRecord(instrument.Name, measurement, dict));
        });

        listener.SetMeasurementEventCallback<long>((instrument, measurement, tags, _) =>
        {
            var dict = new Dictionary<string, object?>();
            foreach (var tag in tags)
            {
                dict[tag.Key] = tag.Value;
            }
            records.Add(new MetricRecord(instrument.Name, measurement, dict));
        });

        listener.Start();
        return (listener, records);
    }

    [Fact]
    public void DapperDiagnostics_StaticProperties_ExposeExpectedMetadata()
    {
        DapperDiagnostics.SourceName.Should().Be("EricksonLopez.DapperExtensions");
        DapperDiagnostics.Version.Should().Be("3.0.0");

        DapperDiagnostics.ActivitySource.Should().NotBeNull();
        DapperDiagnostics.ActivitySource.Name.Should().Be("EricksonLopez.DapperExtensions");
        DapperDiagnostics.ActivitySource.Version.Should().Be("3.0.0");

        DapperDiagnostics.Meter.Should().NotBeNull();
        DapperDiagnostics.Meter.Name.Should().Be("EricksonLopez.DapperExtensions");
        DapperDiagnostics.Meter.Version.Should().Be("3.0.0");

        DapperDiagnostics.CommandDurationHistogram.Should().NotBeNull();
        DapperDiagnostics.CommandDurationHistogram.Name.Should().Be("db.client.commands.duration");
        DapperDiagnostics.CommandDurationHistogram.Unit.Should().Be("ms");
        DapperDiagnostics.CommandDurationHistogram.Description.Should().Be("Duration of database command executions in milliseconds");

        DapperDiagnostics.CommandExecutionsCounter.Should().NotBeNull();
        DapperDiagnostics.CommandExecutionsCounter.Name.Should().Be("db.client.commands.count");
        DapperDiagnostics.CommandExecutionsCounter.Unit.Should().Be("{command}");
        DapperDiagnostics.CommandExecutionsCounter.Description.Should().Be("Total count of executed database commands");

        DapperDiagnostics.BulkRowsCounter.Should().NotBeNull();
        DapperDiagnostics.BulkRowsCounter.Name.Should().Be("db.client.bulk.rows");
        DapperDiagnostics.BulkRowsCounter.Unit.Should().Be("{row}");
        DapperDiagnostics.BulkRowsCounter.Description.Should().Be("Total rows affected by bulk operations");

        DapperDiagnostics.ResilienceRetriesCounter.Should().NotBeNull();
        DapperDiagnostics.ResilienceRetriesCounter.Name.Should().Be("db.client.resilience.retries");
        DapperDiagnostics.ResilienceRetriesCounter.Unit.Should().Be("{retry}");
        DapperDiagnostics.ResilienceRetriesCounter.Description.Should().Be("Total resilience retries executed for database operations");

        DapperDiagnostics.TagDbSystem.Should().Be("db.system");
        DapperDiagnostics.TagDbName.Should().Be("db.name");
        DapperDiagnostics.TagDbStatement.Should().Be("db.statement");
        DapperDiagnostics.TagDbOperation.Should().Be("db.operation");
        DapperDiagnostics.TagDbRowsAffected.Should().Be("db.rows_affected");
        DapperDiagnostics.TagServerAddress.Should().Be("server.address");
        DapperDiagnostics.TagErrorType.Should().Be("error.type");
    }

    [Fact]
    public void DapperOpenTelemetryOptions_Defaults_And_Setters()
    {
        var options = new DapperOpenTelemetryOptions();

        options.CaptureSqlStatements.Should().BeTrue();
        options.EnableMetrics.Should().BeTrue();
        options.MaxStatementLength.Should().Be(4096);

        options.CaptureSqlStatements = false;
        options.EnableMetrics = false;
        options.MaxStatementLength = 2048;

        options.CaptureSqlStatements.Should().BeFalse();
        options.EnableMetrics.Should().BeFalse();
        options.MaxStatementLength.Should().Be(2048);
    }

    [Fact]
    public void AddDapperOpenTelemetry_ValidServices_RegistersOptionsAndConfiguresCallback()
    {
        IServiceCollection nullServices = null!;
        var act = () => nullServices.AddDapperOpenTelemetry();
        act.Should().ThrowExactly<ArgumentNullException>().WithParameterName("services");

        var services = new ServiceCollection();
        services.AddDapperOpenTelemetry();

        var provider = services.BuildServiceProvider();
        var defaultOptions = provider.GetRequiredService<DapperOpenTelemetryOptions>();
        defaultOptions.Should().NotBeNull();
        defaultOptions.CaptureSqlStatements.Should().BeTrue();
        defaultOptions.EnableMetrics.Should().BeTrue();
        defaultOptions.MaxStatementLength.Should().Be(4096);

        var customServices = new ServiceCollection();
        customServices.AddDapperOpenTelemetry(opt =>
        {
            opt.CaptureSqlStatements = false;
            opt.MaxStatementLength = 1024;
            opt.EnableMetrics = false;
        });

        var customProvider = customServices.BuildServiceProvider();
        var customOptions = customProvider.GetRequiredService<DapperOpenTelemetryOptions>();
        customOptions.Should().NotBeNull();
        customOptions.CaptureSqlStatements.Should().BeFalse();
        customOptions.EnableMetrics.Should().BeFalse();
        customOptions.MaxStatementLength.Should().Be(1024);
    }

    [Fact]
    public async Task ResolveDbSystem_AllDialectConnections_ResolvesExpectedDbSystemTag()
    {
        var activities = new List<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == DapperDiagnostics.SourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStarted = a => activities.Add(a)
        };
        ActivitySource.AddActivityListener(listener);

        await new NpgsqlCustomConnection().TraceBulkOperationAsync("Test", "t", ct => Task.FromResult(1));
        await new SqlConnectionCustom().TraceBulkOperationAsync("Test", "t", ct => Task.FromResult(1));
        await new MySqlCustomConnection().TraceBulkOperationAsync("Test", "t", ct => Task.FromResult(1));
        await new MariaDbCustomConnection().TraceBulkOperationAsync("Test", "t", ct => Task.FromResult(1));
        await new SqliteCustomConnection().TraceBulkOperationAsync("Test", "t", ct => Task.FromResult(1));
        await new OracleCustomConnection().TraceBulkOperationAsync("Test", "t", ct => Task.FromResult(1));
        await new GenericCustomConnection().TraceBulkOperationAsync("Test", "t", ct => Task.FromResult(1));

        activities.Should().HaveCount(7);
        activities[0].GetTagItem(DapperDiagnostics.TagDbSystem).Should().Be("postgresql");
        activities[1].GetTagItem(DapperDiagnostics.TagDbSystem).Should().Be("mssql");
        activities[2].GetTagItem(DapperDiagnostics.TagDbSystem).Should().Be("mysql");
        activities[3].GetTagItem(DapperDiagnostics.TagDbSystem).Should().Be("mariadb");
        activities[4].GetTagItem(DapperDiagnostics.TagDbSystem).Should().Be("sqlite");
        activities[5].GetTagItem(DapperDiagnostics.TagDbSystem).Should().Be("oracle");
        activities[6].GetTagItem(DapperDiagnostics.TagDbSystem).Should().Be("other_sql");
    }

    [Fact]
    public async Task ExecuteWithTelemetryAsync_InvalidArguments_ThrowsArgumentException()
    {
        IDbConnection nullConn = null!;
        using var realConn = new SqliteConnection("Data Source=:memory:");

        var act1 = () => nullConn.ExecuteWithTelemetryAsync("SELECT 1;");
        await act1.Should().ThrowAsync<ArgumentNullException>().WithParameterName("connection");

        var act2 = () => realConn.ExecuteWithTelemetryAsync(null!);
        await act2.Should().ThrowAsync<ArgumentNullException>().WithParameterName("sql");

        var act3 = () => realConn.ExecuteWithTelemetryAsync("   ");
        await act3.Should().ThrowAsync<ArgumentException>().WithParameterName("sql");
    }

    [Fact]
    public async Task ExecuteWithTelemetryAsync_Success_WithActivityAndMetrics()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var (meterListener, metricRecords) = CreateMeterListener();
        using (meterListener)
        {
            var activities = new List<Activity>();
            using var listener = new ActivityListener
            {
                ShouldListenTo = source => source.Name == DapperDiagnostics.SourceName,
                Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
                ActivityStarted = a => activities.Add(a)
            };
            ActivitySource.AddActivityListener(listener);

            await connection.ExecuteWithTelemetryAsync("CREATE TABLE items (id INT); INSERT INTO items VALUES (1);");
            var rows = await connection.ExecuteWithTelemetryAsync("UPDATE items SET id = 2 WHERE id = 1;");
            rows.Should().Be(1);

            activities.Should().HaveCount(2);
            var activity = activities[1];
            activity.OperationName.Should().Be("Execute main");
            activity.Kind.Should().Be(ActivityKind.Client);
            activity.Status.Should().Be(ActivityStatusCode.Ok);
            activity.GetTagItem(DapperDiagnostics.TagDbSystem).Should().Be("sqlite");
            activity.GetTagItem(DapperDiagnostics.TagDbOperation).Should().Be("Execute");
            activity.GetTagItem(DapperDiagnostics.TagDbName).Should().Be("main");
            activity.GetTagItem(DapperDiagnostics.TagDbStatement).Should().Be("UPDATE items SET id = 2 WHERE id = 1;");
            activity.GetTagItem(DapperDiagnostics.TagDbRowsAffected).Should().Be(1);

            var countMetric = metricRecords.FirstOrDefault(r => r.InstrumentName == "db.client.commands.count");
            countMetric.Should().NotBeNull();
            countMetric!.Value.Should().Be(1L);
            countMetric.Tags[DapperDiagnostics.TagDbOperation].Should().Be("Execute");
            countMetric.Tags["status"].Should().Be("ok");

            var durationMetric = metricRecords.FirstOrDefault(r => r.InstrumentName == "db.client.commands.duration");
            durationMetric.Should().NotBeNull();
            durationMetric!.Tags[DapperDiagnostics.TagDbOperation].Should().Be("Execute");
        }
    }

    [Fact]
    public async Task ExecuteWithTelemetryAsync_Failure_RecordsErrorActivityAndMetrics()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var (meterListener, metricRecords) = CreateMeterListener();
        using (meterListener)
        {
            var activities = new List<Activity>();
            using var listener = new ActivityListener
            {
                ShouldListenTo = source => source.Name == DapperDiagnostics.SourceName,
                Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
                ActivityStarted = a => activities.Add(a)
            };
            ActivitySource.AddActivityListener(listener);

            var act = () => connection.ExecuteWithTelemetryAsync("SYNTAX ERROR INVALID SQL;");
            var exception = await act.Should().ThrowAsync<SqliteException>();

            activities.Should().ContainSingle();
            var activity = activities[0];
            activity.Status.Should().Be(ActivityStatusCode.Error);
            activity.StatusDescription.Should().Be(exception.Which.Message);
            activity.GetTagItem(DapperDiagnostics.TagErrorType).Should().Be(typeof(SqliteException).FullName);
            activity.Events.Should().Contain(e => e.Name == "exception");

            var countMetric = metricRecords.FirstOrDefault(r => r.InstrumentName == "db.client.commands.count");
            countMetric.Should().NotBeNull();
            countMetric!.Value.Should().Be(1L);
            countMetric.Tags[DapperDiagnostics.TagDbOperation].Should().Be("Execute");
            countMetric.Tags["status"].Should().Be("error");

            var durationMetric = metricRecords.FirstOrDefault(r => r.InstrumentName == "db.client.commands.duration");
            durationMetric.Should().NotBeNull();
            durationMetric!.Tags[DapperDiagnostics.TagDbOperation].Should().Be("Execute");
        }
    }

    [Fact]
    public async Task QueryWithTelemetryAsync_InvalidArguments_ThrowsArgumentException()
    {
        IDbConnection nullConn = null!;
        using var realConn = new SqliteConnection("Data Source=:memory:");

        var act1 = () => nullConn.QueryWithTelemetryAsync<int>("SELECT 1;");
        await act1.Should().ThrowAsync<ArgumentNullException>().WithParameterName("connection");

        var act2 = () => realConn.QueryWithTelemetryAsync<int>(null!);
        await act2.Should().ThrowAsync<ArgumentNullException>().WithParameterName("sql");

        var act3 = () => realConn.QueryWithTelemetryAsync<int>("   ");
        await act3.Should().ThrowAsync<ArgumentException>().WithParameterName("sql");
    }

    [Fact]
    public async Task QueryWithTelemetryAsync_Success_WithActivityAndMetrics()
    {
        var (meterListener, metricRecords) = CreateMeterListener();
        using (meterListener)
        {
            // 1. Without Activity listener
            using (var connection1 = new SqliteConnection("Data Source=:memory:"))
            {
                await connection1.OpenAsync();
                var noListenerResult = (await connection1.QueryWithTelemetryAsync<int>("SELECT 42;")).ToList();
                noListenerResult.Should().Equal(42);
            }

            // 2. With Activity listener
            using (var connection2 = new SqliteConnection("Data Source=:memory:"))
            {
                await connection2.OpenAsync();
                var activities = new List<Activity>();
                using var listener = new ActivityListener
                {
                    ShouldListenTo = source => source.Name == DapperDiagnostics.SourceName,
                    Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
                    ActivityStarted = a => activities.Add(a)
                };
                ActivitySource.AddActivityListener(listener);

                var result = (await connection2.QueryWithTelemetryAsync<int>("SELECT 100;")).ToList();
                result.Should().Equal(100);

                activities.Should().ContainSingle();
                var activity = activities[0];
                activity.OperationName.Should().Be("Query main");
                activity.Kind.Should().Be(ActivityKind.Client);
                activity.Status.Should().Be(ActivityStatusCode.Ok);
                activity.GetTagItem(DapperDiagnostics.TagDbSystem).Should().Be("sqlite");
                activity.GetTagItem(DapperDiagnostics.TagDbOperation).Should().Be("Query");
                activity.GetTagItem(DapperDiagnostics.TagDbName).Should().Be("main");
                activity.GetTagItem(DapperDiagnostics.TagDbStatement).Should().Be("SELECT 100;");
                activity.GetTagItem(DapperDiagnostics.TagDbRowsAffected).Should().BeNull();

                var countMetric = metricRecords.FirstOrDefault(r => r.InstrumentName == "db.client.commands.count");
                countMetric.Should().NotBeNull();
                countMetric!.Value.Should().Be(1L);
                countMetric.Tags[DapperDiagnostics.TagDbOperation].Should().Be("Query");
                countMetric.Tags["status"].Should().Be("ok");

                var durationMetric = metricRecords.FirstOrDefault(r => r.InstrumentName == "db.client.commands.duration");
                durationMetric.Should().NotBeNull();
                durationMetric!.Tags[DapperDiagnostics.TagDbOperation].Should().Be("Query");
            }
        }
    }

    [Fact]
    public async Task QueryWithTelemetryAsync_Failure_RecordsErrorActivityAndMetrics()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var (meterListener, metricRecords) = CreateMeterListener();
        using (meterListener)
        {
            var activities = new List<Activity>();
            using var listener = new ActivityListener
            {
                ShouldListenTo = source => source.Name == DapperDiagnostics.SourceName,
                Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
                ActivityStarted = a => activities.Add(a)
            };
            ActivitySource.AddActivityListener(listener);

            var act = () => connection.QueryWithTelemetryAsync<int>("INVALID QUERY;");
            var exception = await act.Should().ThrowAsync<SqliteException>();

            activities.Should().ContainSingle();
            var activity = activities[0];
            activity.Status.Should().Be(ActivityStatusCode.Error);
            activity.StatusDescription.Should().Be(exception.Which.Message);
            activity.GetTagItem(DapperDiagnostics.TagErrorType).Should().Be(typeof(SqliteException).FullName);
            activity.Events.Should().Contain(e => e.Name == "exception");

            var countMetric = metricRecords.FirstOrDefault(r => r.InstrumentName == "db.client.commands.count");
            countMetric.Should().NotBeNull();
            countMetric!.Value.Should().Be(1L);
            countMetric.Tags[DapperDiagnostics.TagDbOperation].Should().Be("Query");
            countMetric.Tags["status"].Should().Be("error");

            var durationMetric = metricRecords.FirstOrDefault(r => r.InstrumentName == "db.client.commands.duration");
            durationMetric.Should().NotBeNull();
            durationMetric!.Tags[DapperDiagnostics.TagDbOperation].Should().Be("Query");
        }
    }

    [Fact]
    public async Task TraceBulkOperationAsync_InvalidArguments_ThrowsArgumentException()
    {
        IDbConnection nullConn = null!;
        using var realConn = new SqliteConnection("Data Source=:memory:");

        var act1 = () => nullConn.TraceBulkOperationAsync("Insert", "users", ct => Task.FromResult(1));
        await act1.Should().ThrowAsync<ArgumentNullException>().WithParameterName("connection");

        var act2 = () => realConn.TraceBulkOperationAsync("Insert", "users", null!);
        await act2.Should().ThrowAsync<ArgumentNullException>().WithParameterName("bulkAction");
    }

    [Fact]
    public async Task TraceBulkOperationAsync_Success_WithActivityAndMetrics()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var (meterListener, metricRecords) = CreateMeterListener();
        using (meterListener)
        {
            // 1. Without Activity listener
            var noListenerRows = await connection.TraceBulkOperationAsync("Merge", "orders", ct => Task.FromResult(77));
            noListenerRows.Should().Be(77);

            // 2. With Activity listener
            var activities = new List<Activity>();
            using var listener = new ActivityListener
            {
                ShouldListenTo = source => source.Name == DapperDiagnostics.SourceName,
                Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
                ActivityStarted = a => activities.Add(a)
            };
            ActivitySource.AddActivityListener(listener);

            var rows = await connection.TraceBulkOperationAsync("BulkInsert", "products", ct => Task.FromResult(42));
            rows.Should().Be(42);

            activities.Should().ContainSingle();
            var activity = activities[0];
            activity.OperationName.Should().Be("Bulk BulkInsert products");
            activity.Kind.Should().Be(ActivityKind.Client);
            activity.Status.Should().Be(ActivityStatusCode.Ok);
            activity.GetTagItem(DapperDiagnostics.TagDbSystem).Should().Be("sqlite");
            activity.GetTagItem(DapperDiagnostics.TagDbOperation).Should().Be("BulkInsert");
            activity.GetTagItem(DapperDiagnostics.TagDbName).Should().Be("main");
            activity.GetTagItem("db.table").Should().Be("products");
            activity.GetTagItem(DapperDiagnostics.TagDbRowsAffected).Should().Be(42);

            var bulkMetric = metricRecords.FirstOrDefault(r => r.InstrumentName == "db.client.bulk.rows" && (string?)r.Tags.GetValueOrDefault(DapperDiagnostics.TagDbOperation) == "BulkInsert");
            bulkMetric.Should().NotBeNull();
            bulkMetric!.Value.Should().Be(42L);
            bulkMetric.Tags[DapperDiagnostics.TagDbOperation].Should().Be("BulkInsert");

            var durationMetric = metricRecords.FirstOrDefault(r => r.InstrumentName == "db.client.commands.duration" && (string?)r.Tags.GetValueOrDefault(DapperDiagnostics.TagDbOperation) == "BulkInsert");
            durationMetric.Should().NotBeNull();
            durationMetric!.Tags[DapperDiagnostics.TagDbOperation].Should().Be("BulkInsert");
        }
    }

    [Fact]
    public async Task TraceBulkOperationAsync_Failure_RecordsErrorActivityAndMetrics()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var (meterListener, metricRecords) = CreateMeterListener();
        using (meterListener)
        {
            var activities = new List<Activity>();
            using var listener = new ActivityListener
            {
                ShouldListenTo = source => source.Name == DapperDiagnostics.SourceName,
                Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
                ActivityStarted = a => activities.Add(a)
            };
            ActivitySource.AddActivityListener(listener);

            var act = () => connection.TraceBulkOperationAsync("BulkInsert", "products", ct => throw new InvalidOperationException("Bulk timeout"));
            var exception = await act.Should().ThrowAsync<InvalidOperationException>();

            activities.Should().ContainSingle();
            var activity = activities[0];
            activity.Status.Should().Be(ActivityStatusCode.Error);
            activity.StatusDescription.Should().Be("Bulk timeout");
            activity.GetTagItem(DapperDiagnostics.TagErrorType).Should().Be(typeof(InvalidOperationException).FullName);
            activity.Events.Should().Contain(e => e.Name == "exception");

            var countMetric = metricRecords.FirstOrDefault(r => r.InstrumentName == "db.client.commands.count");
            countMetric.Should().NotBeNull();
            countMetric!.Value.Should().Be(1L);
            countMetric.Tags[DapperDiagnostics.TagDbOperation].Should().Be("BulkInsert");
            countMetric.Tags["status"].Should().Be("error");

            var durationMetric = metricRecords.FirstOrDefault(r => r.InstrumentName == "db.client.commands.duration");
            durationMetric.Should().NotBeNull();
            durationMetric!.Tags[DapperDiagnostics.TagDbOperation].Should().Be("BulkInsert");
        }
    }

    [Fact]
    public void AddDapperOpenTelemetry_Guards_And_Registration()
    {
        IServiceCollection nullServices = null!;
        var act = () => nullServices.AddDapperOpenTelemetry();
        var ex = act.Should().Throw<ArgumentNullException>().WithParameterName("services").Which;
        ex.StackTrace.Should().Contain(nameof(DapperOpenTelemetryServiceCollectionExtensions));

        var services = new ServiceCollection();
        services.AddDapperOpenTelemetry(options =>
        {
            options.CaptureSqlStatements = false;
        });

        var sp = services.BuildServiceProvider();
        var options = sp.GetRequiredService<DapperOpenTelemetryOptions>();
        options.CaptureSqlStatements.Should().BeFalse();

        // Parameterless default null action
        var defaultServices = new ServiceCollection();
        defaultServices.AddDapperOpenTelemetry();
        var defaultSp = defaultServices.BuildServiceProvider();
        var defaultOpt = defaultSp.GetRequiredService<DapperOpenTelemetryOptions>();
        defaultOpt.CaptureSqlStatements.Should().BeTrue();
    }

    [Fact]
    public async Task ExecuteAndQueryWithTelemetryAsync_ExplicitParameters_Success()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        using var cts = new CancellationTokenSource();

        await connection.ExecuteWithTelemetryAsync(
            "CREATE TABLE products (id INT, name TEXT);",
            param: null,
            transaction: null,
            commandTimeout: 30,
            commandType: CommandType.Text,
            cancellationToken: cts.Token);

        var rows = await connection.ExecuteWithTelemetryAsync(
            "INSERT INTO products (id, name) VALUES (@Id, @Name);",
            param: new { Id = 10, Name = "Widget" },
            transaction: null,
            commandTimeout: 30,
            commandType: CommandType.Text,
            cancellationToken: cts.Token);

        rows.Should().Be(1);

        var items = (await connection.QueryWithTelemetryAsync<string>(
            "SELECT name FROM products WHERE id = @Id;",
            param: new { Id = 10 },
            transaction: null,
            commandTimeout: 30,
            commandType: CommandType.Text,
            cancellationToken: cts.Token)).ToList();

        items.Should().ContainSingle();
        items[0].Should().Be("Widget");
    }

    [Fact]
    public void ResilienceRetriesCounter_OnAdd_RecordsMetric()
    {
        var (meterListener, metricRecords) = CreateMeterListener();
        using (meterListener)
        {
            DapperDiagnostics.ResilienceRetriesCounter.Add(3, new KeyValuePair<string, object?>("db.system", "oracle"));

            var metric = metricRecords.FirstOrDefault(r => r.InstrumentName == "db.client.resilience.retries");
            metric.Should().NotBeNull();
            metric!.Value.Should().Be(3L);
            metric.Tags["db.system"].Should().Be("oracle");
        }
    }

    [Fact]
    public async Task OpenTelemetry_WithoutActivityListener_RecordsMetricsOnSuccessAndFailure()
    {
        var (meterListener, metricRecords) = CreateMeterListener();
        using (meterListener)
        {
            using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();

            // Success Execute with 0 rows
            await connection.ExecuteWithTelemetryAsync("CREATE TABLE dummy (id INT);");
            var rows0 = await connection.ExecuteWithTelemetryAsync("DELETE FROM dummy WHERE id = 999;");
            rows0.Should().Be(0);

            // Success Query
            var list = (await connection.QueryWithTelemetryAsync<int>("SELECT 1;")).ToList();
            list.Should().Equal(1);

            // Success TraceBulkOperation with 0 rows
            var bulkRows = await connection.TraceBulkOperationAsync("BulkDelete", "dummy", ct => Task.FromResult(0));
            bulkRows.Should().Be(0);

            // Failure Execute without activity
            var actExec = () => connection.ExecuteWithTelemetryAsync("INVALID EXEC SQL;");
            await actExec.Should().ThrowAsync<SqliteException>();

            // Failure Query without activity
            var actQuery = () => connection.QueryWithTelemetryAsync<int>("INVALID QUERY SQL;");
            await actQuery.Should().ThrowAsync<SqliteException>();

            // Failure TraceBulkOperation without activity
            var actBulk = () => connection.TraceBulkOperationAsync("BulkInsert", "dummy", ct => throw new InvalidOperationException("bulk fail"));
            await actBulk.Should().ThrowAsync<InvalidOperationException>();

            var errorMetrics = metricRecords.Where(r => r.InstrumentName == "db.client.commands.count" && (string?)r.Tags.GetValueOrDefault("status") == "error").ToList();
            errorMetrics.Should().HaveCount(3);
        }
    }

    [Fact]
    public async Task TraceBulkOperationAsync_Failure_CapturesExactErrorTagsAndEvents()
    {
        var (meterListener, metricRecords) = CreateMeterListener();
        using (meterListener)
        {
            var activities = new List<Activity>();
            using var listener = new ActivityListener
            {
                ShouldListenTo = source => source.Name == DapperDiagnostics.SourceName,
                Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
                ActivityStarted = a => activities.Add(a)
            };
            ActivitySource.AddActivityListener(listener);

            using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();

            var expectedEx = new ArgumentOutOfRangeException("table", "Invalid table parameter");
            var act = () => connection.TraceBulkOperationAsync("BulkUpdate", "orders", ct => throw expectedEx);
            await act.Should().ThrowAsync<ArgumentOutOfRangeException>();

            activities.Should().ContainSingle();
            var activity = activities[0];
            activity.Status.Should().Be(ActivityStatusCode.Error);
            activity.StatusDescription.Should().Be(expectedEx.Message);
            activity.GetTagItem(DapperDiagnostics.TagErrorType).Should().Be(typeof(ArgumentOutOfRangeException).FullName);
            activity.GetTagItem("db.table").Should().Be("orders");
            activity.GetTagItem(DapperDiagnostics.TagDbOperation).Should().Be("BulkUpdate");
            activity.GetTagItem(DapperDiagnostics.TagDbSystem).Should().Be("sqlite");
            activity.GetTagItem(DapperDiagnostics.TagDbName).Should().Be("main");

            var durationMetric = metricRecords.FirstOrDefault(r => r.InstrumentName == "db.client.commands.duration" && (string?)r.Tags.GetValueOrDefault(DapperDiagnostics.TagDbOperation) == "BulkUpdate");
            durationMetric.Should().NotBeNull();

            var countMetric = metricRecords.FirstOrDefault(r => r.InstrumentName == "db.client.commands.count" && (string?)r.Tags.GetValueOrDefault(DapperDiagnostics.TagDbOperation) == "BulkUpdate");
            countMetric.Should().NotBeNull();
            countMetric!.Tags["status"].Should().Be("error");
        }
    }

    [Fact]
    public async Task ExecuteAndQueryWithTelemetryAsync_OptionsConfigured_RespectsStatementCaptureLengthAndMetrics()
    {
        try
        {
            DapperDiagnostics.Options = new DapperOpenTelemetryOptions
            {
                CaptureSqlStatements = false,
                EnableMetrics = false,
                MaxStatementLength = 10
            };

            var (meterListener, metricRecords) = CreateMeterListener();
            using (meterListener)
            {
                var activities = new List<Activity>();
                using var listener = new ActivityListener
                {
                    ShouldListenTo = source => source.Name == DapperDiagnostics.SourceName,
                    Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
                    ActivityStarted = a => activities.Add(a)
                };
                ActivitySource.AddActivityListener(listener);

                using var connection = new SqliteConnection("Data Source=:memory:");
                await connection.OpenAsync();

                await connection.ExecuteWithTelemetryAsync("CREATE TABLE secret_users (id INT, ssn TEXT);");
                var rows = (await connection.QueryWithTelemetryAsync<int>("SELECT 1;")).ToList();
                rows.Should().Equal(1);

                activities.Should().HaveCount(2);
                activities[0].GetTagItem(DapperDiagnostics.TagDbStatement).Should().BeNull();
                activities[1].GetTagItem(DapperDiagnostics.TagDbStatement).Should().BeNull();

                metricRecords.Should().BeEmpty();

                // Enable statement capture with MaxStatementLength = 10 to verify truncation
                DapperDiagnostics.Options = new DapperOpenTelemetryOptions
                {
                    CaptureSqlStatements = true,
                    EnableMetrics = true,
                    MaxStatementLength = 10
                };

                await connection.ExecuteWithTelemetryAsync("INSERT INTO secret_users VALUES (1, '123-45-6789');");
                activities.Should().HaveCount(3);
                activities[2].GetTagItem(DapperDiagnostics.TagDbStatement).Should().Be("INSERT INT");

                using var fakeConn = new SqlConnectionCustom { DataSourceValue = "sql.internal.corp" };
                await fakeConn.TraceBulkOperationAsync("BulkInsert", "orders", _ => Task.FromResult(1));
                activities.Should().HaveCount(4);
                activities[3].GetTagItem(DapperDiagnostics.TagServerAddress).Should().Be("sql.internal.corp");
            }
        }
        finally
        {
            DapperDiagnostics.Options = new DapperOpenTelemetryOptions();
        }
    }

    [Fact]
    public async Task RecordResilienceRetry_And_TracedExecuteAndQueryAsync_WorkCorrectly()
    {
        var (meterListener, metricRecords) = CreateMeterListener();
        using (meterListener)
        {
            DapperDiagnostics.RecordResilienceRetry("postgresql", retryCount: 2);

            var retryMetric = metricRecords.FirstOrDefault(r => r.InstrumentName == "db.client.resilience.retries");
            retryMetric.Should().NotBeNull();
            retryMetric!.Value.Should().Be(2L);
            retryMetric.Tags[DapperDiagnostics.TagDbSystem].Should().Be("postgresql");

            var activities = new List<Activity>();
            using var listener = new ActivityListener
            {
                ShouldListenTo = source => source.Name == DapperDiagnostics.SourceName,
                Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
                ActivityStarted = a => activities.Add(a)
            };
            ActivitySource.AddActivityListener(listener);

            using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();

            int affected = await connection.TracedExecuteAsync(
                "CREATE TABLE t (id INT); INSERT INTO t VALUES (1);",
                dbSystem: "sqlite");
            affected.Should().Be(1);

            var queried = (await connection.TracedQueryAsync<int>(
                "SELECT id FROM t;",
                dbSystem: "sqlite")).ToList();
            queried.Should().Equal(1);

            activities.Should().HaveCount(2);
            activities[0].GetTagItem(DapperDiagnostics.TagDbSystem).Should().Be("sqlite");
            activities[1].GetTagItem(DapperDiagnostics.TagDbSystem).Should().Be("sqlite");
        }
    }

    [Fact]
    public async Task ForensicRegression_MySqlConnectionDbSystem_BulkCommandCountSymmetry_SurrogateTruncation_AndNegativeRetryGuard()
    {
        var actNegativeRetry = () => DapperDiagnostics.RecordResilienceRetry("postgresql", -1);
        actNegativeRetry.Should().Throw<ArgumentOutOfRangeException>();

        var (meterListener, metricRecords) = CreateMeterListener();
        using (meterListener)
        {
            var activities = new List<Activity>();
            using var listener = new ActivityListener
            {
                ShouldListenTo = source => source.Name == DapperDiagnostics.SourceName,
                Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
                ActivityStarted = a => activities.Add(a)
            };
            ActivitySource.AddActivityListener(listener);

            // 1. Exact class name "MySqlConnection" MUST classify as "mysql", NEVER "mssql"!
            using var mysqlConn = new MySqlConnection();
            await mysqlConn.TraceBulkOperationAsync("BulkInsert", "invoices", _ => Task.FromResult(10));
            activities.Should().ContainSingle();
            activities[0].GetTagItem(DapperDiagnostics.TagDbSystem).Should().Be("mysql");

            // 2. Successful TraceBulkOperationAsync records status="ok" on db.client.commands.count
            var okBulkCount = metricRecords.FirstOrDefault(r =>
                r.InstrumentName == "db.client.commands.count" &&
                (string?)r.Tags.GetValueOrDefault(DapperDiagnostics.TagDbOperation) == "BulkInsert" &&
                (string?)r.Tags.GetValueOrDefault("status") == "ok");
            okBulkCount.Should().NotBeNull();
            okBulkCount!.Value.Should().Be(1L);

            try
            {
                // 3. MaxStatementLength = 0 omits db.statement; surrogate-pair boundary does not emit lone high surrogate
                DapperDiagnostics.Options = new DapperOpenTelemetryOptions { CaptureSqlStatements = true, MaxStatementLength = 0 };
                using var sqlite = new SqliteConnection("Data Source=:memory:");
                await sqlite.OpenAsync();
                await sqlite.ExecuteWithTelemetryAsync("SELECT 1;");
                activities[^1].GetTagItem(DapperDiagnostics.TagDbStatement).Should().BeNull();

                // Surrogate pair '🚀' (\uD83D\uDE80) at index 9..10 with MaxStatementLength = 10 -> backs up to length 9
                DapperDiagnostics.Options = new DapperOpenTelemetryOptions { CaptureSqlStatements = true, MaxStatementLength = 10 };
                await sqlite.ExecuteWithTelemetryAsync("SELECT 'a🚀b';");
                var stmt = (string?)activities[^1].GetTagItem(DapperDiagnostics.TagDbStatement);
                stmt.Should().Be("SELECT 'a");
                char.IsHighSurrogate(stmt![^1]).Should().BeFalse();
            }
            finally
            {
                DapperDiagnostics.Options = new DapperOpenTelemetryOptions();
            }
        }
    }

    [Fact]
    public async Task TracedExecuteAndQueryAsync_GuardsNullWhitespaceServerAddressExactLengthAndSurrogateFallback_KillAllBranches()
    {
        try
        {
            // 1. Options defensive clone and null reset + RecordResilienceRetry retryCount=0 / EnableMetrics=false / empty dbSystem
            var externalOpts = new DapperOpenTelemetryOptions { CaptureSqlStatements = false, EnableMetrics = false, MaxStatementLength = 128 };
            DapperDiagnostics.Options = externalOpts;
            externalOpts.CaptureSqlStatements = true;
            externalOpts.EnableMetrics = true;
            DapperDiagnostics.Options.CaptureSqlStatements.Should().BeFalse();
            DapperDiagnostics.Options.EnableMetrics.Should().BeFalse();

            var (meterListener, metricRecords) = CreateMeterListener();
            using (meterListener)
            {
                DapperDiagnostics.RecordResilienceRetry("postgresql", retryCount: 2);
                metricRecords.Should().BeEmpty("EnableMetrics is false");

                DapperDiagnostics.Options = null!;
                DapperDiagnostics.Options.CaptureSqlStatements.Should().BeTrue();
                DapperDiagnostics.Options.EnableMetrics.Should().BeTrue();

                DapperDiagnostics.RecordResilienceRetry("postgresql", retryCount: 0);
                metricRecords.Should().BeEmpty("retryCount=0 is a no-op");

                DapperDiagnostics.RecordResilienceRetry(dbSystem: "   ", retryCount: 1);
                metricRecords.Should().ContainSingle(r => r.InstrumentName == "db.client.resilience.retries" && !r.Tags.ContainsKey(DapperDiagnostics.TagDbSystem));
            }

            // 2. TracedExecuteAsync & TracedQueryAsync guards + failure paths
            System.Data.Common.DbConnection nullDbConn = null!;
            var actExecNullConn = () => nullDbConn.TracedExecuteAsync("SELECT 1;");
            await actExecNullConn.Should().ThrowAsync<ArgumentNullException>().WithParameterName("connection");
            using var memSqlite = new SqliteConnection("Data Source=:memory:");
            await memSqlite.OpenAsync();
            var actExecEmptySql = () => memSqlite.TracedExecuteAsync("   ");
            await actExecEmptySql.Should().ThrowAsync<ArgumentException>().WithParameterName("sql");

            var actQueryNullConn = () => nullDbConn.TracedQueryAsync<int>("SELECT 1;");
            await actQueryNullConn.Should().ThrowAsync<ArgumentNullException>().WithParameterName("connection");
            var actQueryEmptySql = () => memSqlite.TracedQueryAsync<int>("   ");
            await actQueryEmptySql.Should().ThrowAsync<ArgumentException>().WithParameterName("sql");

            // 3. ActivityListener + Meter verifying exact tags, empty DataSource suppression, empty dbSystem fallback, Activity Name, exact length & leading surrogate pair
            var activities = new List<Activity>();
            using var actListener = new ActivityListener
            {
                ShouldListenTo = source => source.Name == DapperDiagnostics.SourceName,
                Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
                ActivityStarted = a => activities.Add(a)
            };
            ActivitySource.AddActivityListener(actListener);

            var (ml2, metrics2) = CreateMeterListener();
            using (ml2)
            {
                using var customConn = new SqlConnectionCustom { DataSourceValue = "   " };
                var actBulkEmptyOp = () => customConn.TraceBulkOperationAsync("  ", "items", _ => Task.FromResult(1));
                await actBulkEmptyOp.Should().ThrowAsync<ArgumentException>().WithParameterName("operationName");
                var actBulkEmptyTbl = () => customConn.TraceBulkOperationAsync("BulkMerge", "  ", _ => Task.FromResult(1));
                await actBulkEmptyTbl.Should().ThrowAsync<ArgumentException>().WithParameterName("targetTable");

                await customConn.TraceBulkOperationAsync("BulkMerge", "items", _ => Task.FromResult(5), dbSystem: "  ");
                var bulkAct = activities[^1];
                bulkAct.GetTagItem(DapperDiagnostics.TagDbSystem).Should().Be("mssql");
                bulkAct.GetTagItem(DapperDiagnostics.TagServerAddress).Should().BeNull();
                bulkAct.GetTagItem(DapperDiagnostics.TagDbName).Should().Be("TestDb");

                await customConn.TraceBulkOperationAsync("BulkMerge", "items", _ => Task.FromResult(3), dbSystem: "mariadb");
                activities[^1].GetTagItem(DapperDiagnostics.TagDbSystem).Should().Be("mariadb");

                using var nonEmptyHostConn = new SqlConnectionCustom { DataSourceValue = "sql-primary.internal" };
                await nonEmptyHostConn.TracedExecuteAsync("SELECT 1;", commandType: CommandType.Text);
                activities[^1].GetTagItem(DapperDiagnostics.TagServerAddress).Should().Be("sql-primary.internal");

                using var noDbConn = new GenericCustomConnection { CustomDatabase = "  " };
                await noDbConn.TracedExecuteAsync("SELECT 1;", commandType: CommandType.Text);
                activities[^1].OperationName.Should().Be("Execute");

                await AssertTracedOperationOnGenericConnectionAsync(memSqlite, activities, metrics2);

                // Leading surrogate pair at MaxStatementLength = 1 -> safeLen == 0 -> string.Empty
                DapperDiagnostics.Options = new DapperOpenTelemetryOptions { CaptureSqlStatements = true, MaxStatementLength = 1 };
                await customConn.TracedExecuteAsync("🚀", commandType: CommandType.Text);
                activities[^1].GetTagItem(DapperDiagnostics.TagDbStatement).Should().Be(string.Empty);

                // Exact length ending with high surrogate -> '>' leaves intact while '>=' would truncate
                DapperDiagnostics.Options = new DapperOpenTelemetryOptions { CaptureSqlStatements = true, MaxStatementLength = 2 };
                await customConn.TracedExecuteAsync("A\uD800", commandType: CommandType.Text);
                activities[^1].GetTagItem(DapperDiagnostics.TagDbStatement).Should().Be("A\uD800");

                // Exact length boundary (sql.Length == MaxStatementLength) -> untouched
                DapperDiagnostics.Options = new DapperOpenTelemetryOptions { CaptureSqlStatements = true, MaxStatementLength = 9 };
                await memSqlite.TracedExecuteAsync("SELECT 1;");
                activities[^1].GetTagItem(DapperDiagnostics.TagDbStatement).Should().Be("SELECT 1;");

                // Failing TracedExecuteAsync & TracedQueryAsync record error tags & error metrics
                var actFailExec = () => memSqlite.TracedExecuteAsync("BAD EXEC SQL;", dbSystem: "sqlite-custom");
                await actFailExec.Should().ThrowAsync<SqliteException>();
                activities[^1].Status.Should().Be(ActivityStatusCode.Error);
                activities[^1].GetTagItem(DapperDiagnostics.TagDbSystem).Should().Be("sqlite-custom");

                var actFailQuery = () => memSqlite.TracedQueryAsync<int>("BAD QUERY SQL;", dbSystem: "sqlite-custom");
                await actFailQuery.Should().ThrowAsync<SqliteException>();
                activities[^1].Status.Should().Be(ActivityStatusCode.Error);
                activities[^1].GetTagItem(DapperDiagnostics.TagDbSystem).Should().Be("sqlite-custom");

                metrics2.Where(m => m.InstrumentName == "db.client.commands.count" && (string?)m.Tags.GetValueOrDefault("status") == "error")
                    .Should().HaveCount(2);
                metrics2.Should().Contain(m => m.InstrumentName == "db.client.commands.duration" && (string?)m.Tags.GetValueOrDefault(DapperDiagnostics.TagDbOperation) == "Execute");
                metrics2.Should().Contain(m => m.InstrumentName == "db.client.commands.duration" && (string?)m.Tags.GetValueOrDefault(DapperDiagnostics.TagDbOperation) == "Query");
            }
        }
        finally
        {
            DapperDiagnostics.Options = new DapperOpenTelemetryOptions();
        }
    }

    private static async Task AssertTracedOperationOnGenericConnectionAsync(
        SqliteConnection conn,
        List<Activity> activities,
        List<MetricRecord> metrics)
    {
        await conn.TracedExecuteAsync("CREATE TABLE IF NOT EXISTS otel_items (id INT); INSERT INTO otel_items VALUES (7);", dbSystem: "  ");
        var execAct = activities[^1];
        execAct.OperationName.Should().Be("Execute main");
        execAct.GetTagItem(DapperDiagnostics.TagDbSystem).Should().Be("sqlite");
        execAct.GetTagItem(DapperDiagnostics.TagDbOperation).Should().Be("Execute");
        execAct.GetTagItem(DapperDiagnostics.TagDbRowsAffected).Should().Be(1);
        execAct.GetTagItem(DapperDiagnostics.TagServerAddress).Should().BeNull();

        var items = (await conn.TracedQueryAsync<int>("SELECT id FROM otel_items;", dbSystem: "")).ToList();
        items.Should().Equal(7);
        var queryAct = activities[^1];
        queryAct.OperationName.Should().Be("Query main");
        queryAct.GetTagItem(DapperDiagnostics.TagDbSystem).Should().Be("sqlite");
        queryAct.GetTagItem(DapperDiagnostics.TagDbOperation).Should().Be("Query");
        metrics.Should().Contain(m => m.InstrumentName == "db.client.commands.duration" && (string?)m.Tags.GetValueOrDefault(DapperDiagnostics.TagDbOperation) == "Query");
    }
}
