// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using Dapper;
using EricksonLopez.DapperExtensions.MySql.Bulk;
using EricksonLopez.DapperExtensions.Testing.Common;
using Xunit;
using Product = EricksonLopez.DapperExtensions.Testing.Common.BulkTestProduct;

namespace EricksonLopez.DapperExtensions.MySql.Tests.Unit;

public sealed class BulkBuilderTests
{

    [Fact]
    public void Build_WithItems_ReturnsSqlAndParameters()
    {
        var id1 = Guid.NewGuid();
        var id2 = Guid.NewGuid();
        var products = new[]
        {
            new Product(id1, "Product A", 10.5m, true),
            new Product(id2, "Product B", 20.0m, false)
        };

        var (sql, parameters) = BulkBuilder.From(products)
            .Table("products")
            .Column("id", p => p.Id)
            .Column("name", p => p.Name)
            .Column("price", p => p.Price)
            .Column("is_active", p => p.IsActive)
            .Build();

        sql.Should().NotBeNullOrWhiteSpace();
        sql.Should().Be("INSERT INTO `products` (`id`, `name`, `price`, `is_active`) VALUES (@p0_0, @p0_1, @p0_2, @p0_3), (@p1_0, @p1_1, @p1_2, @p1_3)");

        parameters.Should().NotBeNull();
        parameters!.Get<Guid>("p0_0").Should().Be(id1);
        parameters.Get<string>("p0_1").Should().Be("Product A");
        parameters.Get<decimal>("p0_2").Should().Be(10.5m);
        parameters.Get<bool>("p0_3").Should().BeTrue();

        parameters.Get<Guid>("p1_0").Should().Be(id2);
        parameters.Get<string>("p1_1").Should().Be("Product B");
        parameters.Get<decimal>("p1_2").Should().Be(20.0m);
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
        var products = new[] { new Product(Guid.NewGuid(), "A", 1m, true) };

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
        var products = new[] { new Product(Guid.NewGuid(), "A", 1m, true) };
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
        var products = new[] { new Product(Guid.NewGuid(), "A", 1m, true) };
        var builder = BulkBuilder.From(products);

        var act = () => builder.Column(invalidColumn!, p => p.Id);
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Column_WithNullSelector_ThrowsArgumentNullException()
    {
        var products = new[] { new Product(Guid.NewGuid(), "A", 1m, true) };
        var builder = BulkBuilder.From(products);

        var act = () => builder.Column("id", null!);
        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void Build_WithoutColumns_ThrowsInvalidOperationException()
    {
        var products = new[] { new Product(Guid.NewGuid(), "A", 1m, true) };

        var act = () => BulkBuilder.From(products)
            .Table("products")
            .Build();

        act.Should().Throw<InvalidOperationException>().WithMessage("*column*");
    }

    [Fact]
    public void Build_SingleRow_ProducesCorrectSql()
    {
        var products = new[] { new Product(Guid.NewGuid(), "Widget", 9.99m, true) };

        var (sql, _) = BulkBuilder.From(products)
            .Table("products")
            .Column("id", p => p.Id)
            .Column("name", p => p.Name)
            .Column("price", p => p.Price)
            .Build();

        sql.Should().Be(
            "INSERT INTO `products` (`id`, `name`, `price`) VALUES (@p0_0, @p0_1, @p0_2)");
    }

    [Fact]
    public void Build_MultipleRows_ProducesMultipleValueRows()
    {
        var products = Enumerable.Range(1, 3)
            .Select(i => new Product(Guid.NewGuid(), $"P{i}", i * 10m, true))
            .ToList();

        var (sql, _) = BulkBuilder.From(products)
            .Table("items")
            .Column("id", p => p.Id)
            .Column("name", p => p.Name)
            .Build();

        sql.Should().Contain("@p0_0, @p0_1");
        sql.Should().Contain("@p1_0, @p1_1");
        sql.Should().Contain("@p2_0, @p2_1");
    }

    [Fact]
    public void Count_ConstructedWithItems_ReflectsNumberOfItems()
    {
        var products = new[]
        {
            new Product(Guid.NewGuid(), "A", 1m, true),
            new Product(Guid.NewGuid(), "B", 2m, false)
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
    public void Build_WithSchemaQualifiedTableAndEmbeddedBackticks_EscapesIdentifiersProperly()
    {
        var products = new[] { new Product(Guid.NewGuid(), "Widget", 9.99m, true) };

        var (sql, _) = BulkBuilder.From(products)
            .Table("sales.prod`ucts")
            .Column("col`id", p => p.Id)
            .Build();

        sql.Should().Be("INSERT INTO `sales`.`prod``ucts` (`col``id`) VALUES (@p0_0)");
    }

    [Fact]
    public void Table_And_Column_WithNullCharacter_ThrowsArgumentException()
    {
        var products = new[] { new Product(Guid.NewGuid(), "Widget", 9.99m, true) };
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
            .Select(i => new Product(Guid.NewGuid(), $"P{i}", i, true))
            .ToArray();

        var builder = BulkBuilder.From(products)
            .Table("products")
            .Column("id", p => p.Id)
            .Column("name", p => p.Name)
            .BatchSize(2);

        var batches = builder.BuildBatches();

        batches.Should().HaveCount(3);
        batches[0].Sql.Should().Be("INSERT INTO `products` (`id`, `name`) VALUES (@p0_0, @p0_1), (@p1_0, @p1_1)");
        batches[1].Sql.Should().Be("INSERT INTO `products` (`id`, `name`) VALUES (@p0_0, @p0_1), (@p1_0, @p1_1)");
        batches[2].Sql.Should().Be("INSERT INTO `products` (`id`, `name`) VALUES (@p0_0, @p0_1)");
        batches[2].Parameters.Get<string>("p0_1").Should().Be("P5");

        var (firstSql, _) = builder.Build();
        firstSql.Should().Be(batches[0].Sql);
    }

    [Fact]
    public void BulkBuilder_ValidationTrailingWhitespaceDuplicateNormalizedColumnsAndBuildBatchesGuards_ThrowExpected()
    {
        var item = new[] { new Product(Guid.NewGuid(), "A", 1m, true) };
        var b = BulkBuilder.From(item);

        ((Action)(() => b.Table("a.b.c"))).Should().Throw<ArgumentException>().WithParameterName("tableName").WithMessage("*Expected 'table'*");
        ((Action)(() => b.Table("tbl\0x"))).Should().Throw<ArgumentException>().WithMessage("*null characters*");
        ((Action)(() => b.Table("tbl "))).Should().Throw<ArgumentException>().WithParameterName("tableName").WithMessage("*trailing whitespace*");
        ((Action)(() => b.Table("schema.tbl "))).Should().Throw<ArgumentException>().WithParameterName("tableName");
        ((Action)(() => b.Column("col ", x => x.Id))).Should().Throw<ArgumentException>().WithParameterName("columnName").WithMessage("*trailing whitespace*");
        ((Action)(() => b.Column("col\0x", x => x.Id))).Should().Throw<ArgumentException>().WithMessage("*null characters*");
        ((Action)(() => b.BatchSize(0))).Should().Throw<ArgumentOutOfRangeException>();

        b.Column("`id`", x => x.Id);
        ((Action)(() => b.Column("ID", x => x.Id))).Should().Throw<ArgumentException>().WithMessage("*already been mapped*");

        var (qSql, _) = BulkBuilder.From(item).Table("`sa``les.db`.`p`").Column("a", x => x.Id).Build();
        qSql.Should().Be("INSERT INTO `sa``les.db`.`p` (`a`) VALUES (@p0_0)");

        ((Action)(() => BulkBuilder.From(item).Table("schema."))).Should().Throw<ArgumentException>().WithParameterName("tableName");
        ((Action)(() => BulkBuilder.From(item).Table(".tbl"))).Should().Throw<ArgumentException>().WithParameterName("tableName");
        var exactTwo = new[] { item[0], item[0] };
        var (exactSql, exactParams) = BulkBuilder.From(exactTwo).Table("t").Column("id", x => x.Id).BatchSize(2).Build();
        exactSql.Should().NotBeNull();
        BulkExtensions.BatchedParametersRegistry.TryGetValue(exactParams!, out _).Should().BeFalse();

        // Exact multiple of batchSize (4 items / batchSize 2 = 2 batches, NOT 3 empty batch)
        var four = new[] { item[0], item[0], item[0], item[0] };
        BulkBuilder.From(four).Table("t").Column("id", x => x.Id).BatchSize(2).BuildBatches().Should().HaveCount(2);

        ((Action)(() => BulkBuilder.From(item).BuildBatches())).Should().Throw<InvalidOperationException>().WithMessage("*Table name*");
        ((Action)(() => BulkBuilder.From(item).Table("t").BuildBatches())).Should().Throw<InvalidOperationException>().WithMessage("*column*");
        BulkBuilder.From(Array.Empty<Product>()).Table("t").Column("id", x => x.Id).BuildBatches().Should().BeEmpty();
    }
}
