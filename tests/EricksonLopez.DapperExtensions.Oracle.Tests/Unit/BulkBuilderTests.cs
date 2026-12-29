// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using Dapper;
using EricksonLopez.DapperExtensions.Oracle.Bulk;
using Xunit;

namespace EricksonLopez.DapperExtensions.Oracle.Tests.Unit;

public sealed class BulkBuilderTests
{
    private sealed record Product(int Id, string Name, decimal Price, bool IsActive);

    [Fact]
    public void Build_WithItems_ReturnsInsertAllSqlAndParameters()
    {
        var products = new[]
        {
            new Product(1, "Widget", 9.99m, true),
            new Product(2, "Gadget", 19.99m, false)
        };

        var (sql, parameters) = BulkBuilder.From(products)
            .Table("products")
            .Column("id", p => p.Id)
            .Column("name", p => p.Name)
            .Column("price", p => p.Price)
            .Column("is_active", p => p.IsActive)
            .Build();

        sql.Should().NotBeNullOrWhiteSpace();
        sql.Should().StartWith("INSERT ALL");
        sql.Should().Contain("INTO \"PRODUCTS\"");
        sql.Should().Contain("\"ID\"");
        sql.Should().Contain("\"NAME\"");
        sql.Should().Contain("\"PRICE\"");
        sql.Should().Contain("\"IS_ACTIVE\"");
        sql.Should().Contain(":p0_0");
        sql.Should().Contain(":p0_1");
        sql.Should().Contain(":p0_2");
        sql.Should().Contain(":p0_3");
        sql.Should().Contain(":p1_0");
        sql.Should().Contain(") INTO \"PRODUCTS\" (");
        sql.Should().EndWith("SELECT 1 FROM DUAL");

        parameters.Should().NotBeNull();
        parameters!.Get<int>("p0_0").Should().Be(1);
        parameters.Get<string>("p0_1").Should().Be("Widget");
        parameters.Get<decimal>("p0_2").Should().Be(9.99m);
        parameters.Get<bool>("p0_3").Should().BeTrue();

        parameters.Get<int>("p1_0").Should().Be(2);
        parameters.Get<string>("p1_1").Should().Be("Gadget");
        parameters.Get<decimal>("p1_2").Should().Be(19.99m);
        parameters.Get<bool>("p1_3").Should().BeFalse();
    }

    [Fact]
    public void Build_WithEmptyCollection_ReturnsNullSqlAndParameters()
    {
        var products = Array.Empty<Product>();

        var (sql, parameters) = BulkBuilder.From(products)
            .Table("products")
            .Column("id", p => p.Id)
            .Build();

        sql.Should().BeNull();
        parameters.Should().BeNull();
    }

