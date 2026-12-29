// Copyright © Erickson Lopez. MIT License.
using System;
using System.Data;
using AwesomeAssertions;
using Dapper;
using EricksonLopez.DapperExtensions.PostgreSql.TypeHandlers;
using Npgsql;
using NpgsqlTypes;
using NSubstitute;
using Xunit;

namespace EricksonLopez.DapperExtensions.PostgreSql.Tests.Unit;

public sealed class JsonbTypeHandlerTests
{
    private sealed record TestData(int Id, string Name);

    [Fact]
    public void SetValue_WithNullValue_SetsDBNull()
    {
        var handler = new JsonbTypeHandler<TestData>();
        var parameter = Substitute.For<IDbDataParameter>();

        handler.SetValue(parameter, null);

        parameter.Value.Should().Be(DBNull.Value);
    }

    [Fact]
    public void SetValue_WithValidObject_SetsJsonAndNpgsqlDbType()
    {
        var handler = new JsonbTypeHandler<TestData>();
        var parameter = new NpgsqlParameter();

        var data = new TestData(1, "TestName");
        handler.SetValue(parameter, data);

        parameter.Value.Should().Be("{\"id\":1,\"name\":\"TestName\"}");
        parameter.NpgsqlDbType.Should().Be(NpgsqlDbType.Jsonb);
    }

    [Fact]
    public void SetValue_WithNonNpgsqlParameter_SetsValue()
    {
        var handler = new JsonbTypeHandler<TestData>();
        var parameter = Substitute.For<IDbDataParameter>();

        var data = new TestData(1, "TestName");
        handler.SetValue(parameter, data);

        parameter.Value.Should().Be("{\"id\":1,\"name\":\"TestName\"}");
    }

    [Fact]
    public void Parse_WithDBNull_ReturnsDefault()
    {
        var handler = new JsonbTypeHandler<TestData>();

        var result = handler.Parse(DBNull.Value);

        result.Should().BeNull();
    }

    [Fact]
    public void Parse_WithNull_ReturnsDefault()
    {
        var handler = new JsonbTypeHandler<TestData>();

        var result = handler.Parse(null!);

        result.Should().BeNull();
    }

    [Fact]
    public void Parse_WithValidJson_ReturnsDeserializedObject()
    {
        var handler = new JsonbTypeHandler<TestData>();
        var json = "{\"id\":42,\"name\":\"ParsedName\"}";

        var result = handler.Parse(json);

        result.Should().NotBeNull();
        result!.Id.Should().Be(42);
        result.Name.Should().Be("ParsedName");
    }

    [Fact]
    public void Parse_WithWeirdCaseJson_ReturnsDeserializedObject_UsingCaseInsensitive()
    {
        var handler = new JsonbTypeHandler<TestData>();
        var json = "{\"iD\":42,\"nAmE\":\"ParsedName\"}";

        var result = handler.Parse(json);

        result.Should().NotBeNull();
        result!.Id.Should().Be(42);
        result.Name.Should().Be("ParsedName");
    }

    [Fact]
    public void Parse_WithMalformedJson_ThrowsJsonException()
    {
        var handler = new JsonbTypeHandler<TestData>();
        var malformedJson = "{invalid-json-payload";

        var act = () => handler.Parse(malformedJson);

        act.Should().Throw<System.Text.Json.JsonException>();
    }

    private sealed record RegisteredItem(string Code);

    [Fact]
    public void NpgsqlTypeHandlerRegistrar_RegisterJsonbHandler_RegistersInSqlMapper()
    {
        NpgsqlTypeHandlerRegistrar.RegisterJsonbHandler<RegisteredItem>();
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        connection.Open();
        var item = new RegisteredItem("PG_JSONB");
        var parameters = new DynamicParameters();
        parameters.Add("item", item);
        var json = connection.ExecuteScalar<string>("SELECT @item", parameters);
        json.Should().Contain("\"code\":\"PG_JSONB\"");
    }

    [Fact]
    public void JsonbTypeHandler_NullGuardsEmptyByteAndReadOnlyMemoryAndCharArray_WorkAsContracted()
    {
        var actNullInfo = () => new JsonbTypeHandler<TestData>(null!);
        actNullInfo.Should().Throw<ArgumentNullException>().WithParameterName("jsonTypeInfo");

        var actRegNull = () => NpgsqlTypeHandlerRegistrar.RegisterJsonbHandler<TestData>(null!);
        actRegNull.Should().Throw<ArgumentNullException>().WithParameterName("jsonTypeInfo");

        var handler = new JsonbTypeHandler<TestData>();
        var actNullParam = () => handler.SetValue(null!, new TestData(1, "A"));
        actNullParam.Should().Throw<ArgumentNullException>().WithParameterName("parameter");

        handler.Parse(Array.Empty<byte>()).Should().BeNull();
        handler.Parse(ReadOnlyMemory<byte>.Empty).Should().BeNull();
        handler.Parse("   ".ToCharArray()).Should().BeNull();

        var validBytes = System.Text.Encoding.UTF8.GetBytes("{\"id\":55,\"name\":\"Mem\"}");
        handler.Parse(new ReadOnlyMemory<byte>(validBytes)).Should().Be(new TestData(55, "Mem"));
        handler.Parse("{\"id\":56,\"name\":\"Chars\"}".ToCharArray()).Should().Be(new TestData(56, "Chars"));
    }
}



