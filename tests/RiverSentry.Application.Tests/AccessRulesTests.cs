using RiverSentry.Application.Interfaces;
using RiverSentry.Domain.Enums;
using static RiverSentry.Domain.Enums.AccessRole;

namespace RiverSentry.Application.Tests;

public class AccessRulesTests
{
    /// <summary>Every combination: direct role, area role, private, expected (0 = none).</summary>
    [Theory]
    [InlineData(0, 0, false, 0)] [InlineData(0, 1, false, 1)] [InlineData(0, 2, false, 2)] [InlineData(0, 3, false, 3)]
    [InlineData(1, 0, false, 1)] [InlineData(1, 1, false, 1)] [InlineData(1, 2, false, 2)] [InlineData(1, 3, false, 3)]
    [InlineData(2, 0, false, 2)] [InlineData(2, 1, false, 2)] [InlineData(2, 2, false, 2)] [InlineData(2, 3, false, 3)]
    [InlineData(3, 0, false, 3)] [InlineData(3, 1, false, 3)] [InlineData(3, 2, false, 3)] [InlineData(3, 3, false, 3)]
    [InlineData(0, 0, true, 0)] [InlineData(0, 1, true, 1)] [InlineData(0, 2, true, 1)] [InlineData(0, 3, true, 1)]
    [InlineData(1, 0, true, 1)] [InlineData(1, 1, true, 1)] [InlineData(1, 2, true, 1)] [InlineData(1, 3, true, 1)]
    [InlineData(2, 0, true, 2)] [InlineData(2, 1, true, 2)] [InlineData(2, 2, true, 2)] [InlineData(2, 3, true, 2)]
    [InlineData(3, 0, true, 3)] [InlineData(3, 1, true, 3)] [InlineData(3, 2, true, 3)] [InlineData(3, 3, true, 3)]
    public void Combine(int direct, int area, bool isPrivate, int expected)
    {
        static AccessRole? Role(int value) => value == 0 ? null : (AccessRole)value;

        Assert.Equal(Role(expected), AccessRules.Combine(Role(direct), Role(area), isPrivate));
    }

    [Fact]
    public void Role_numbers_are_ordered_and_stored()
        => Assert.Equal([1, 2, 3], new[] { Viewer, Administrator, Owner }.Select(r => (int)r));
}
