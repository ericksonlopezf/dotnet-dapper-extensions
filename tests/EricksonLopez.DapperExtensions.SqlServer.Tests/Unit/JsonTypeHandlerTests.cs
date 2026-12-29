// Copyright © Erickson Lopez. MIT License.
using System;
using System.Data;
using AwesomeAssertions;
using Dapper;
using EricksonLopez.DapperExtensions.SqlServer.TypeHandlers;
using NSubstitute;
using Xunit;

namespace EricksonLopez.DapperExtensions.SqlServer.Tests.Unit;

public sealed class JsonTypeHandlerTests
{
    private sealed record Metadata(string Role, int Level);

    [Fact]
    public void SetValue_WithNonNullValue_SerializesToJsonStringAndSetsDbType()
    {
        var handler = new JsonTypeHandler<Metadata>();
        var parameter = Substitute.For<IDbDataParameter>();
        var metadata = new Metadata("Admin", 5);

        handler.SetValue(parameter, metadata);

        parameter.Received(1).Value = "{\"role\":\"Admin\",\"level\":5}";
        parameter.Received(1).DbType = DbType.String;
    }

    [Fact]
    public void SetValue_WithNullValue_SetsDBNullAndDbTypeString()
    {
        var handler = new JsonTypeHandler<Metadata>();
        var parameter = Substitute.For<IDbDataParameter>();

        handler.SetValue(parameter, null);

        parameter.Received(1).Value = DBNull.Value;
        parameter.Received(1).DbType = DbType.String;
    }

    [Fact]
    public void Parse_WithDBNull_ReturnsNull()
    {
        var handler = new JsonTypeHandler<Metadata>();
        var result = handler.Parse(DBNull.Value);
        result.Should().BeNull();
    }

    [Fact]
    public void Parse_WithNull_ReturnsNull()
    {
        var handler = new JsonTypeHandler<Metadata>();
        var result = handler.Parse(null!);
        result.Should().BeNull();
    }

    [Fact]
    public void Parse_WithValidJsonString_DeserializesCorrectly()
    {
        var handler = new JsonTypeHandler<Metadata>();
        var json = "{\"ROLE\":\"Manager\",\"level\":3}";

        var result = handler.Parse(json);

        result.Should().NotBeNull();
        result!.Role.Should().Be("Manager");
        result.Level.Should().Be(3);
    }

    private sealed record RegisteredItem(string Role, int Level);

    [Fact]
    public void RegisterJsonHandler_ValidType_RegistersHandlerWithoutException()
    {
        SqlServerTypeHandlerRegistrar.RegisterJsonHandler<RegisteredItem>();
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        connection.Open();
        var item = new RegisteredItem("Admin", 5);
        var parameters = new DynamicParameters();
        parameters.Add("item", item);
        var json = connection.ExecuteScalar<string>("SELECT @item", parameters);
        json.Should().Contain("\"role\":\"Admin\"");
    }

    [Fact]
    public void JsonTypeHandler_NullGuardsEmptyByteAndReadOnlyMemoryAndCharArray_WorkAsContracted()
    {
        var actNullInfo = () => new JsonTypeHandler<Metadata>(null!);
        actNullInfo.Should().Throw<ArgumentNullException>().WithParameterName("jsonTypeInfo");

        var actRegNull = () => SqlServerTypeHandlerRegistrar.RegisterJsonHandler<Metadata>(null!);
        actRegNull.Should().Throw<ArgumentNullException>().WithParameterName("jsonTypeInfo");

        var handler = new JsonTypeHandler<Metadata>();
        handler.Parse(Array.Empty<byte>()).Should().BeNull();
        handler.Parse(ReadOnlyMemory<byte>.Empty).Should().BeNull();
        handler.Parse("   ".ToCharArray()).Should().BeNull();
        handler.Parse("   ").Should().BeNull();
        handler.Parse(new Metadata("Direct", 9)).Should().Be(new Metadata("Direct", 9));

        var validBytes = System.Text.Encoding.UTF8.GetBytes("{\"role\":\"Mem\",\"level\":7}");
        handler.Parse(new ReadOnlyMemory<byte>(validBytes)).Should().Be(new Metadata("Mem", 7));
        handler.Parse("{\"role\":\"Chars\",\"level\":8}".ToCharArray()).Should().Be(new Metadata("Chars", 8));
    }
}
