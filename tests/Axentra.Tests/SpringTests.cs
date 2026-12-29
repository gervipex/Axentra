using Axentra.Core;
using Xunit;

namespace Axentra.Tests;

public class SpringTests
{
    [Theory]
    [InlineData(1 / 240.0)]
    [InlineData(1 / 60.0)]
    [InlineData(0.05)]
    public void Arrives_soon_and_barely_overshoots(double frame)
    {
        var spring = new Spring { Goal = 100 };
        double most = 0, time = 0;
        while (!spring.IsStill && time < 2) { spring.Step(frame, 0.2); most = Math.Max(most, spring.At); time += frame; }
        Assert.Equal(100, spring.At);
        Assert.InRange(time, 0.1, 0.45);
        Assert.InRange(most, 100, 106);
    }

    [Fact]
    public void Can_change_its_mind_halfway()
    {
        var spring = new Spring { Goal = 100 };
        for (var i = 0; i < 4; i++) spring.Step(1 / 60.0, 0.2);
        var at = spring.At;
        spring.Goal = 0;
        spring.Step(1 / 60.0, 0.2);
        Assert.InRange(spring.At, at - 25, at + 25);
        for (var i = 0; i < 60; i++) spring.Step(1 / 60.0, 0.2);
        Assert.True(spring.IsStill);
        Assert.Equal(0, spring.At);
    }
}
