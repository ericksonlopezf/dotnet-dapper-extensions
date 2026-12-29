// Copyright © Erickson Lopez. MIT License.
using System;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using Dapper;
using EricksonLopez.DapperExtensions.PostgreSql.Transactions;
using EricksonLopez.DapperExtensions.UnitOfWork;
using Npgsql;

namespace EricksonLopez.DapperExtensions.PostgreSql.Benchmarks;

[MemoryDiagnoser]
public class TransactionBenchmarks : IDisposable
{
    private NpgsqlConnection _connection = null!;
    private bool _disposed;

    [GlobalSetup]
    public async Task Setup()
    {
        var connStr = Environment.GetEnvironmentVariable("BENCHMARK_PG_CONN")
            ?? "Host=localhost;Database=benchdb;Username=postgres;Password=postgres";

        _connection = new NpgsqlConnection(connStr);
        await _connection.OpenAsync();

        await _connection.ExecuteAsync("""
            CREATE TABLE IF NOT EXISTS bench_tx (
                id    UUID    NOT NULL PRIMARY KEY,
                val   INT     NOT NULL
            )
            """);
    }

    [IterationSetup]
    public void CleanTable()
        => _connection.Execute("TRUNCATE TABLE bench_tx");

    [Benchmark]
    public async Task RawNpgsqlTransaction_Performance()
    {
        await using var tx = await _connection.BeginTransactionAsync();
        await _connection.ExecuteAsync(
            "INSERT INTO bench_tx (id, val) VALUES (@Id, @Val)",
            new { Id = Guid.NewGuid(), Val = 1 },
            transaction: tx);
        await tx.CommitAsync();
    }

    [Benchmark(Baseline = true)]
    public async Task ExecuteInTransactionAsync_Performance()
    {
        await _connection.ExecuteInTransactionAsync(async tx =>
        {
            await _connection.ExecuteAsync(
                "INSERT INTO bench_tx (id, val) VALUES (@Id, @Val)",
                new { Id = Guid.NewGuid(), Val = 1 },
                transaction: tx);
        });
    }

    [Benchmark]
    public async Task WithUnitOfWorkAsync_Performance()
    {
        await _connection.WithUnitOfWorkAsync(async (uow, _) =>
        {
            await _connection.ExecuteAsync(
                "INSERT INTO bench_tx (id, val) VALUES (@Id, @Val)",
                new { Id = Guid.NewGuid(), Val = 1 },
                transaction: uow.Transaction);
        });
    }

    [GlobalCleanup]
    public async Task Cleanup()
    {
        await _connection.ExecuteAsync("DROP TABLE IF EXISTS bench_tx");
        await _connection.DisposeAsync();
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _connection?.Dispose();
            _disposed = true;
        }

        GC.SuppressFinalize(this);
    }
}
