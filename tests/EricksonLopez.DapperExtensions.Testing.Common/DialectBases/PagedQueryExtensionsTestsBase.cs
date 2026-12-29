// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using NSubstitute;
using Xunit;

namespace EricksonLopez.DapperExtensions.Testing.Common;

public abstract class PagedQueryExtensionsTestsBase
{
    public sealed record Customer(long Id, string Name, string Email);

    protected static DbDataReader CreateDefaultCustomerReader(IEnumerable<Customer> customers)
    {
        var table = new DataTable();
        table.Columns.Add("Id", typeof(long));
        table.Columns.Add("Name", typeof(string));
        table.Columns.Add("Email", typeof(string));

        foreach (var c in customers)
        {
            table.Rows.Add(c.Id, c.Name, c.Email);
        }

        return table.CreateDataReader();
    }

    protected static DbDataReader CreateMultipleCustomerReader(IEnumerable<Customer> customers, int totalCount)
    {
        var dataSet = new DataSet();
        var table1 = dataSet.Tables.Add("Customers");
        table1.Columns.Add("Id", typeof(long));
        table1.Columns.Add("Name", typeof(string));
        table1.Columns.Add("Email", typeof(string));
        foreach (var c in customers)
        {
            table1.Rows.Add(c.Id, c.Name, c.Email);
        }

        var table2 = dataSet.Tables.Add("TotalCount");
        table2.Columns.Add("Count", typeof(int));
        table2.Rows.Add(totalCount);

        return dataSet.CreateDataReader();
    }

    protected static List<Customer> GenerateCustomers(int count, int startId = 1)
    {
        return Enumerable.Range(startId, count)
            .Select(i => new Customer(i, $"Customer {i:D2}", $"customer{i}@example.com"))
            .ToList();
    }

    protected abstract string ExpectedOffsetClause(int offset, int pageSize);

    protected virtual string ExpectedCursorLimitClause(int limit)
        => $"LIMIT {limit}";

    protected virtual string ExpectedCursorParameterName
        => "__cursorValue";

    protected virtual string CursorParameterPlaceholder(string parameterName)
        => $"@{parameterName}";

    protected abstract Task<ICountedPagedList<Customer>> ExecuteQueryPagedAsync(
        IDbConnection connection,
        string sql,
        string countSql,
        PaginationParameters pagination,
        object? param = null,
        IDbTransaction? transaction = null,
        int? commandTimeout = null);

    protected abstract Task<ICountedPagedList<Customer>> ExecuteQueryPagedMultipleAsync(
        IDbConnection connection,
        string combinedSql,
        PaginationParameters pagination,
        object? param = null,
        IDbTransaction? transaction = null,
        int? commandTimeout = null);

    protected abstract Task<ICursorPagedList<Customer>> ExecuteQueryCursorPagedAsync(
        IDbConnection connection,
        string sql,
        string cursorColumn,
        CursorPaginationParameters parameters,
        Func<Customer, string> cursorSelector,
        object? param = null,
        IDbTransaction? transaction = null,
        int? commandTimeout = null);

    protected abstract Task<ICursorPagedList<Customer>> ExecuteQueryCursorPagedTypedAsync<TCursor>(
        IDbConnection connection,
        string sql,
        string cursorColumn,
        CursorPaginationParameters parameters,
        Func<Customer, TCursor> cursorSelector,
        Func<string, TCursor> cursorParser,
        Func<TCursor, string>? cursorFormatter = null,
        DbType? cursorDbType = null,
        object? param = null,
        IDbTransaction? transaction = null,
        int? commandTimeout = null);