    [Fact]
    public void Build_WithoutTable_ThrowsInvalidOperationException()
    {
        var products = new[] { new Product(1, "A", 1m, true) };

        var act = () => BulkBuilder.From(products)
            .Column("id", p => p.Id)
            .Build();

        act.Should().Throw<InvalidOperationException>().WithMessage("*Table name*");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Table_WithInvalidName_ThrowsArgumentException(string? invalidName)
    {
        var products = new[] { new Product(1, "A", 1m, true) };
        var builder = BulkBuilder.From(products);

        var act = () => builder.Table(invalidName!);
        act.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Column_WithInvalidColumnName_ThrowsArgumentException(string? invalidColumn)
    {
        var products = new[] { new Product(1, "A", 1m, true) };
        var builder = BulkBuilder.From(products);

        var act = () => builder.Column(invalidColumn!, p => p.Id);
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Column_WithNullSelector_ThrowsArgumentNullException()
    {
        var products = new[] { new Product(1, "A", 1m, true) };
        var builder = BulkBuilder.From(products);

        var act = () => builder.Column("id", null!);
        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void Build_WithoutColumns_ThrowsInvalidOperationException()
    {
        var products = new[] { new Product(1, "A", 1m, true) };

        var act = () => BulkBuilder.From(products)
            .Table("products")
            .Build();

        act.Should().Throw<InvalidOperationException>().WithMessage("*column*");
    }

    [Fact]
    public void Build_SingleRow_ProducesCorrectInsertAll()
    {
        var products = new[] { new Product(1, "Widget", 9.99m, true) };

        var (sql, _) = BulkBuilder.From(products)
            .Table("products")
            .Column("id", p => p.Id)
            .Column("name", p => p.Name)
            .Build();

        sql.Should().Contain("INTO \"PRODUCTS\" (\"ID\", \"NAME\") VALUES (:p0_0, :p0_1)");
        var intoCount = sql!.Split("INTO").Length - 1;
        intoCount.Should().Be(1);
    }

    [Fact]
    public void Build_MultipleRows_ProducesMultipleIntoClauses()
    {
        var products = Enumerable.Range(1, 3)
            .Select(i => new Product(i, $"P{i}", i * 10m, true))
            .ToList();

        var (sql, _) = BulkBuilder.From(products)
            .Table("items")
            .Column("id", p => p.Id)
            .Column("name", p => p.Name)
            .Build();

        var intoCount = sql!.Split("INTO").Length - 1;
        intoCount.Should().Be(3);
        sql.Should().Contain(") INTO \"ITEMS\" (");
    }

    [Fact]
    public void Count_ConstructedWithItems_ReflectsNumberOfItems()
    {
        var products = new[]
        {
            new Product(1, "A", 1m, true),
            new Product(2, "B", 2m, false)
        };

        var builder = BulkBuilder.From(products)
            .Table("products")
            .Column("id", p => p.Id);

        builder.Count.Should().Be(2);
    }

    [Fact]
    public void From_WhenItemsNull_ThrowsArgumentNullException()
    {
        IEnumerable<Product> items = null!;
        var act = () => BulkBuilder.From(items);
        act.Should().Throw<ArgumentNullException>().WithParameterName("items");
    }

    [Fact]
    public void Build_WithSchemaQualifiedTableAndEmbeddedQuotes_EscapesIdentifiersProperly()
    {
        var products = new[] { new Product(1, "Widget", 9.99m, true) };

        var (sql, _) = BulkBuilder.From(products)
            .Table("sales.prod\"ucts")
            .Column("col\"id", p => p.Id)
            .Build();

        sql.Should().Contain("INTO \"SALES\".\"PROD\"\"UCTS\" (\"COL\"\"ID\") VALUES (:p0_0)");
    }

    [Fact]
    public void Table_And_Column_WithNullCharacter_ThrowsArgumentException()
    {
        var products = new[] { new Product(1, "Widget", 9.99m, true) };
        var builder = BulkBuilder.From(products);

        var actTable = () => builder.Table("products\0evil");
        actTable.Should().Throw<ArgumentException>().WithParameterName("tableName");

        var actCol = () => builder.Column("id\0evil", p => p.Id);
        actCol.Should().Throw<ArgumentException>().WithParameterName("columnName");
    }

    [Fact]
    public void BuildBatches_WithCustomBatchSize_ChunksItemsAndResetsParameterIndicesPerBatch()
    {
        var products = Enumerable.Range(1, 5)
            .Select(i => new Product(i, $"P{i}", i, true))
            .ToArray();

        var builder = BulkBuilder.From(products)
            .Table("products")
            .Column("id", p => p.Id)
            .Column("name", p => p.Name)
            .BatchSize(2);

        var batches = builder.BuildBatches();

        batches.Should().HaveCount(3);
        batches[0].Sql.Should().Contain("INTO \"PRODUCTS\" (\"ID\", \"NAME\") VALUES (:p0_0, :p0_1) INTO \"PRODUCTS\" (\"ID\", \"NAME\") VALUES (:p1_0, :p1_1)");
        batches[2].Sql.Should().Be("INSERT ALL INTO \"PRODUCTS\" (\"ID\", \"NAME\") VALUES (:p0_0, :p0_1) SELECT 1 FROM DUAL");
        batches[2].Parameters.Get<int>("p0_0").Should().Be(5);

        var (firstSql, _) = builder.Build();
        firstSql.Should().Be(batches[0].Sql);
    }

    [Fact]
    public void Build_WithExplicitlyQuotedLowercaseIdentifiers_PreservesExactCase_AndDefaultBatchCapChunksLargeSets()
    {
        var one = new[] { new Product(1, "Widget", 9.99m, true) };
        var (quotedSql, _) = BulkBuilder.From(one)
            .Table("\"sales\".\"products\"")
            .Column("\"id\"", p => p.Id)
            .Build();
        quotedSql.Should().Contain("INTO \"sales\".\"products\" (\"id\") VALUES (:p0_0)");

        // DefaultMaxRowsPerBatch (500) chunks 1,200 rows into 3 safe INSERT ALL batches automatically
        var large = Enumerable.Range(1, 1_200).Select(i => new Product(i, "P", 1m, true)).ToList();
        var largeBatches = BulkBuilder.From(large)
            .Table("products")
            .Column("id", p => p.Id)
            .BuildBatches();
        largeBatches.Should().HaveCount(3);
    }

    [Fact]
    public void BulkBuilder_ValidationDuplicateNormalizedColumnsAndBuildBatchesGuards_ThrowExpected()
    {
        var item = new[] { new Product(1, "A", 1m, true) };
        var b = BulkBuilder.From(item);

        ((Action)(() => b.Table("a.b.c"))).Should().Throw<ArgumentException>().WithParameterName("tableName");
        ((Action)(() => b.Table("a. "))).Should().Throw<ArgumentException>().WithParameterName("tableName");
        ((Action)(() => b.BatchSize(0))).Should().Throw<ArgumentOutOfRangeException>();

        b.Column("\"id\"", x => x.Id);
        ((Action)(() => b.Column("ID", x => x.Id))).Should().Throw<ArgumentException>().WithMessage("*already been mapped*");

        var (qSql, _) = BulkBuilder.From(item).Table("\"sales.db\".\"p\"\"1\"").Column("a", x => x.Id).Build();
        qSql.Should().Be("INSERT ALL INTO \"sales.db\".\"p\"\"1\" (\"A\") VALUES (:p0_0) SELECT 1 FROM DUAL");

        ((Action)(() => BulkBuilder.From(item).Table("schema."))).Should().Throw<ArgumentException>().WithParameterName("tableName");
        ((Action)(() => BulkBuilder.From(item).Table(".tbl"))).Should().Throw<ArgumentException>().WithParameterName("tableName");
        ((Action)(() => b.Table("tbl\0x"))).Should().Throw<ArgumentException>().WithMessage("*null characters*");
        ((Action)(() => b.Column("col\0x", x => x.Id))).Should().Throw<ArgumentException>().WithMessage("*null characters*");

        var exactTwo = new[] { item[0], item[0] };
        var (exactSql, exactParams) = BulkBuilder.From(exactTwo).Table("t").Column("id", x => x.Id).BatchSize(2).Build();
        exactSql.Should().NotBeNull();
        BulkExtensions.BatchedParametersRegistry.TryGetValue(exactParams!, out _).Should().BeFalse();

        var four = new[] { item[0], item[0], item[0], item[0] };
        BulkBuilder.From(four).Table("t").Column("id", x => x.Id).BatchSize(2).BuildBatches().Should().HaveCount(2);

        ((Action)(() => BulkBuilder.From(item).BuildBatches())).Should().Throw<InvalidOperationException>().WithMessage("*Table name*");
        ((Action)(() => BulkBuilder.From(item).Table("t").BuildBatches())).Should().Throw<InvalidOperationException>().WithMessage("*column*");
        BulkBuilder.From(Array.Empty<Product>()).Table("t").Column("id", x => x.Id).BuildBatches().Should().BeEmpty();
    }
}
