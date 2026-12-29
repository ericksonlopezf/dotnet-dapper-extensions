// Copyright © Erickson Lopez. MIT License.
using System;
using System.Data;
using AwesomeAssertions;
using Dapper;
using EricksonLopez.DapperExtensions.Sqlite.TypeHandlers;
using NSubstitute;
using Xunit;

namespace EricksonLopez.DapperExtensions.Sqlite.Tests.Unit;

public sealed class JsonTypeHandlerTests
{
    private sealed record Metadata(string Tag, int Version, bool IsActive = false);

    private readonly JsonTypeHandler<Metadata> _handler = new();

    [Fact]
    public void SetValue_WithNonNullValue_SerializesToJson()
    {
        var param = Substitute.For<IDbDataParameter>();
        var metadata = new Metadata("active", 2, true);

        _handler.SetValue(param, metadata);

        param.Value.Should().BeOfType<string>();
        var json = (string)param.Value!;
        json.Should().Contain("\"tag\":\"active\"");
        json.Should().Contain("\"version\":2");
        json.Should().Contain("\"isActive\":true");
        param.DbType.Should().Be(DbType.String);
    }

    [Fact]
    public void SetValue_WithNullValue_SetsDbNullValue()
    {
        var param = Substitute.For<IDbDataParameter>();
        _handler.SetValue(param, null);
        param.Value.Should().Be(DBNull.Value);
        param.DbType.Should().Be(DbType.String);
    }

    [Fact]
    public void Parse_WithValidJson_DeserializesCorrectly()
    {
        var json = "{\"tag\":\"active\",\"version\":3,\"isActive\":true}";
        var result = _handler.Parse(json);

        result.Should().NotBeNull();
        result!.Tag.Should().Be("active");
        result.Version.Should().Be(3);
        result.IsActive.Should().BeTrue();
    }

    [Fact]
    public void Parse_WithCaseMismatchedJsonString_DeserializesCorrectlyDueToCaseInsensitiveOptions()
    {
        var json = "{\"TAG\":\"sqlite_db\",\"VERSION\":42,\"ISACTIVE\":true}";

        var result = _handler.Parse(json);

        result.Should().NotBeNull();
        result!.Tag.Should().Be("sqlite_db");
        result.Version.Should().Be(42);
        result.IsActive.Should().BeTrue();
    }

    [Fact]
    public void Parse_WithDbNull_ReturnsDefault()
    {
        var result = _handler.Parse(DBNull.Value);
        result.Should().BeNull();
    }

    [Fact]
    public void Parse_WithNull_ReturnsDefault()
    {
        var result = _handler.Parse(null!);
        result.Should().BeNull();
    }

    private sealed record RegisteredItem(string Code);

    [Fact]
    public void RegisterJsonHandler_ValidType_RegistersHandlerInSqlMapper()
    {
        SqliteTypeHandlerRegistrar.RegisterJsonHandler<RegisteredItem>();
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        connection.Open();
        var item = new RegisteredItem("TEST_CODE");
        var parameters = new DynamicParameters();
        parameters.Add("item", item);
        var json = connection.ExecuteScalar<string>("SELECT @item", parameters);
        json.Should().Contain("\"code\":\"TEST_CODE\"");
    }

    [Fact]
    public void JsonTypeHandler_NullGuardsEmptyByteAndReadOnlyMemoryAndCharArray_WorkAsContracted()
    {
        var actNullInfo = () => new JsonTypeHandler<Metadata>(null!);
        actNullInfo.Should().Throw<ArgumentNullException>().WithParameterName("jsonTypeInfo");

        var actRegNull = () => SqliteTypeHandlerRegistrar.RegisterJsonHandler<Metadata>(null!);
        actRegNull.Should().Throw<ArgumentNullException>().WithParameterName("jsonTypeInfo");

        var actNullParam = () => _handler.SetValue(null!, new Metadata("dark", 1, true));
        actNullParam.Should().Throw<ArgumentNullException>().WithParameterName("parameter");

        _handler.Parse(Array.Empty<byte>()).Should().BeNull();
        _handler.Parse(ReadOnlyMemory<byte>.Empty).Should().BeNull();
        _handler.Parse("   ".ToCharArray()).Should().BeNull();
        _handler.Parse("   ").Should().BeNull();
        _handler.Parse(new Metadata("light", 2, false)).Should().Be(new Metadata("light", 2, false));

        var validBytes = System.Text.Encoding.UTF8.GetBytes("{\"tag\":\"mem\",\"version\":3,\"isActive\":true}");
        _handler.Parse(validBytes).Should().Be(new Metadata("mem", 3, true));
        _handler.Parse(new ReadOnlyMemory<byte>(validBytes)).Should().Be(new Metadata("mem", 3, true));
        _handler.Parse("{\"tag\":\"chars\",\"version\":4,\"isActive\":false}".ToCharArray()).Should().Be(new Metadata("chars", 4, false));
    }
}
