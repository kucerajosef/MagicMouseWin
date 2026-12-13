using MagicMouse.Core;
using Xunit;

namespace MagicMouse.Core.Tests;

public class ParserTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(5, -3)]
    [InlineData(-512, 511)]
    [InlineData(300, -300)]
    public void Decodes_relative_motion(int dx, int dy)
    {
        var r = Mm1.Parse(Mm1.Report(dx, dy));
        Assert.Equal(dx, r.Dx);
        Assert.Equal(dy, r.Dy);
        Assert.True(r.HasTouchData);
    }

    [Fact]
    public void Decodes_buttons()
    {
        var r = Mm1.Parse(Mm1.Report(left: true));
        Assert.True(r.Left);
        Assert.False(r.Right);
        r = Mm1.Parse(Mm1.Report(right: true));
        Assert.True(r.Right);
    }

    [Theory]
    [InlineData(3, 100, -200)]
    [InlineData(15, -1100, 1589)]
    [InlineData(0, 1258, -2047)]
    public void Decodes_touches(int id, int x, int y)
    {
        var r = Mm1.Parse(Mm1.Report(0, 0, false, false, new Mm1.Finger(id, x, y, 0x30, 55)));
        var t = Assert.Single(r.Touches);
        Assert.Equal(id, t.Id);
        Assert.Equal(x, t.X);
        Assert.Equal(y, t.Y);
        Assert.Equal(55, t.Major);
        Assert.Equal(TouchState.Start, t.State);
        Assert.True(t.IsActive);
        Assert.Equal(0, t.Orientation);
    }

    [Fact]
    public void Rejects_bad_lengths_and_unknown_ids()
    {
        Assert.Null(ReportParser.Parse(new byte[] { 0x29, 0, 0, 0, 0, 0, 1 }));
        Assert.Null(ReportParser.Parse(new byte[] { 0x55, 1, 2 }));
        Assert.Null(ReportParser.Parse(ReadOnlySpan<byte>.Empty));
    }

    [Fact]
    public void Decodes_standard_report()
    {
        var r = ReportParser.Parse(new byte[] { 0x10, 0x01, 0xFE, 0xFF, 0x05, 0x00 })!;
        Assert.Equal(-2, r.Dx);
        Assert.Equal(5, r.Dy);
        Assert.True(r.Left);
        Assert.False(r.HasTouchData);
    }
}
