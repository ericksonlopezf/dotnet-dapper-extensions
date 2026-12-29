// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using AwesomeAssertions;
using EricksonLopez.Pagination.Abstractions;
using Xunit;

namespace EricksonLopez.DapperExtensions.Tests.Pagination;

public sealed class CursorPaginationTests
{
    private sealed record SampleEntity(long Id, string Name);

    [Fact]
    public void GetPageSize_FirstSpecifiedOrDefault_CalculatesExpectedPageSize()
    {
        var parameters = new CursorPaginationParameters { First = 25 };
        parameters.GetPageSize(10).Should().Be(25);

        var defaultParams = CursorPaginationParameters.Default;
        defaultParams.GetPageSize(10).Should().Be(10);
    }

    [Fact]
    public void CursorPaginationParameters_ForwardAndBackwardCursors_CalculatesPageSizeAndValidatesMutualExclusion()
    {
        var forwardParams = new CursorPaginationParameters
        {
            First = 25,
            After = "cursor-10"
        };

        forwardParams.First.Should().Be(25);
        forwardParams.After.Should().Be("cursor-10");
        forwardParams.GetPageSize(10).Should().Be(25);

        var backwardParams = new CursorPaginationParameters
        {
            Last = 15,
            Before = "cursor-5"
        };

        backwardParams.Last.Should().Be(15);
        backwardParams.Before.Should().Be("cursor-5");
        backwardParams.GetPageSize(10).Should().Be(15);

        CursorPaginationParameters.TryParse("first=25&last=15", null, out var conflictingParams).Should().BeFalse();
        conflictingParams.Should().Be(default(CursorPaginationParameters));

        Action actConflictingParse = () => CursorPaginationParameters.Parse("first=25&last=15", null);
        actConflictingParse.Should().Throw<FormatException>();

        var lastOnlyParams = new CursorPaginationParameters { Last = 30 };
        lastOnlyParams.GetPageSize(10).Should().Be(30);

        var defaultParams = CursorPaginationParameters.Default;
        defaultParams.GetPageSize(10).Should().Be(10);
        defaultParams.First.Should().Be(10);
        defaultParams.After.Should().BeNull();
    }
}
