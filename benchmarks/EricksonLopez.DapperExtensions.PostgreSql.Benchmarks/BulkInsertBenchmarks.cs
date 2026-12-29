// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using Dapper;
using EricksonLopez.DapperExtensions.PostgreSql.Bulk;
using Npgsql;
using NpgsqlTypes;

namespace EricksonLopez.DapperExtensions.PostgreSql.Benchmarks;

[MemoryDiagnoser]
public class BulkInsertBenchmarks : IDisposable
{
    private NpgsqlConnection _connection = null!;
    private List<BenchProduct> _products = null!;
    private bool _disposed;

    [Params(100, 1_000, 10_000)]
    public int RowCount { get; set; }

    [GlobalSetup]
    public async Task Setup()
    {
        var connStr = Environment.GetEnvironmentVariable("BENCHMARK_PG_CONN")
            ?? "Host=localhost;Database=benchdb;Username=postgres;Password=postgres";

        _connection = new NpgsqlConnection(connStr);
        await _connection.OpenAsync();

        await _connection.ExecuteAsync("""
            CREATE TABLE IF NOT EXISTS bench_products (
                id    UUID    NOT NULL PRIMARY KEY,
                name  TEXT    NOT NULL,
                price NUMERIC NOT NULL
            )
            """);

        _products = Enumerable.Range(1, RowCount)
            .Select(i => new BenchProduct(Guid.NewGuid(), $"Product {i}", i * 9.99m))
            .ToList();
    }

    [IterationSetup]
    public void CleanTable()
        => _connection.Execute("TRUNCATE TABLE bench_products");

    [Benchmark(Baseline = true, Description = "Row-by-row INSERT (auto-commit)")]
    public async Task RowByRowInsert()
    {
        foreach (var p in _products)
        {
            await _connection.ExecuteAsync(
                "INSERT INTO bench_products (id, name, price) VALUES (@Id, @Name, @Price)",
                p);
        }
    }

    [Benchmark(Description = "Row-by-row INSERT (single transaction)")]
    public async Task RowByRowTransactionalInsert()
    {
        await using var tx = await _connection.BeginTransactionAsync();
        foreach (var p in _products)
        {
            await _connection.ExecuteAsync(
                "INSERT INTO bench_products (id, name, price) VALUES (@Id, @Name, @Price)",
                p,
                transaction: tx);
        }

        await tx.CommitAsync();
    }

    [Benchmark(Description = "UNNEST bulk INSERT")]
    public async Task UnnestBulkInsert()
    {
        var parameters = BulkParameters.From(_products)
            .Add("Ids", p => p.Id, NpgsqlDbType.Uuid)
            .Add("Names", p => p.Name, NpgsqlDbType.Text)
            .Add("Prices", p => p.Price, NpgsqlDbType.Numeric)
            .Build();

        await _connection.BulkInsertAsync(
            "INSERT INTO bench_products (id, name, price) SELECT * FROM UNNEST(@Ids, @Names, @Prices)",
            parameters);
    }

    [GlobalCleanup]
    public async Task Cleanup()
    {
        await _connection.ExecuteAsync("DROP TABLE IF EXISTS bench_products");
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

internal sealed record BenchProduct(Guid Id, string Name, decimal Price);
