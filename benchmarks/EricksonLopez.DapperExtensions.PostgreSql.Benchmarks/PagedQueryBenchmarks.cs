// Copyright © Erickson Lopez. MIT License.
using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using Dapper;
using EricksonLopez.DapperExtensions.PostgreSql.Bulk;
using EricksonLopez.DapperExtensions.PostgreSql.Pagination;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using Npgsql;
using NpgsqlTypes;

namespace EricksonLopez.DapperExtensions.PostgreSql.Benchmarks;

public sealed record BenchPagedRow(long Id, string Name);

[MemoryDiagnoser]
public class PagedQueryBenchmarks : IDisposable
{
    private NpgsqlConnection _connection = null!;
    private PaginationParameters _page100;
    private PaginationParameters _page1000;
    private PaginationParameters _deepOffsetPage;
    private CursorPaginationParameters _deepCursorParams;
    private bool _disposed;

    [GlobalSetup]
    public async Task Setup()
    {
        var connStr = Environment.GetEnvironmentVariable("BENCHMARK_PG_CONN")
            ?? "Host=localhost;Database=benchdb;Username=postgres;Password=postgres";

        _connection = new NpgsqlConnection(connStr);
        await _connection.OpenAsync();

        await _connection.ExecuteAsync("""
            CREATE TABLE IF NOT EXISTS bench_paged (
                id    BIGINT  NOT NULL PRIMARY KEY,
                name  TEXT    NOT NULL
            );
            TRUNCATE TABLE bench_paged;
            """);

        var seed = Enumerable.Range(1, 10_000)
            .Select(i => new BenchPagedRow(i, $"Item {i}"))
            .ToList();

        var unnestParams = BulkParameters.From(seed)
            .Add("Ids", r => r.Id, NpgsqlDbType.Bigint)
            .Add("Names", r => r.Name, NpgsqlDbType.Text)
            .Build();

        await _connection.BulkInsertAsync(
            "INSERT INTO bench_paged (id, name) SELECT * FROM UNNEST(@Ids, @Names)",
            unnestParams);

        _page100 = PaginationParameters.Create(1, 100);
        _page1000 = PaginationParameters.Create(1, 1_000);
        _deepOffsetPage = PaginationParameters.Create(90, 100);
        _deepCursorParams = new CursorPaginationParameters { First = 100, After = "8900" };
    }

    [Benchmark(Baseline = true, Description = "QueryPagedAsync - 100 rows")]
    public Task<ICountedPagedList<BenchPagedRow>> QueryPagedAsync_100Rows()
        => _connection.QueryPagedAsync<BenchPagedRow>(
            "SELECT id AS Id, name AS Name FROM bench_paged ORDER BY id",
            "SELECT COUNT(*) FROM bench_paged",
            _page100);

    [Benchmark(Description = "QueryPagedAsync - 1000 rows")]
    public Task<ICountedPagedList<BenchPagedRow>> QueryPagedAsync_1000Rows()
        => _connection.QueryPagedAsync<BenchPagedRow>(
            "SELECT id AS Id, name AS Name FROM bench_paged ORDER BY id",
            "SELECT COUNT(*) FROM bench_paged",
            _page1000);

    [Benchmark(Description = "QueryPagedMultipleAsync - 100 rows (1 round-trip)")]
    public Task<ICountedPagedList<BenchPagedRow>> QueryPagedMultipleAsync_100Rows()
        => _connection.QueryPagedMultipleAsync<BenchPagedRow>(
            "SELECT id AS Id, name AS Name FROM bench_paged ORDER BY id LIMIT 100 OFFSET 0; SELECT COUNT(*) FROM bench_paged;",
            _page100);

    [Benchmark(Description = "QueryPagedAsync - Deep Offset (page 90)")]
    public Task<ICountedPagedList<BenchPagedRow>> QueryPagedAsync_DeepOffset()
        => _connection.QueryPagedAsync<BenchPagedRow>(
            "SELECT id AS Id, name AS Name FROM bench_paged ORDER BY id",
            "SELECT COUNT(*) FROM bench_paged",
            _deepOffsetPage);

    [Benchmark(Description = "QueryCursorPagedAsync - Deep Keyset (After 8900)")]
    public Task<ICursorPagedList<BenchPagedRow>> QueryCursorPagedAsync_DeepKeyset()
        => _connection.QueryCursorPagedAsync<BenchPagedRow, long>(
            "SELECT id AS Id, name AS Name FROM bench_paged",
            "id",
            _deepCursorParams,
            r => r.Id,
            s => long.Parse(s, CultureInfo.InvariantCulture));

    [GlobalCleanup]
    public async Task Cleanup()
    {
        await _connection.ExecuteAsync("DROP TABLE IF EXISTS bench_paged");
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
