// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using Dapper;
using EricksonLopez.DapperExtensions.PostgreSql.Bulk;
using EricksonLopez.DapperExtensions.PostgreSql.Configuration;
using EricksonLopez.DapperExtensions.PostgreSql.Pagination;
using EricksonLopez.DapperExtensions.PostgreSql.Transactions;
using EricksonLopez.DapperExtensions.Resilience;
using EricksonLopez.DapperExtensions.Testing.Common;
using EricksonLopez.DapperExtensions.UnitOfWork;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using Npgsql;
using NpgsqlTypes;
using Testcontainers.PostgreSql;
using Xunit;

namespace EricksonLopez.DapperExtensions.PostgreSql.Tests.Integration;

public sealed class PostgreSqlFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:16-alpine")
        .WithDatabase("testdb")
        .WithUsername("test")
        .WithPassword("test")
        .Build();

    public string ConnectionString => _container.GetConnectionString();

    public async Task InitializeAsync()
    {
        await _container.StartAsync();

        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        await connection.ExecuteAsync(BulkTestProduct.Ddl.PostgreSqlProductsTable);
    }

    public async Task DisposeAsync()
    {
        await _container.DisposeAsync();
    }
}

[Trait("Category", "Integration")]
public sealed class PostgreSqlIntegrationTests : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private readonly PostgreSqlFixture _fixture;
    private NpgsqlConnection _connection = null!;

    public PostgreSqlIntegrationTests(PostgreSqlFixture fixture)
    {
        _fixture = fixture;
    }

    public async Task InitializeAsync()
    {
        _connection = new NpgsqlConnection(_fixture.ConnectionString);
        await _connection.OpenAsync();
        await _connection.ExecuteAsync("DELETE FROM products;");
    }

    public async Task DisposeAsync()
    {
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task BulkInsertAsync_ValidEntities_InsertsAllRows()
    {
        var products = BulkTestProduct.GenerateProducts(100);

        var parameters = BulkParameters.From(products)
            .Add("Ids", p => p.Id, NpgsqlDbType.Uuid)
            .Add("Names", p => p.Name, NpgsqlDbType.Text)
            .Add("Prices", p => p.Price, NpgsqlDbType.Numeric)
            .Add("IsActives", p => p.IsActive, NpgsqlDbType.Boolean)
            .Build();

        var rowsAffected = await _connection.BulkInsertAsync(
            """
            INSERT INTO products (id, name, price, is_active)
            SELECT * FROM UNNEST(@Ids, @Names, @Prices, @IsActives)
            """,
            parameters);

        rowsAffected.Should().Be(100);

        var count = await _connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM products");
        count.Should().Be(100);

        await _connection.ExecuteAsync("DELETE FROM products");
    }

    [Fact]
    public async Task BulkUpsertAsync_ConflictingRows_UpdatesExistingRows()
    {
        // Insert initial product
        var id = Guid.NewGuid();
        await _connection.ExecuteAsync(
            "INSERT INTO products (id, name, price) VALUES (@Id, @Name, @Price)",
            new { Id = id, Name = "Original", Price = 10m });
        var items = new[] { new { Id = 1, Tag = (string?)null }, new { Id = 2, Tag = (string?)"active" } };

        // Upsert with updated name/price
        var products = new[] { new BulkTestProduct(id, "Updated", 99m, true) };
        var parameters = BulkParameters.From(products)
            .Add("Ids", p => p.Id, NpgsqlDbType.Uuid)
            .Add("Names", p => p.Name, NpgsqlDbType.Text)
            .Add("Prices", p => p.Price, NpgsqlDbType.Numeric)
            .Build();

        await _connection.BulkUpsertAsync(
            """
            INSERT INTO products (id, name, price)
            SELECT * FROM UNNEST(@Ids, @Names, @Prices)
            ON CONFLICT (id) DO UPDATE
                SET name  = EXCLUDED.name,
                    price = EXCLUDED.price
            """,
            parameters);

        var updated = await _connection.QuerySingleAsync<BulkTestProduct>(
            "SELECT id, name, price, is_active AS IsActive FROM products WHERE id = @Id",
            new { Id = id });

        updated.Name.Should().Be("Updated");
        updated.Price.Should().Be(99m);

        await _connection.ExecuteAsync("DELETE FROM products");
    }

    [Fact]
    public async Task QueryPagedAsync_ValidPageRequest_ReturnsCorrectPage()
    {
        // Insert 25 products
        var products = BulkTestProduct.GenerateProducts(25);
        var parameters = BulkParameters.From(products)
            .Add("Ids", p => p.Id, NpgsqlDbType.Uuid)
            .Add("Names", p => p.Name, NpgsqlDbType.Text)
            .Add("Prices", p => p.Price, NpgsqlDbType.Numeric)
            .Add("IsActives", p => p.IsActive, NpgsqlDbType.Boolean)
            .Build();

        await _connection.BulkInsertAsync(
            "INSERT INTO products (id, name, price, is_active) SELECT * FROM UNNEST(@Ids, @Names, @Prices, @IsActives)",
            parameters);

        var pagination = PaginationParameters.Create(page: 2, pageSize: 10);

        var page = await _connection.QueryPagedAsync<BulkTestProduct>(
            sql: "SELECT id, name, price, is_active AS IsActive FROM products ORDER BY name",
            countSql: "SELECT COUNT(*) FROM products",
            pagination: pagination);

        page.Page.Should().Be(2);
        page.PageSize.Should().Be(10);
        page.TotalCount.Should().Be(25);
        page.TotalPages.Should().Be(3);
        page.Should().HaveCount(10);
        page.HasPreviousPage.Should().BeTrue();
        page.HasNextPage.Should().BeTrue();

        await _connection.ExecuteAsync("DELETE FROM products");
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_ValidCallback_CommitsChanges()
    {
        var id = Guid.NewGuid();

        await _connection.ExecuteInTransactionAsync(async trx =>
        {
            await _connection.ExecuteAsync(
                "INSERT INTO products (id, name, price) VALUES (@Id, @Name, @Price)",
                new { Id = id, Name = "TxProduct", Price = 1m },
                trx);
        });

        var count = await _connection.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM products WHERE id = @Id", new { Id = id });

        count.Should().Be(1);
        await _connection.ExecuteAsync("DELETE FROM products");
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_FaultingCallback_RollsBackChanges()
    {
        var id = Guid.NewGuid();

        var act = async () => await _connection.ExecuteInTransactionAsync(async trx =>
        {
            await _connection.ExecuteAsync(
                "INSERT INTO products (id, name, price) VALUES (@Id, @Name, @Price)",
                new { Id = id, Name = "WillRollback", Price = 1m },
                trx);

            throw new InvalidOperationException("Simulated failure");
        });

        await act.Should().ThrowAsync<InvalidOperationException>();

        var count = await _connection.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM products WHERE id = @Id", new { Id = id });

        count.Should().Be(0); // Rolled back
    }

    [Fact]
    public async Task Pagination_Multiple_TypedCursor_And_ExplainAnalyzePlans_WorkOnRealPostgreSql()
    {
        await _connection.ExecuteAsync("""
            CREATE TABLE IF NOT EXISTS pg_ledger (
                seq_id      INT            NOT NULL PRIMARY KEY,
                amount      NUMERIC(18, 6) NOT NULL,
                recorded_at TIMESTAMPTZ    NOT NULL
            );
            TRUNCATE TABLE pg_ledger;
            """);

        var rows = Enumerable.Range(1, 200)
            .Select(i => (SeqId: i, Amount: 1000.123456m + i, RecordedAt: DateTimeOffset.UtcNow.AddMinutes(i)))
            .ToList();

        var unnestParams = BulkParameters.From(rows)
            .Add("SeqIds", r => r.SeqId, NpgsqlDbType.Integer)
            .Add("Amounts", r => r.Amount, NpgsqlDbType.Numeric)
            .Add("Dates", r => r.RecordedAt, NpgsqlDbType.TimestampTz)
            .Build();

        const string unnestSql = """
            INSERT INTO pg_ledger (seq_id, amount, recorded_at)
            SELECT * FROM UNNEST(@SeqIds, @Amounts, @Dates);
            """;

        (await _connection.BulkInsertAsync(unnestSql, unnestParams)).Should().Be(200);

        var multiPage = await _connection.QueryPagedMultipleAsync<(int SeqId, decimal Amount)>(
            """
            SELECT seq_id AS SeqId, amount AS Amount FROM pg_ledger ORDER BY seq_id ASC LIMIT 10 OFFSET 10;
            SELECT COUNT(*) FROM pg_ledger;
            """,
            PaginationParameters.Create(page: 2, pageSize: 10));

        multiPage.TotalCount.Should().Be(200);
        multiPage[0].SeqId.Should().Be(11);
        multiPage[0].Amount.Should().Be(1011.123456m);

        var cursorPage1 = await _connection.QueryCursorPagedAsync<(int SeqId, decimal Amount), int>(
            sql: "SELECT seq_id AS SeqId, amount AS Amount FROM pg_ledger",
            cursorColumn: "seq_id",
            parameters: new CursorPaginationParameters { First = 10 },
            cursorSelector: r => r.SeqId,
            cursorParser: int.Parse);

        cursorPage1.Should().HaveCount(10);
        cursorPage1.HasNextPage.Should().BeTrue();

        var cursorPage2 = await _connection.QueryCursorPagedAsync<(int SeqId, decimal Amount), int>(
            sql: "SELECT seq_id AS SeqId, amount AS Amount FROM pg_ledger",
            cursorColumn: "seq_id",
            parameters: new CursorPaginationParameters { First = 10, After = cursorPage1.EndCursor },
            cursorSelector: r => r.SeqId,
            cursorParser: int.Parse);

        cursorPage2[0].SeqId.Should().Be(11);

        var backwardPage = await _connection.QueryCursorPagedAsync<(int SeqId, decimal Amount), int>(
            sql: "SELECT seq_id AS SeqId, amount AS Amount FROM pg_ledger",
            cursorColumn: "seq_id",
            parameters: new CursorPaginationParameters { Last = 5, Before = cursorPage2.EndCursor },
            cursorSelector: r => r.SeqId,
            cursorParser: int.Parse);

        backwardPage.Select(x => x.SeqId).Should().Equal(15, 16, 17, 18, 19);

        // Capture real PostgreSQL EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON) evidence if running inside repo workspace
        var cursorPlan = await _connection.QuerySingleAsync<string>(
            "EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON) SELECT seq_id, amount FROM pg_ledger WHERE seq_id > 150 ORDER BY seq_id ASC LIMIT 11;");
        var offsetPlan = await _connection.QuerySingleAsync<string>(
            "EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON) SELECT seq_id, amount FROM pg_ledger ORDER BY seq_id ASC LIMIT 10 OFFSET 150;");

        cursorPlan.Should().Contain("Index Scan");
        offsetPlan.Should().NotBeNullOrWhiteSpace();

        TryWriteExecutionPlan("postgresql-keyset-cursor-explain.json", cursorPlan);
        TryWriteExecutionPlan("postgresql-offset-paged-explain.json", offsetPlan);
    }

    [Fact]
    public async Task ExecuteInSavepointWithRetryAsync_PostgreSql25P02_RecoversAndCommits()
    {
        var outerId = Guid.NewGuid();
        var innerId = Guid.NewGuid();
        var attempts = 0;

        await using (var uow = await _connection.BeginUnitOfWorkAsync())
        {
            await _connection.ExecuteAsync(
                "INSERT INTO products (id, name, price, is_active) VALUES (@Id, 'OuterRow', 10.00, TRUE);",
                new { Id = outerId },
                uow.Transaction);

            var pipeline = SqlResilienceDefaults.ForPostgreSqlPipeline();
            await uow.ExecuteInSavepointWithRetryAsync(
                pipeline,
                async (innerUow, ct) =>
                {
                    attempts++;
                    if (attempts == 1)
                    {
                        // Trigger a real server-side PostgreSQL statement error (division by zero -> aborts sub-tx until ROLLBACK TO SAVEPOINT),
                        // then rethrow transient serialization failure 40001 to exercise real savepoint rollback + retry on Npgsql!
                        try
                        {
                            await _connection.ExecuteAsync(new CommandDefinition(
                                "SELECT 1 / 0;",
                                transaction: innerUow.Transaction,
                                cancellationToken: ct));
                        }
                        catch (PostgresException)
                        {
                            throw new TimeoutException("Simulated transient timeout after server statement error");
                        }
                    }

                    await _connection.ExecuteAsync(new CommandDefinition(
                        "INSERT INTO products (id, name, price, is_active) VALUES (@Id, 'RecoveredInnerRow', 25.50, TRUE);",
                        new { Id = innerId },
                        transaction: innerUow.Transaction,
                        cancellationToken: ct));
                },
                savepointName: "sp_recover_25p02");

            await uow.CommitAsync();
        }

        attempts.Should().Be(2);
        (await _connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM products WHERE id = @Id;", new { Id = outerId })).Should().Be(1);
        (await _connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM products WHERE id = @Id;", new { Id = innerId })).Should().Be(1);
    }

    [Fact]
    public async Task MultiTenantRls_ConcurrentPooledTransactions_ZeroCrossTenantContamination_And_SuperuserGuard()
    {
        var superuserOpts = new PostgreSqlConnectionOptions
        {
            ConnectionString = "Host=localhost;Database=app;Username=postgres.projectref;Password=secret"
        };
        var guardAct = () => superuserOpts.ValidateOrThrow();
        guardAct.Should().Throw<InvalidOperationException>();

        await _connection.ExecuteAsync("""
            DO $$
            BEGIN
                IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'app_rls_worker') THEN
                    CREATE ROLE app_rls_worker LOGIN PASSWORD 'worker_pw' NOSUPERUSER NOBYPASSRLS;
                END IF;
            END
            $$;
            GRANT CONNECT ON DATABASE testdb TO app_rls_worker;
            GRANT USAGE ON SCHEMA public TO app_rls_worker;

            CREATE TABLE IF NOT EXISTS rls_invoices (
                id        UUID           NOT NULL PRIMARY KEY,
                tenant_id TEXT           NOT NULL,
                amount    NUMERIC(18, 2) NOT NULL
            );
            TRUNCATE TABLE rls_invoices;
            ALTER TABLE rls_invoices ENABLE ROW LEVEL SECURITY;
            ALTER TABLE rls_invoices FORCE ROW LEVEL SECURITY;
            DROP POLICY IF EXISTS tenant_isolation_policy ON rls_invoices;
            CREATE POLICY tenant_isolation_policy ON rls_invoices
                USING (tenant_id = current_setting('app.tenant_id', true))
                WITH CHECK (tenant_id = current_setting('app.tenant_id', true));
            GRANT SELECT, INSERT, DELETE ON rls_invoices TO app_rls_worker;
            """);

        var builder = new NpgsqlConnectionStringBuilder(_fixture.ConnectionString)
        {
            Username = "app_rls_worker",
            Password = "worker_pw",
            MaxPoolSize = 5
        };
        var workerConnString = builder.ConnectionString;

        var tenants = new[] { "tenant-alpha", "tenant-beta", "tenant-gamma" };
        var writeTasks = Enumerable.Range(0, 30).Select(async idx =>
        {
            var tenant = tenants[idx % tenants.Length];
            await using var conn = new NpgsqlConnection(workerConnString);
            await conn.WithUnitOfWorkAsync(async (uow, ct) =>
            {
                await conn.ExecuteAsync(new CommandDefinition(
                    "SELECT set_config('app.tenant_id', @Tenant, true);",
                    new { Tenant = tenant },
                    transaction: uow.Transaction,
                    cancellationToken: ct));

                await conn.ExecuteAsync(new CommandDefinition(
                    "INSERT INTO rls_invoices (id, tenant_id, amount) VALUES (@Id, @Tenant, @Amount);",
                    new { Id = Guid.NewGuid(), Tenant = tenant, Amount = 100m + idx },
                    transaction: uow.Transaction,
                    cancellationToken: ct));
            });
        });

        await Task.WhenAll(writeTasks);

        // Recycled connection from the pool WITHOUT SET LOCAL must see 0 rows (zero session leakage!)
        await using (var bareConn = new NpgsqlConnection(workerConnString))
        {
            var bareCount = await bareConn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM rls_invoices;");
            bareCount.Should().Be(0);
        }

        // Each tenant sees strictly its own 10 rows
        foreach (var tenant in tenants)
        {
            await using var tenantConn = new NpgsqlConnection(workerConnString);
            var tenantRows = await tenantConn.WithUnitOfWorkAsync(async (uow, ct) =>
            {
                await tenantConn.ExecuteAsync(new CommandDefinition(
                    "SELECT set_config('app.tenant_id', @Tenant, true);",
                    new { Tenant = tenant },
                    transaction: uow.Transaction,
                    cancellationToken: ct));

                return (await tenantConn.QueryAsync<string>(new CommandDefinition(
                    "SELECT tenant_id FROM rls_invoices;",
                    transaction: uow.Transaction,
                    cancellationToken: ct))).ToList();
            });

            tenantRows.Should().HaveCount(10);
            tenantRows.Should().OnlyContain(t => t == tenant);
        }
    }

    private static void TryWriteExecutionPlan(string fileName, string content)
    {
        try
        {
            var dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir) && !File.Exists(Path.Combine(dir, "EricksonLopez.DapperExtensions.slnx")))
            {
                dir = Path.GetDirectoryName(dir);
            }

            if (!string.IsNullOrEmpty(dir))
            {
                var planDir = Path.Combine(dir, "docs", "audits", "dapper-extensions", "20261213-145850-a435fba", "evidence", "execution-plans");
                Directory.CreateDirectory(planDir);
                File.WriteAllText(Path.Combine(planDir, fileName), content);
            }
        }
        catch
        {
            // Non-fatal diagnostic evidence capture
        }
    }
}






