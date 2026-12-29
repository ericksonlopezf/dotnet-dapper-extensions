// Copyright © Erickson Lopez. MIT License.
using System;
using AwesomeAssertions;
using EricksonLopez.DapperExtensions.PostgreSql.Configuration;
using Xunit;

namespace EricksonLopez.DapperExtensions.PostgreSql.Tests;

public sealed class PostgreSqlConnectionOptionsTests
{
    [Fact]
    public void ValidateOrThrow_SuperuserVsLeastPrivilege_EnforcesRlsSafety()
    {
        var superuserOpts = new PostgreSqlConnectionOptions
        {
            ConnectionString = "Host=localhost;Port=5432;Database=appdb;Username=postgres;Password=secret"
        };

        Action rejectSuperuser = () => superuserOpts.ValidateOrThrow();
        rejectSuperuser.Should().Throw<InvalidOperationException>();

        var appUserOpts = new PostgreSqlConnectionOptions
        {
            ConnectionString = "Host=localhost;Port=5432;Database=appdb;Username=app_user;Password=secret"
        };

        Action acceptAppUser = () => appUserOpts.ValidateOrThrow();
        acceptAppUser.Should().NotThrow();
    }
}
