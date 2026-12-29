// Copyright © Erickson Lopez. MIT License.
using System;
using System.Data;
using AwesomeAssertions;
using Dapper;
using EricksonLopez.DapperExtensions.Oracle.TypeHandlers;
using NSubstitute;
using Xunit;

namespace EricksonLopez.DapperExtensions.Oracle.Tests.Unit;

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
        // Using uppercase and mixed-case property names to verify PropertyNameCaseInsensitive = true
        var json = "{\"TAG\":\"oracle_schema\",\"VERSION\":42,\"ISACTIVE\":true}";

        var result = _handler.Parse(json);

        result.Should().NotBeNull();
        result!.Tag.Should().Be("oracle_schema");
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

    private sealed record RegisteredItem(string Tag, int Version);

    [Fact]
    public void RegisterJsonHandler_ValidType_RegistersHandlerInSqlMapper()
    {
        OracleTypeHandlerRegistrar.RegisterJsonHandler<RegisteredItem>();
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        connection.Open();
        var item = new RegisteredItem("active", 2);
        var parameters = new DynamicParameters();
        parameters.Add("item", item);
        var json = connection.ExecuteScalar<string>("SELECT @item", parameters);
        json.Should().Contain("\"tag\":\"active\"");
    }

    [Fact]
    public void JsonTypeHandler_NullGuardsClobThresholdMemoryCharArrayAndObject_WorkAsContracted()
    {
        var actNullInfo = () => new JsonTypeHandler<Metadata>(null!);
        actNullInfo.Should().Throw<ArgumentNullException>().WithParameterName("jsonTypeInfo");

        var actRegNull = () => OracleTypeHandlerRegistrar.RegisterJsonHandler<Metadata>(null!);
        actRegNull.Should().Throw<ArgumentNullException>().WithParameterName("jsonTypeInfo");

        var actNullParam = () => _handler.SetValue(null!, new Metadata("a", 1));
        actNullParam.Should().Throw<ArgumentNullException>().WithParameterName("parameter");

        // Oracle 2000-char Clob boundary vs DbType.String
        var boundaryLen = 2000 - "{\"tag\":\"\",\"version\":1,\"isActive\":false}".Length;
        var oracleParamExact = new global::Oracle.ManagedDataAccess.Client.OracleParameter();
        _handler.SetValue(oracleParamExact, new Metadata(new string('x', boundaryLen), 1));
        oracleParamExact.DbType.Should().Be(DbType.String);

        var oracleParamOver = new global::Oracle.ManagedDataAccess.Client.OracleParameter();
        _handler.SetValue(oracleParamOver, new Metadata(new string('x', boundaryLen + 1), 1));
        oracleParamOver.OracleDbType.Should().Be(global::Oracle.ManagedDataAccess.Client.OracleDbType.Clob);

        _handler.Parse(Array.Empty<byte>()).Should().BeNull();
        _handler.Parse(ReadOnlyMemory<byte>.Empty).Should().BeNull();
        _handler.Parse("   ".ToCharArray()).Should().BeNull();
        _handler.Parse("   ").Should().BeNull();
        _handler.Parse(new Metadata("direct", 4)).Should().Be(new Metadata("direct", 4));

        var validBytes = System.Text.Encoding.UTF8.GetBytes("{\"tag\":\"mem\",\"version\":5}");
        _handler.Parse(validBytes).Should().Be(new Metadata("mem", 5));
        _handler.Parse(new ReadOnlyMemory<byte>(validBytes)).Should().Be(new Metadata("mem", 5));
        _handler.Parse("{\"tag\":\"chars\",\"version\":6}".ToCharArray()).Should().Be(new Metadata("chars", 6));

        var objHandler = new JsonTypeHandler<object>();
        objHandler.Parse("{\"k\":1}").Should().NotBeNull();
    }
}
