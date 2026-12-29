// Copyright © Erickson Lopez. MIT License.
using System;
using System.Data;
using AwesomeAssertions;
using Dapper;
using EricksonLopez.DapperExtensions.MariaDb.TypeHandlers;
using NSubstitute;
using Xunit;

namespace EricksonLopez.DapperExtensions.MariaDb.Tests.Unit;

public sealed class JsonTypeHandlerTests
{
    private sealed record UserProfile(string DisplayName, int Age, bool IsVerified);

    [Fact]
    public void SetValue_WithNull_SetsDBNullAndDbTypeString()
    {
        var handler = new JsonTypeHandler<UserProfile>();
        var parameter = Substitute.For<IDbDataParameter>();

        handler.SetValue(parameter, null);

        parameter.Value.Should().Be(DBNull.Value);
        parameter.DbType.Should().Be(DbType.String);
    }

    [Fact]
    public void SetValue_WithValidObject_SerializesToCamelCaseJson()
    {
        var handler = new JsonTypeHandler<UserProfile>();
        var parameter = Substitute.For<IDbDataParameter>();
        var profile = new UserProfile("Erickson", 30, true);

        handler.SetValue(parameter, profile);

        parameter.Value.Should().NotBeNull();
        var json = parameter.Value!.ToString();
        json.Should().Contain("\"displayName\":\"Erickson\"");
        json.Should().Contain("\"age\":30");
        json.Should().Contain("\"isVerified\":true");
        parameter.DbType.Should().Be(DbType.String);
    }

    [Theory]
    [InlineData(null)]
    public void Parse_WithNull_ReturnsDefault(object? nullValue)
    {
        var handler = new JsonTypeHandler<UserProfile>();
        var result = handler.Parse(nullValue!);

        result.Should().BeNull();
    }

    [Fact]
    public void Parse_WithDBNull_ReturnsDefault()
    {
        var handler = new JsonTypeHandler<UserProfile>();
        var result = handler.Parse(DBNull.Value);

        result.Should().BeNull();
    }

    [Fact]
    public void Parse_WithCaseMismatchedJsonString_DeserializesCorrectlyDueToCaseInsensitiveOptions()
    {
        var handler = new JsonTypeHandler<UserProfile>();
        // Using uppercase and mixed-case property names to verify PropertyNameCaseInsensitive = true
        var json = "{\"DISPLAYNAME\":\"Bob\",\"Age\":45,\"ISVERIFIED\":true}";

        var result = handler.Parse(json);

        result.Should().NotBeNull();
        result!.DisplayName.Should().Be("Bob");
        result.Age.Should().Be(45);
        result.IsVerified.Should().BeTrue();
    }

    [Fact]
    public void Parse_WithValidJsonString_DeserializesCorrectly()
    {
        var handler = new JsonTypeHandler<UserProfile>();
        var json = "{\"displayName\":\"Alice\",\"age\":28,\"isVerified\":false}";

        var result = handler.Parse(json);

        result.Should().NotBeNull();
        result!.DisplayName.Should().Be("Alice");
        result.Age.Should().Be(28);
        result.IsVerified.Should().BeFalse();
    }

    private sealed record RegisteredItem(string Tag, int Count);

    [Fact]
    public void RegisterJsonHandler_ValidType_RegistersHandlerInSqlMapper()
    {
        MariaDbTypeHandlerRegistrar.RegisterJsonHandler<RegisteredItem>();
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        connection.Open();
        var item = new RegisteredItem("active", 2);
        var parameters = new DynamicParameters();
        parameters.Add("item", item);
        var json = connection.ExecuteScalar<string>("SELECT @item", parameters);
        json.Should().Contain("\"tag\":\"active\"");
    }

    [Fact]
    public void JsonTypeHandler_NullGuardsEmptyByteAndReadOnlyMemoryAndCharArray_WorkAsContracted()
    {
        var actNullInfo = () => new JsonTypeHandler<UserProfile>(null!);
        actNullInfo.Should().Throw<ArgumentNullException>().WithParameterName("jsonTypeInfo");

        var actRegNull = () => MariaDbTypeHandlerRegistrar.RegisterJsonHandler<UserProfile>(null!);
        actRegNull.Should().Throw<ArgumentNullException>().WithParameterName("jsonTypeInfo");

        var handler = new JsonTypeHandler<UserProfile>();
        var actNullParam = () => handler.SetValue(null!, new UserProfile("A", 1, true));
        actNullParam.Should().Throw<ArgumentNullException>().WithParameterName("parameter");

        handler.Parse(Array.Empty<byte>()).Should().BeNull();
        handler.Parse(ReadOnlyMemory<byte>.Empty).Should().BeNull();
        handler.Parse("   ".ToCharArray()).Should().BeNull();
        handler.Parse("   ").Should().BeNull();
        handler.Parse(new UserProfile("Direct", 9, false)).Should().Be(new UserProfile("Direct", 9, false));

        var validBytes = System.Text.Encoding.UTF8.GetBytes("{\"displayName\":\"Mem\",\"age\":30,\"isVerified\":true}");
        handler.Parse(validBytes).Should().Be(new UserProfile("Mem", 30, true));
        handler.Parse(new ReadOnlyMemory<byte>(validBytes)).Should().Be(new UserProfile("Mem", 30, true));
        handler.Parse("{\"displayName\":\"Chars\",\"age\":31,\"isVerified\":false}".ToCharArray()).Should().Be(new UserProfile("Chars", 31, false));
    }
}