    [Fact]
    public async Task QueryPagedAsync_WhenConnectionNull_ThrowsArgumentNullException()
    {
        IDbConnection connection = null!;
        var pagination = PaginationParameters.Create(1, 10);

        var act = () => ExecuteQueryPagedAsync(
            connection, "SELECT * FROM customers", "SELECT COUNT(*) FROM customers", pagination);

        await act.Should().ThrowAsync<ArgumentNullException>().WithParameterName("connection");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task QueryPagedAsync_WhenSqlInvalid_ThrowsArgumentException(string? invalidSql)
    {
        using var connection = new TestAdoConnection();
        var pagination = PaginationParameters.Create(1, 10);

        var act = () => ExecuteQueryPagedAsync(
            connection, invalidSql!, "SELECT COUNT(*) FROM customers", pagination);

        await act.Should().ThrowAsync<ArgumentException>().WithParameterName("sql");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task QueryPagedAsync_WhenCountSqlInvalid_ThrowsArgumentException(string? invalidCountSql)
    {
        using var connection = new TestAdoConnection();
        var pagination = PaginationParameters.Create(1, 10);

        var act = () => ExecuteQueryPagedAsync(
            connection, "SELECT * FROM customers", invalidCountSql!, pagination);

        await act.Should().ThrowAsync<ArgumentException>().WithParameterName("countSql");
    }

    [Fact]
    public async Task QueryPagedMultipleAsync_WhenConnectionNull_ThrowsArgumentNullException()
    {
        IDbConnection connection = null!;
        var pagination = PaginationParameters.Create(1, 10);

        var act = () => ExecuteQueryPagedMultipleAsync(connection, "SELECT 1", pagination);
        await act.Should().ThrowAsync<ArgumentNullException>().WithParameterName("connection");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task QueryPagedMultipleAsync_WhenSqlInvalid_ThrowsArgumentException(string? invalidSql)
    {
        using var connection = new TestAdoConnection();
        var pagination = PaginationParameters.Create(1, 10);

        var act = () => ExecuteQueryPagedMultipleAsync(connection, invalidSql!, pagination);
        await act.Should().ThrowAsync<ArgumentException>().WithParameterName("sql");
    }

    [Fact]
    public async Task QueryCursorPagedAsync_WhenConnectionNull_ThrowsArgumentNullException()
    {
        IDbConnection connection = null!;
        var parameters = new CursorPaginationParameters { First = 10 };

        var act = () => ExecuteQueryCursorPagedAsync(
            connection, "SELECT * FROM customers", "id", parameters, c => c.Id.ToString());

        await act.Should().ThrowAsync<ArgumentNullException>().WithParameterName("connection");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task QueryCursorPagedAsync_WhenSqlInvalid_ThrowsArgumentException(string? invalidSql)
    {
        using var connection = new TestAdoConnection();
        var parameters = new CursorPaginationParameters { First = 10 };

        var act = () => ExecuteQueryCursorPagedAsync(
            connection, invalidSql!, "id", parameters, c => c.Id.ToString());

        await act.Should().ThrowAsync<ArgumentException>().WithParameterName("sql");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task QueryCursorPagedAsync_WhenCursorColumnNullOrWhiteSpace_ThrowsArgumentException(string? invalidCol)
    {
        using var connection = new TestAdoConnection();
        var parameters = new CursorPaginationParameters { First = 10 };

        var act = () => ExecuteQueryCursorPagedAsync(
            connection, "SELECT * FROM customers", invalidCol!, parameters, c => c.Id.ToString());

        await act.Should().ThrowAsync<ArgumentException>().WithParameterName("cursorColumn");
    }

    [Theory]
    [InlineData("id; DROP TABLE customers;")]
    [InlineData("col name with spaces")]
    [InlineData("col--comment")]
    [InlineData("col; SELECT 1")]
    [InlineData("col' OR '1'='1")]
    [InlineData("col/*comment*/")]
    [InlineData("col$invalid")]
    [InlineData("col#hash")]
    public async Task QueryCursorPagedAsync_WhenCursorColumnContainsInvalidCharacters_ThrowsArgumentExceptionWithExpectedMessage(string invalidCol)
    {
        using var connection = new TestAdoConnection();
        var parameters = new CursorPaginationParameters { First = 10 };

        var act = () => ExecuteQueryCursorPagedAsync(
            connection, "SELECT * FROM customers", invalidCol, parameters, c => c.Id.ToString());

        var ex = await act.Should().ThrowAsync<ArgumentException>().WithParameterName("cursorColumn");
        ex.Which.Message.Should().Contain("Invalid cursor column name.");
    }

    [Fact]
    public async Task QueryCursorPagedAsync_WhenCursorSelectorNull_ThrowsArgumentNullException()
    {
        using var connection = new TestAdoConnection();
        var parameters = new CursorPaginationParameters { First = 10 };

        var act = () => ExecuteQueryCursorPagedAsync(
            connection, "SELECT * FROM customers", "id", parameters, null!);

        await act.Should().ThrowAsync<ArgumentNullException>().WithParameterName("cursorSelector");
    }

    [Fact]
    public async Task QueryPagedAsync_FirstPage_ReturnsExpectedItemsAndMetadata()
    {
        var customers = GenerateCustomers(10, startId: 1);
        using var connection = new TestAdoConnection
        {
            ReaderFactory = (sql, _) => CreateDefaultCustomerReader(customers),
            ScalarFactory = (sql, _) => 25
        };

        var pagination = PaginationParameters.Create(1, 10);
        var result = await ExecuteQueryPagedAsync(
            connection,
            "SELECT id, name, email FROM customers",
            "SELECT COUNT(*) FROM customers",
            pagination);

        result.Should().NotBeNull();
        result.Count.Should().Be(10);
        result.TotalCount.Should().Be(25);
        result.Page.Should().Be(1);
        result.PageSize.Should().Be(10);
        result.TotalPages.Should().Be(3);
        result.HasNextPage.Should().BeTrue();
        result.HasPreviousPage.Should().BeFalse();
        result[0].Id.Should().Be(1);
        result[9].Id.Should().Be(10);
    }

    [Fact]
    public async Task QueryPagedAsync_SecondPage_FormatsOffsetClauseCorrectly()
    {
        var customers = GenerateCustomers(10, startId: 11);
        string? capturedSql = null;
        using var connection = new TestAdoConnection
        {
            ReaderFactory = (sql, _) => { capturedSql = sql; return CreateDefaultCustomerReader(customers); },
            ScalarFactory = (sql, _) => 25
        };

        var pagination = PaginationParameters.Create(2, 10);
        var result = await ExecuteQueryPagedAsync(
            connection,
            "SELECT id, name, email FROM customers ORDER BY id",
            "SELECT COUNT(*) FROM customers",
            pagination);

        capturedSql.Should().Contain(ExpectedOffsetClause(10, 10));
        result.Page.Should().Be(2);
        result.HasNextPage.Should().BeTrue();
        result.HasPreviousPage.Should().BeTrue();
    }

    [Fact]
    public async Task QueryPagedAsync_LastPage_HasNextPageIsFalse()
    {
        var customers = GenerateCustomers(5, startId: 21);
        using var connection = new TestAdoConnection
        {
            ReaderFactory = (sql, _) => CreateDefaultCustomerReader(customers),
            ScalarFactory = (sql, _) => 25
        };

        var pagination = PaginationParameters.Create(3, 10);
        var result = await ExecuteQueryPagedAsync(
            connection,
            "SELECT id, name, email FROM customers ORDER BY id",
            "SELECT COUNT(*) FROM customers",
            pagination);

        result.Count.Should().Be(5);
        result.HasNextPage.Should().BeFalse();
        result.HasPreviousPage.Should().BeTrue();
    }

    [Fact]
    public async Task QueryPagedAsync_WithParametersAndTransaction_ExecutesSuccessfully()
    {
        var customers = GenerateCustomers(5, startId: 11);
        using var connection = new TestAdoConnection
        {
            ReaderFactory = (sql, _) => CreateDefaultCustomerReader(customers),
            ScalarFactory = (sql, _) => 15
        };
        var transaction = Substitute.For<DbTransaction>();
        var pagination = PaginationParameters.Create(1, 5);

        var result = await ExecuteQueryPagedAsync(
            connection,
            "SELECT id, name, email FROM customers WHERE id > @MinId",
            "SELECT COUNT(*) FROM customers WHERE id > @MinId",
            pagination,
            param: new { MinId = 10 },
            transaction: transaction,
            commandTimeout: 30);

        result.Count.Should().Be(5);
        result.TotalCount.Should().Be(15);
    }

    [Fact]
    public async Task QueryPagedMultipleAsync_ValidQuery_ReturnsItemsAndTotalCount()
    {
        var customers = GenerateCustomers(5, startId: 1);
        using var connection = new TestAdoConnection
        {
            ReaderFactory = (sql, _) => CreateMultipleCustomerReader(customers, totalCount: 15)
        };
        var pagination = PaginationParameters.Create(1, 5);

        var multiSql = $"""
            SELECT id, name, email FROM customers ORDER BY id {ExpectedOffsetClause(0, 5)};
            SELECT COUNT(*) FROM customers;
            """;

        var result = await ExecuteQueryPagedMultipleAsync(connection, multiSql, pagination);

        result.Should().NotBeNull();
        result.Count.Should().Be(5);
        result.TotalCount.Should().Be(15);
        result.TotalPages.Should().Be(3);
        result.Page.Should().Be(1);
        result.PageSize.Should().Be(5);
    }

    [Fact]
    public async Task QueryCursorPagedAsync_DefaultParameters_DefaultsToForwardOrdering()
    {
        var customers = GenerateCustomers(11, startId: 1);
        string? capturedSql = null;
        using var connection = new TestAdoConnection
        {
            ReaderFactory = (sql, _) => { capturedSql = sql; return CreateDefaultCustomerReader(customers); }
        };
        var parameters = new CursorPaginationParameters();

        var result = await ExecuteQueryCursorPagedAsync(
            connection,
            "SELECT id, name, email FROM customers",
            "id",
            parameters,
            c => c.Id.ToString());

        capturedSql.Should().Contain("ORDER BY id ASC");
        capturedSql.Should().Contain(ExpectedCursorLimitClause(11));
        result.Should().NotBeNull();
        result.Count.Should().Be(10);
        result[0].Id.Should().Be(1);
        result.HasNextPage.Should().BeTrue();
        result.HasPreviousPage.Should().BeFalse();
    }

    [Fact]
    public async Task QueryCursorPagedAsync_FirstPageForward_ReturnsPageAndNextCursor()
    {
        var customers = GenerateCustomers(11, startId: 1);
        string? capturedSql = null;
        using var connection = new TestAdoConnection
        {
            ReaderFactory = (sql, _) => { capturedSql = sql; return CreateDefaultCustomerReader(customers); }
        };
        var parameters = new CursorPaginationParameters { First = 10 };

        var result = await ExecuteQueryCursorPagedAsync(
            connection,
            "SELECT id, name, email FROM customers",
            "id",
            parameters,
            c => c.Id.ToString());

        capturedSql.Should().Contain("ORDER BY id ASC");
        result.Count.Should().Be(10);
        result.HasNextPage.Should().BeTrue();
        result.HasPreviousPage.Should().BeFalse();
        result.StartCursor.Should().Be("1");
        result.EndCursor.Should().Be("10");
    }

    [Fact]
    public async Task QueryCursorPagedAsync_ExactPageSizeItems_HasMoreIsFalse()
    {
        var customers = GenerateCustomers(10, startId: 1);
        using var connection = new TestAdoConnection
        {
            ReaderFactory = (sql, _) => CreateDefaultCustomerReader(customers)
        };
        var parameters = new CursorPaginationParameters { First = 10 };

        var result = await ExecuteQueryCursorPagedAsync(
            connection,
            "SELECT id, name, email FROM customers",
            "id",
            parameters,
            c => c.Id.ToString());

        result.Count.Should().Be(10);
        result.HasNextPage.Should().BeFalse();
        result.HasPreviousPage.Should().BeFalse();
    }

    [Fact]
    public async Task QueryCursorPagedAsync_NextPageForward_WithAfterCursor_ReturnsNextBatch()
    {
        var customers = GenerateCustomers(11, startId: 11);
        string? capturedSql = null;
        DbParameterCollection? capturedParams = null;
        using var connection = new TestAdoConnection
        {
            ReaderFactory = (sql, p) => { capturedSql = sql; capturedParams = p; return CreateDefaultCustomerReader(customers); }
        };
        var parameters = new CursorPaginationParameters { First = 10, After = "10" };

        var result = await ExecuteQueryCursorPagedAsync(
            connection,
            "SELECT id, name, email FROM customers",
            "id",
            parameters,
            c => c.Id.ToString());

        capturedSql.Should().Contain($"WHERE id > {CursorParameterPlaceholder("__cursorValue")}");
        capturedSql.Should().Contain("ORDER BY id ASC");
        capturedSql.Should().Contain(ExpectedCursorLimitClause(11));
        capturedParams.Should().NotBeNull();
        capturedParams!.Contains(ExpectedCursorParameterName).Should().BeTrue();
        result.Count.Should().Be(10);
        result.HasNextPage.Should().BeTrue();
        result.HasPreviousPage.Should().BeTrue();
        result.StartCursor.Should().Be("11");
        result.EndCursor.Should().Be("20");
    }

    [Fact]
    public async Task QueryCursorPagedAsync_LastPageForward_WithAfterCursor_HasNoMoreNext()
    {
        var customers = GenerateCustomers(5, startId: 21);
        using var connection = new TestAdoConnection
        {
            ReaderFactory = (sql, _) => CreateDefaultCustomerReader(customers)
        };
        var parameters = new CursorPaginationParameters { First = 10, After = "20" };

        var result = await ExecuteQueryCursorPagedAsync(
            connection,
            "SELECT id, name, email FROM customers",
            "id",
            parameters,
            c => c.Id.ToString());

        result.Count.Should().Be(5);
        result.HasNextPage.Should().BeFalse();
        result.HasPreviousPage.Should().BeTrue();
        result.StartCursor.Should().Be("21");
        result.EndCursor.Should().Be("25");
    }

    [Fact]
    public async Task QueryCursorPagedAsync_Backward_WithBeforeCursor_ReturnsPreviousBatch()
    {
        var customers = GenerateCustomers(6, startId: 15);
        string? capturedSql = null;
        using var connection = new TestAdoConnection
        {
            ReaderFactory = (sql, _) => { capturedSql = sql; return CreateDefaultCustomerReader(customers); }
        };
        var parameters = new CursorPaginationParameters { Last = 5, Before = "21" };

        var result = await ExecuteQueryCursorPagedAsync(
            connection,
            "SELECT id, name, email FROM customers",
            "id",
            parameters,
            c => c.Id.ToString());

        capturedSql.Should().Contain($"WHERE id < {CursorParameterPlaceholder("__cursorValue")}");
        capturedSql.Should().Contain("ORDER BY id DESC");
        capturedSql.Should().Contain(ExpectedCursorLimitClause(6));
        result.Count.Should().Be(5);
        result.HasNextPage.Should().BeTrue();
        result.HasPreviousPage.Should().BeTrue();
    }

    [Fact]
    public async Task QueryCursorPagedAsync_Backward_WhenFewerThanPageSize_HasNextPageIsTrueAndHasPreviousFalse()
    {
        var customers = GenerateCustomers(4, startId: 1);
        using var connection = new TestAdoConnection
        {
            ReaderFactory = (sql, _) => CreateDefaultCustomerReader(customers)
        };
        var parameters = new CursorPaginationParameters { Last = 5, Before = "5" };

        var result = await ExecuteQueryCursorPagedAsync(
            connection,
            "SELECT id, name, email FROM customers",
            "id",
            parameters,
            c => c.Id.ToString());

        result.Count.Should().Be(4);
        result.HasNextPage.Should().BeTrue();
        result.HasPreviousPage.Should().BeFalse();
    }

    [Fact]
    public async Task QueryCursorPagedAsync_WithExistingWhereClause_AppendsAndConnector()
    {
        var customers = GenerateCustomers(6, startId: 11);
        string? capturedSql = null;
        using var connection = new TestAdoConnection
        {
            ReaderFactory = (sql, _) => { capturedSql = sql; return CreateDefaultCustomerReader(customers); }
        };
        var parameters = new CursorPaginationParameters { First = 5, After = "10" };

        var result = await ExecuteQueryCursorPagedAsync(
            connection,
            "SELECT id, name, email FROM customers WHERE active = 1",
            "id",
            parameters,
            c => c.Id.ToString());

        capturedSql.Should().Contain($"WHERE active = 1 AND id > {CursorParameterPlaceholder("__cursorValue")}");
        result.Count.Should().Be(5);
    }

    [Fact]
    public async Task QueryCursorPagedAsync_BackwardWithExistingWhereClause_AppendsAndConnector()
    {
        var customers = GenerateCustomers(6, startId: 11);
        string? capturedSql = null;
        using var connection = new TestAdoConnection
        {
            ReaderFactory = (sql, _) => { capturedSql = sql; return CreateDefaultCustomerReader(customers); }
        };
        var parameters = new CursorPaginationParameters { Last = 5, Before = "20" };

        var result = await ExecuteQueryCursorPagedAsync(
            connection,
            "SELECT id, name, email FROM customers WHERE active = 1",
            "id",
            parameters,
            c => c.Id.ToString());

        capturedSql.Should().Contain($"WHERE active = 1 AND id < {CursorParameterPlaceholder("__cursorValue")}");
        result.Count.Should().Be(5);
    }

    [Fact]
    public async Task QueryCursorPagedAsync_EmptyResults_ReturnsNullCursors()
    {
        using var connection = new TestAdoConnection
        {
            ReaderFactory = (sql, _) => CreateDefaultCustomerReader([])
        };
        var parameters = new CursorPaginationParameters { First = 10, After = "100" };

        var result = await ExecuteQueryCursorPagedAsync(
            connection,
            "SELECT id, name, email FROM customers",
            "id",
            parameters,
            c => c.Id.ToString());

        result.Should().BeEmpty();
        result.StartCursor.Should().BeNull();
        result.EndCursor.Should().BeNull();
        result.HasNextPage.Should().BeFalse();
        result.HasPreviousPage.Should().BeTrue();
    }

    [Fact]
    public async Task QueryCursorPagedAsync_WithParamAndTransaction_ExecutesSuccessfully()
    {
        var customers = GenerateCustomers(6, startId: 1);
        DbParameterCollection? capturedParams = null;
        using var connection = new TestAdoConnection
        {
            ReaderFactory = (sql, p) => { capturedParams = p; return CreateDefaultCustomerReader(customers); }
        };
        var transaction = Substitute.For<DbTransaction>();
        var parameters = new CursorPaginationParameters { First = 5 };

        var result = await ExecuteQueryCursorPagedAsync(
            connection,
            "SELECT id, name, email FROM customers WHERE email LIKE @Pattern",
            "id",
            parameters,
            c => c.Id.ToString(),
            param: new { Pattern = "%@example.com" },
            transaction: transaction,
            commandTimeout: 30);

        result.Count.Should().Be(5);
        result.HasNextPage.Should().BeTrue();
        capturedParams.Should().NotBeNull();
        capturedParams!.Contains("Pattern").Should().BeTrue();
    }

    [Fact]
    public async Task QueryCursorPagedAsync_Backward_ReversesDescendingRowsIntoNaturalOrder()
    {
        // DB returns rows in DESC order: 19, 18, 17, 16, 15, 14 (6 rows for Last=5)
        var descendingFromDb = new List<Customer>
        {
            new(19, "Customer 19", "c19@example.com"),
            new(18, "Customer 18", "c18@example.com"),
            new(17, "Customer 17", "c17@example.com"),
            new(16, "Customer 16", "c16@example.com"),
            new(15, "Customer 15", "c15@example.com"),
            new(14, "Customer 14", "c14@example.com")
        };

        using var connection = new TestAdoConnection
        {
            ReaderFactory = (_, _) => CreateDefaultCustomerReader(descendingFromDb)
        };
        var parameters = new CursorPaginationParameters { Last = 5, Before = "20" };

        var result = await ExecuteQueryCursorPagedAsync(
            connection,
            "SELECT id, name, email FROM customers",
            "id",
            parameters,
            c => c.Id.ToString());

        result.Count.Should().Be(5);
        result.Select(c => c.Id).Should().Equal(15, 16, 17, 18, 19);
        result.StartCursor.Should().Be("15");
        result.EndCursor.Should().Be("19");
        result.HasPreviousPage.Should().BeTrue();
        result.HasNextPage.Should().BeTrue();
    }

    [Theory]
    [InlineData("SELECT id, name, email FROM somewhere_events")]
    [InlineData("SELECT id, name, email FROM customers /* WHERE active = 1 */")]
    [InlineData("SELECT id, name, email FROM (SELECT * FROM customers WHERE active = 1) sub")]
    [InlineData("WITH cte AS (SELECT * FROM customers WHERE active = 1) SELECT id, name, email FROM cte")]
    [InlineData("SELECT id, $$WHERE$$ AS name, email FROM customers")]
    [InlineData("SELECT id, $tag$WHERE$tag$ AS name, email FROM customers")]
    [InlineData("SELECT id, 'it''s WHERE' AS name, email FROM customers")]
    [InlineData("SELECT id, name, email FROM customers WHERE active = 1 UNION ALL SELECT id, name, email FROM archived_customers")]
    [InlineData("SELECT id, name, email FROM customers WHERE_flag = 1")]
    public async Task QueryCursorPagedAsync_WhenWhereOnlyInIdentifierCommentSubqueryDollarQuoteOrPriorUnionBranch_AppendsTopLevelWhere(string baseSql)
    {
        var customers = GenerateCustomers(2, startId: 1);
        string? capturedSql = null;
        using var connection = new TestAdoConnection
        {
            ReaderFactory = (sql, _) => { capturedSql = sql; return CreateDefaultCustomerReader(customers); }
        };
        var parameters = new CursorPaginationParameters { First = 5, After = "10" };

        await ExecuteQueryCursorPagedAsync(
            connection,
            baseSql,
            "id",
            parameters,
            c => c.Id.ToString());

        capturedSql.Should().Contain($"{baseSql} WHERE id > {CursorParameterPlaceholder("__cursorValue")}");
    }

    [Fact]
    public async Task QueryCursorPagedAsync_WithTopLevelGroupByClause_InsertsWhereOrAndBeforeGroupBy()
    {
        var customers = GenerateCustomers(2, startId: 1);
        string? capturedNoWhere = null;
        using var connection1 = new TestAdoConnection
        {
            ReaderFactory = (sql, _) => { capturedNoWhere = sql; return CreateDefaultCustomerReader(customers); }
        };
        var parameters = new CursorPaginationParameters { First = 5, After = "10" };

        await ExecuteQueryCursorPagedAsync(
            connection1,
            "SELECT id, name, email FROM customers GROUP BY id, name, email",
            "id",
            parameters,
            c => c.Id.ToString());

        capturedNoWhere.Should().Contain(
            $"SELECT id, name, email FROM customers WHERE id > {CursorParameterPlaceholder("__cursorValue")} GROUP BY id, name, email ORDER BY id ASC");

        string? capturedWithWhere = null;
        using var connection2 = new TestAdoConnection
        {
            ReaderFactory = (sql, _) => { capturedWithWhere = sql; return CreateDefaultCustomerReader(customers); }
        };

        await ExecuteQueryCursorPagedAsync(
            connection2,
            "SELECT id, name, email FROM customers WHERE active = 1 GROUP BY id, name, email HAVING COUNT(*) > 0",
            "id",
            parameters,
            c => c.Id.ToString());

        capturedWithWhere.Should().Contain(
            $"SELECT id, name, email FROM customers WHERE active = 1 AND id > {CursorParameterPlaceholder("__cursorValue")} GROUP BY id, name, email HAVING COUNT(*) > 0 ORDER BY id ASC");
    }

    [Theory]
    [InlineData("[id\"")]
    [InlineData("\"id]")]
    [InlineData("`id\"")]
    [InlineData("a.b.c")]
    [InlineData("id\0")]
    public async Task QueryCursorPagedAsync_WhenCursorColumnHasUnbalancedQuotesOrTooManySegments_ThrowsArgumentException(string invalidCol)
    {
        using var connection = new TestAdoConnection();
        var parameters = new CursorPaginationParameters { First = 5 };

        var act = () => ExecuteQueryCursorPagedAsync(
            connection,
            "SELECT * FROM customers",
            invalidCol,
            parameters,
            c => c.Id.ToString());

        await act.Should().ThrowAsync<ArgumentException>().WithParameterName("cursorColumn");
    }

    [Theory]
    [InlineData("SELECT id, $$unclosed WHERE active = 1")]
    [InlineData("SELECT id, $tag$unclosed WHERE active = 1")]
    public async Task QueryCursorPagedAsync_WhenUnterminatedDollarQuotePresent_TerminatesScanSafely(string baseSql)
    {
        var customers = GenerateCustomers(2, startId: 1);
        string? capturedSql = null;
        using var connection = new TestAdoConnection
        {
            ReaderFactory = (sql, _) => { capturedSql = sql; return CreateDefaultCustomerReader(customers); }
        };
        var parameters = new CursorPaginationParameters { First = 5, After = "10" };

        await ExecuteQueryCursorPagedAsync(
            connection,
            baseSql,
            "id",
            parameters,
            c => c.Id.ToString());

        capturedSql.Should().Contain($"{baseSql} WHERE id > {CursorParameterPlaceholder("__cursorValue")}");
    }

    [Fact]
    public async Task QueryCursorPagedAsync_WithBeforeOnlyAndOmittedLast_ExecutesBackwardKeysetQuery()
    {
        // Reader simulates DESC result from SQL before Reverse() restores ascending order
        var descCustomers = new List<Customer>
        {
            new(9, "Customer 9", "c9@example.com"),
            new(8, "Customer 8", "c8@example.com")
        };
        string? capturedSql = null;
        using var connection = new TestAdoConnection
        {
            ReaderFactory = (sql, _) => { capturedSql = sql; return CreateDefaultCustomerReader(descCustomers); }
        };
        var parameters = new CursorPaginationParameters { Before = "10" };

        var result = await ExecuteQueryCursorPagedAsync(
            connection,
            "SELECT id, name, email FROM customers",
            "id",
            parameters,
            c => c.Id.ToString());

        capturedSql.Should().Contain($"WHERE id < {CursorParameterPlaceholder("__cursorValue")}");
        capturedSql.Should().Contain("ORDER BY id DESC");
        result.Select(c => c.Id).Should().Equal(8, 9);
        result.StartCursor.Should().Be("8");
        result.EndCursor.Should().Be("9");
        result.HasNextPage.Should().BeTrue();
        result.HasPreviousPage.Should().BeFalse();
    }

    [Fact]
    public async Task QueryCursorPagedTyped_GuardsAndExecutionForwardBackwardFormatterDbType_BehaveAsContracted()
    {
        var pForward = new CursorPaginationParameters { First = 2, After = "10" };
        await ((Func<Task>)(() => ExecuteQueryCursorPagedTypedAsync<long>(null!, "SELECT * FROM customers", "id", pForward, c => c.Id, long.Parse)))
            .Should().ThrowAsync<ArgumentNullException>().WithParameterName("connection");

        using var conn = new TestAdoConnection
        {
            ReaderFactory = (_, _) => CreateDefaultCustomerReader(GenerateCustomers(3, startId: 11))
        };

        await ((Func<Task>)(() => ExecuteQueryCursorPagedTypedAsync<long>(conn, "   ", "id", pForward, c => c.Id, long.Parse)))
            .Should().ThrowAsync<ArgumentException>().WithParameterName("sql");

        await ((Func<Task>)(() => ExecuteQueryCursorPagedTypedAsync<long>(conn, "SELECT * FROM customers", " ", pForward, c => c.Id, long.Parse)))
            .Should().ThrowAsync<ArgumentException>().WithParameterName("cursorColumn");

        await ((Func<Task>)(() => ExecuteQueryCursorPagedTypedAsync<long>(conn, "SELECT * FROM customers", "id; DROP TABLE x", pForward, c => c.Id, long.Parse)))
            .Should().ThrowAsync<ArgumentException>().WithParameterName("cursorColumn");

        await ((Func<Task>)(() => ExecuteQueryCursorPagedTypedAsync<long>(conn, "SELECT * FROM customers", "id", pForward, null!, long.Parse)))
            .Should().ThrowAsync<ArgumentNullException>().WithParameterName("cursorSelector");

        await ((Func<Task>)(() => ExecuteQueryCursorPagedTypedAsync<long>(conn, "SELECT * FROM customers", "id", pForward, c => c.Id, null!)))
            .Should().ThrowAsync<ArgumentNullException>().WithParameterName("cursorParser");

        await ((Func<Task>)(() => ExecuteQueryCursorPagedTypedAsync<long>(conn, "SELECT id FROM customers ORDER BY id", "id", pForward, c => c.Id, long.Parse)))
            .Should().ThrowAsync<ArgumentException>().WithParameterName("sql").WithMessage("*top-level ORDER BY*");

        // Forward with explicit DbType, custom formatter, param, transaction, commandTimeout
        string? capturedForwardSql = null;
        conn.ReaderFactory = (sql, _) => { capturedForwardSql = sql; return CreateDefaultCustomerReader(GenerateCustomers(3, startId: 11)); };
        var tx = Substitute.For<DbTransaction>();
        var forwardRes = await ExecuteQueryCursorPagedTypedAsync<long>(
            conn,
            "SELECT id, name, email FROM customers WHERE tag = @Tag;",
            "id",
            pForward,
            c => c.Id,
            s => long.Parse(s, System.Globalization.CultureInfo.InvariantCulture),
            cursorFormatter: id => $"K:{id}",
            cursorDbType: DbType.Int64,
            param: new { Tag = "vip" },
            transaction: tx,
            commandTimeout: 25);

        capturedForwardSql.Should().Contain($"WHERE tag = @Tag AND id > {CursorParameterPlaceholder("__cursorValue")} ORDER BY id ASC {ExpectedCursorLimitClause(3)}");
        conn.Spy.LastParameters!["Tag"].Value.Should().Be("vip");
        conn.Spy.LastParameters[ExpectedCursorParameterName].Value.Should().Be(10L);
        forwardRes.Count.Should().Be(2);
        forwardRes.StartCursor.Should().Be("K:11");
        forwardRes.EndCursor.Should().Be("K:12");
        forwardRes.HasNextPage.Should().BeTrue();
        forwardRes.HasPreviousPage.Should().BeTrue();

        // Backward with default formatter (null) reverses rows and uses InvariantCulture
        var descRows = new List<Customer> { new(19, "C19", "e19"), new(18, "C18", "e18"), new(17, "C17", "e17") };
        string? capturedBackSql = null;
        conn.ReaderFactory = (sql, _) => { capturedBackSql = sql; return CreateDefaultCustomerReader(descRows); };
        var backRes = await ExecuteQueryCursorPagedTypedAsync<long>(
            conn,
            "SELECT id, name, email FROM customers",
            "id",
            new CursorPaginationParameters { Last = 2, Before = "20" },
            c => c.Id,
            s => long.Parse(s, System.Globalization.CultureInfo.InvariantCulture));

        capturedBackSql.Should().Contain($"WHERE id < {CursorParameterPlaceholder("__cursorValue")} ORDER BY id DESC {ExpectedCursorLimitClause(3)}");
        conn.Spy.LastParameters![ExpectedCursorParameterName].Value.Should().Be(20L);
        backRes.Select(c => c.Id).Should().Equal(18L, 19L);
        backRes.StartCursor.Should().Be("18");
        backRes.EndCursor.Should().Be("19");
        backRes.HasNextPage.Should().BeTrue();
        backRes.HasPreviousPage.Should().BeTrue();

        // Last without Before defaults to DESC without WHERE predicate
        string? capturedLastOnly = null;
        conn.ReaderFactory = (sql, _) => { capturedLastOnly = sql; return CreateDefaultCustomerReader([]); };
        var emptyTyped = await ExecuteQueryCursorPagedTypedAsync<long>(
            conn,
            "SELECT id, name, email FROM customers",
            "id",
            new CursorPaginationParameters { Last = 4 },
            c => c.Id,
            s => long.Parse(s, System.Globalization.CultureInfo.InvariantCulture));
        capturedLastOnly.Should().Be($"SELECT id, name, email FROM customers ORDER BY id DESC {ExpectedCursorLimitClause(5)}");
        emptyTyped.StartCursor.Should().BeNull();
        emptyTyped.EndCursor.Should().BeNull();

        // Before without Last uses backward keyset path + trailing line comment uses '\n' + null formatter value -> string.Empty
        string? capturedBeforeOnlySql = null;
        conn.ReaderFactory = (sql, _) => { capturedBeforeOnlySql = sql; return CreateDefaultCustomerReader(new List<Customer> { new(5, null!, "e5") }); };
        var beforeOnlyTyped = await ExecuteQueryCursorPagedTypedAsync<string>(
            conn,
            "SELECT id, name, email FROM customers -- eof",
            "id",
            new CursorPaginationParameters { Before = "10" },
            c => c.Name,
            s => s);
        capturedBeforeOnlySql.Should().Be($"SELECT id, name, email FROM customers -- eof\nWHERE id < {CursorParameterPlaceholder("__cursorValue")} ORDER BY id DESC {ExpectedCursorLimitClause(11)}");
        beforeOnlyTyped.StartCursor.Should().Be(string.Empty);

        string? capturedCommentNoCursor = null;
        conn.ReaderFactory = (sql, _) => { capturedCommentNoCursor = sql; return CreateDefaultCustomerReader([]); };
        await ExecuteQueryCursorPagedTypedAsync<long>(
            conn,
            "SELECT id, name, email FROM customers -- eof",
            "id",
            new CursorPaginationParameters { First = 2 },
            c => c.Id,
            long.Parse);
        capturedCommentNoCursor.Should().Be($"SELECT id, name, email FROM customers -- eof\nORDER BY id ASC {ExpectedCursorLimitClause(3)}");
    }

    [Fact]
    public async Task QueryCursorPagedAsync_SqlLexerEdgeCasesCommentsQuotesSetOpsAndTailClauses_ParseAndAppendAccurately()
    {
        var customers = GenerateCustomers(2, startId: 1);
        string? capturedSql = null;
        using var conn = new TestAdoConnection
        {
            ReaderFactory = (sql, _) => { capturedSql = sql; return CreateDefaultCustomerReader(customers); },
            ScalarFactory = (_, _) => 2L
        };

        // 1. Two-part qualified column + Last without Before on string cursor + invalid cursor message + First+Before forward precedence
        await ExecuteQueryCursorPagedAsync(conn, "SELECT u.id, u.name, u.email FROM users u", "u.id", new CursorPaginationParameters { Last = 3 }, c => c.Id.ToString());
        capturedSql.Should().Be($"SELECT u.id, u.name, u.email FROM users u ORDER BY u.id DESC {ExpectedCursorLimitClause(4)}");

        await ((Func<Task>)(() => ExecuteQueryCursorPagedAsync(conn, "SELECT id FROM c", "id;drop", new CursorPaginationParameters { First = 2 }, c => c.Id.ToString())))
            .Should().ThrowAsync<ArgumentException>().WithParameterName("cursorColumn").WithMessage("Invalid cursor column name*");
        await ((Func<Task>)(() => ExecuteQueryCursorPagedTypedAsync<long>(conn, "SELECT id FROM c", "id;drop", new CursorPaginationParameters { First = 2 }, c => c.Id, long.Parse)))
            .Should().ThrowAsync<ArgumentException>().WithParameterName("cursorColumn").WithMessage("Invalid cursor column name*");

        await ExecuteQueryPagedAsync(conn, "SELECT id FROM c", "SELECT COUNT(*) FROM c", PaginationParameters.Create(1, 5));
        capturedSql.Should().Be($"SELECT id FROM c {ExpectedOffsetClause(0, 5)}");
        await ExecuteQueryPagedAsync(conn, "SELECT id FROM c;", "SELECT COUNT(*) FROM c;", PaginationParameters.Create(1, 5));
        capturedSql.Should().Be($"SELECT id FROM c {ExpectedOffsetClause(0, 5)}");
        await ExecuteQueryPagedAsync(conn, "SELECT id FROM c -- c1", "SELECT COUNT(*) FROM c -- c2", PaginationParameters.Create(1, 5));
        capturedSql.Should().Be($"SELECT id FROM c -- c1\n{ExpectedOffsetClause(0, 5)}");

        await ExecuteQueryPagedAsync(conn, "SELECT 'a'", "SELECT COUNT(*) FROM c", PaginationParameters.Create(1, 5));
        capturedSql.Should().Be($"SELECT 'a' {ExpectedOffsetClause(0, 5)}");
        await ExecuteQueryCursorPagedAsync(conn, "SELECT id FROM c;", "id", new CursorPaginationParameters { First = 2 }, c => c.Id.ToString());
        capturedSql.Should().Be($"SELECT id FROM c ORDER BY id ASC {ExpectedCursorLimitClause(3)}");
        await ExecuteQueryCursorPagedTypedAsync<NullToStringCursor>(
            conn, "SELECT id, name, email FROM customers", "id",
            new CursorPaginationParameters { First = 2 },
            _ => new NullToStringCursor(),
            _ => new NullToStringCursor())
            .ContinueWith(t => t.Result.StartCursor.Should().Be(string.Empty), TaskScheduler.Default);
        conn.ReaderFactory = (sql, _) => { capturedSql = sql; return CreateDefaultCustomerReader(customers); };

        await ExecuteQueryCursorPagedAsync(conn, "SELECT id, name, email FROM customers -- eof", "id", new CursorPaginationParameters { First = 2 }, c => c.Id.ToString());
        capturedSql.Should().Be($"SELECT id, name, email FROM customers -- eof\nORDER BY id ASC {ExpectedCursorLimitClause(3)}");

        // 2. Trailing semicolon + trailing '--' comment uses '\n' separator on BOTH QueryCursorPagedAsync and QueryPagedAsync
        await ExecuteQueryCursorPagedAsync(conn, "SELECT id, name, email FROM customers; -- eof", "id", new CursorPaginationParameters { First = 2 }, c => c.Id.ToString());
        capturedSql.Should().Be($"SELECT id, name, email FROM customers\nORDER BY id ASC {ExpectedCursorLimitClause(3)}");

        await ExecuteQueryCursorPagedAsync(conn, "SELECT id, name, email FROM customers -- eof", "id", new CursorPaginationParameters { First = 2, After = "5" }, c => c.Id.ToString());
        capturedSql.Should().Be($"SELECT id, name, email FROM customers -- eof\nWHERE id > {CursorParameterPlaceholder("__cursorValue")} ORDER BY id ASC {ExpectedCursorLimitClause(3)}");

        await ExecuteQueryCursorPagedAsync(conn, "SELECT id, name, email FROM customers -- c1\n; -- c2", "id", new CursorPaginationParameters { First = 2, After = "5" }, c => c.Id.ToString());
        capturedSql.Should().Be($"SELECT id, name, email FROM customers -- c1\nWHERE id > {CursorParameterPlaceholder("__cursorValue")} ORDER BY id ASC {ExpectedCursorLimitClause(3)}");

        await ExecuteQueryPagedAsync(conn, "SELECT id FROM c; -- c1", "SELECT COUNT(*) FROM c;", PaginationParameters.Create(1, 5));
        capturedSql.Should().Contain("\n" + ExpectedOffsetClause(0, 5));

        // 3. Top-level ORDER BY throws on string cursor too
        await ((Func<Task>)(() => ExecuteQueryCursorPagedAsync(conn, "SELECT id FROM c ORDER BY id", "id", new CursorPaginationParameters { First = 5 }, c => c.Id.ToString())))
            .Should().ThrowAsync<ArgumentException>().WithParameterName("sql").WithMessage("*top-level ORDER BY*");

        // 4. Constructs followed by WHERE active = 1 prove closers/escapes/depths did NOT swallow top-level WHERE or expose hidden keywords
        var afterOnly = new CursorPaginationParameters { First = 2, After = "5" };
        string[] mustDetectExistingWhereSqls =
        [
            "SELECT id, 'a''b' AS s FROM c WHERE active = 1",
            "SELECT id FROM c WHERE x = ''",
            "/* c */ SELECT id FROM c WHERE active = 1",
            "'WHERE' SELECT id FROM c WHERE active = 1",
            "SELECT 'a'WHERE active = 1",
            "SELECT /*c*/WHERE active = 1",
            "SELECT () FROM c WHERE active = 1",
            "SELECT id, \"col\"\"WHERE\" FROM c WHERE active = 1",
            "SELECT id, q'[it's ] WHERE]' FROM c WHERE active = 1",
            "SELECT id, Q'{it's } ORDER BY}' FROM c WHERE active = 1",
            "SELECT id, q'<it's > GROUP>' FROM c WHERE active = 1",
            "SELECT id, q'(it's ) HAVING)' FROM c WHERE active = 1",
            "SELECT id, q'|it's | WHERE|' FROM c WHERE active = 1",
            "q'[it's WHERE]' SELECT id FROM c WHERE active = 1",
            "SELECT id, aq'[a]' FROM c WHERE z = ']' AND active = 1",
            "SELECT id, _q'[a]' FROM c WHERE z = ']' AND active = 1",
            "SELECT id, $q'[a]' FROM c WHERE z = ']' AND active = 1",
            "SELECT id, @q'[a]' FROM c WHERE z = ']' AND active = 1",
            "SELECT id, t.q'[a]' FROM c WHERE z = ']' AND active = 1",
            "SELECT id, aq'[' FROM c WHERE active = 1",
            "SELECT 1q'[' FROM c WHERE active = 1",
            "SELECT id, _q'[' FROM c WHERE active = 1",
            "SELECT id, $q'[' FROM c WHERE active = 1",
            "SELECT id, $a$$a$ FROM c WHERE active = 1",
            "SELECT id FROM c /* ' ORDER BY id */ WHERE active = 1",
            "SELECT id FROM c /* a * b / c */ WHERE active = 1",
            "SELECT id FROM c /*/*/ WHERE active = 1",
            "SELECT id, (SELECT 1 FROM inner_tbl) FROM c WHERE active = 1",
            "SELECT id FROM ((SELECT id FROM c2)) sub WHERE active = 1",
            "SELECT id FROM c ) WHERE active = 1",
            "SELECT id, $$it's WHERE$$ FROM c WHERE active = 1",
            "SELECT id, $_tag$it's ORDER BY$_tag$ FROM c WHERE active = 1",
            "SELECT id, $a_1$it's ORDER BY$a_1$ FROM c WHERE active = 1",
            "$a$it's$a$ SELECT id FROM c WHERE active = 1",
            "SELECT $a$1234$a$ FROM c WHERE active = 1",
            "SELECT id, $1, x FROM c WHERE active = 1",
            "SELECT id FROM c -- comment ORDER BY id\nWHERE active = 1",
            "SELECT 1 FROM c\n-- comment\nWHERE active = 1",
            "SELECT id, _ FROM c WHERE active = 1",
            "SELECT id FROM c WHERE x = t.WHERE AND y = @WHERE AND z = :WHERE AND w = $WHERE AND h = #WHERE"
        ];

        foreach (var baseSql in mustDetectExistingWhereSqls)
        {
            await ExecuteQueryCursorPagedAsync(conn, baseSql, "id", afterOnly, c => c.Id.ToString());
            capturedSql.Should().Contain($"AND id > {CursorParameterPlaceholder("__cursorValue")}", $"Expected AND for: {baseSql}");
        }

        // Constructs that have NO top-level WHERE (or reset via UNION/INTERSECT/EXCEPT/MINUS) or terminate safely at EOF
        string[] mustAppendWhereSqls =
        [
            "SELECT _WHERE FROM c",
            "SELECT t.WHERE FROM c",
            "SELECT @WHERE FROM c",
            "SELECT :WHERE FROM c",
            "SELECT $WHERE FROM c",
            "SELECT #WHERE FROM c",
            "SELECT id FROM c GROUP BY_x",
            "SELECT id FROM c GROUP BY$x",
            "SELECT id FROM c GROUP BY#x",
            "SELECT id FROM c GROUP",
            "SELECT id FROM c WHERE a = 1 INTERSECT SELECT id FROM c2",
            "SELECT id FROM c WHERE a = 1 EXCEPT SELECT id FROM c2",
            "SELECT id FROM c WHERE a = 1 MINUS SELECT id FROM c2",
            "SELECT id FROM c WHERE a = 1 ORDER BY id UNION SELECT id FROM c2",
            "SELECT id FROM c /* unclosed",
            "SELECT id FROM c /*/",
            "SELECT id FROM c /",
            "SELECT id, $tag",
            "SELECT id, $",
            "SELECT id, q'",
            "SELECT id, q'[unclosed",
            "SELECT id, 'a'' WHERE ''b' FROM c",
            "SELECT id FROM c /* a * WHERE */",
            "SELECT id FROM c /* *",
            "SELECT id, q'[a]",
            "SELECT $$a$$' WHERE active = 1"
        ];

        foreach (var baseSql in mustAppendWhereSqls)
        {
            await ExecuteQueryCursorPagedAsync(conn, baseSql, "id", afterOnly, c => c.Id.ToString());
            capturedSql.Should().Contain($"WHERE id > {CursorParameterPlaceholder("__cursorValue")}", $"Expected WHERE for: {baseSql}");
        }

        // Comment ending with newline uses space separator (NOT '\n'), and "--" after '\n' at EOF works safely
        await ExecuteQueryCursorPagedAsync(conn, "SELECT id FROM c -- comment\n", "id", afterOnly, c => c.Id.ToString());
        capturedSql.Should().Be($"SELECT id FROM c -- comment\n WHERE id > {CursorParameterPlaceholder("__cursorValue")} ORDER BY id ASC {ExpectedCursorLimitClause(3)}");

        await ExecuteQueryCursorPagedAsync(conn, "SELECT 1 FROM c\n--", "id", afterOnly, c => c.Id.ToString());
        capturedSql.Should().Contain($"\nWHERE id > {CursorParameterPlaceholder("__cursorValue")}");

        await ExecuteQueryCursorPagedAsync(conn, "SELECT id FROM c WHERE active = 1 -", "id", afterOnly, c => c.Id.ToString());
        capturedSql.Should().Contain($"AND id > {CursorParameterPlaceholder("__cursorValue")}");

        await ExecuteQueryCursorPagedAsync(conn, "SELECT id FROM c GROUP BY_x", "id", afterOnly, c => c.Id.ToString());
        capturedSql.Should().Be($"SELECT id FROM c GROUP BY_x WHERE id > {CursorParameterPlaceholder("__cursorValue")} ORDER BY id ASC {ExpectedCursorLimitClause(3)}");
        await ExecuteQueryCursorPagedAsync(conn, "SELECT id FROM c GROUP BY$x", "id", afterOnly, c => c.Id.ToString());
        capturedSql.Should().Be($"SELECT id FROM c GROUP BY$x WHERE id > {CursorParameterPlaceholder("__cursorValue")} ORDER BY id ASC {ExpectedCursorLimitClause(3)}");
        await ExecuteQueryCursorPagedAsync(conn, "SELECT id FROM c GROUP x", "id", afterOnly, c => c.Id.ToString());
        capturedSql.Should().Be($"SELECT id FROM c GROUP x WHERE id > {CursorParameterPlaceholder("__cursorValue")} ORDER BY id ASC {ExpectedCursorLimitClause(3)}");

        // 5. Tail clauses: HAVING, WINDOW, FOR UPDATE/SHARE/NO/KEY, plus multiple stacked tail clauses
        (string Sql, string Tail)[] tailSqls =
        [
            ("SELECT id FROM c GROUP BY id", "GROUP BY id"),
            ("SELECT id FROM c HAVING COUNT(*) > 0", "HAVING COUNT(*) > 0"),
            ("SELECT id FROM c WINDOW w AS (ORDER BY id)", "WINDOW w AS (ORDER BY id)"),
            ("SELECT id FROM c FOR UPDATE", "FOR UPDATE"),
            ("SELECT id FROM c FOR SHARE", "FOR SHARE"),
            ("SELECT id FROM c FOR NO KEY UPDATE", "FOR NO KEY UPDATE"),
            ("SELECT id FROM c FOR KEY SHARE", "FOR KEY SHARE"),
            ("SELECT id FROM c GROUP BY id HAVING COUNT(*) > 0", "GROUP BY id HAVING COUNT(*) > 0"),
            ("SELECT id FROM c HAVING COUNT(*) > 0 FOR UPDATE", "HAVING COUNT(*) > 0 FOR UPDATE"),
            ("SELECT id FROM c WINDOW w AS (ORDER BY id) FOR UPDATE", "WINDOW w AS (ORDER BY id) FOR UPDATE")
        ];
        foreach (var (baseSql, tail) in tailSqls)
        {
            await ExecuteQueryCursorPagedAsync(conn, baseSql, "id", afterOnly, c => c.Id.ToString());
            capturedSql.Should().Contain($"WHERE id > {CursorParameterPlaceholder("__cursorValue")} {tail} ORDER BY id ASC");
        }

        await ExecuteQueryCursorPagedAsync(conn, "SELECT id, order_col AS grp FROM c WHERE grp = 1 FOR ALL", "id", afterOnly, c => c.Id.ToString());
        capturedSql.Should().Contain($"FOR ALL AND id > {CursorParameterPlaceholder("__cursorValue")}");
    }

    private sealed class NullToStringCursor : IConvertible
    {
        public TypeCode GetTypeCode() => TypeCode.Object;
        public string ToString(IFormatProvider? provider) => null!;
        public bool ToBoolean(IFormatProvider? provider) => false;
        public byte ToByte(IFormatProvider? provider) => 0;
        public char ToChar(IFormatProvider? provider) => '\0';
        public DateTime ToDateTime(IFormatProvider? provider) => default;
        public decimal ToDecimal(IFormatProvider? provider) => 0;
        public double ToDouble(IFormatProvider? provider) => 0;
        public short ToInt16(IFormatProvider? provider) => 0;
        public int ToInt32(IFormatProvider? provider) => 0;
        public long ToInt64(IFormatProvider? provider) => 0;
        public sbyte ToSByte(IFormatProvider? provider) => 0;
        public float ToSingle(IFormatProvider? provider) => 0;
        public object ToType(Type conversionType, IFormatProvider? provider) => this;
        public ushort ToUInt16(IFormatProvider? provider) => 0;
        public uint ToUInt32(IFormatProvider? provider) => 0;
        public ulong ToUInt64(IFormatProvider? provider) => 0;
    }
}

