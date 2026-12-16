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

    [Theory]
    [InlineData(0, 0)]
    [InlineData(-700, 1200)]
    [InlineData(32767, -32768)]
    public void Mm2_decodes_motion_and_buttons(int dx, int dy)
    {
        var r = Mm1.Parse(Mm2.Report(dx, dy, left: true));
        Assert.Equal(dx, r.Dx);
        Assert.Equal(dy, r.Dy);
        Assert.True(r.Left);
        Assert.False(r.Right);
        Assert.True(r.HasTouchData);
        Assert.Empty(r.Touches);
    }

    [Fact]
    public void Mm2_decodes_touches()
    {
        var r = Mm1.Parse(Mm2.Report(1, 2, false, true,
            new Mm1.Finger(2, -500, 900, 0x40, 60), new Mm1.Finger(7, 1000, -1500, 0x30)));
        Assert.True(r.Right);
        Assert.Equal(2, r.Touches.Count);
        Assert.Equal((2, -500, 900, 60), (r.Touches[0].Id, r.Touches[0].X, r.Touches[0].Y, r.Touches[0].Major));
        Assert.Equal((7, 1000, -1500), (r.Touches[1].Id, r.Touches[1].X, r.Touches[1].Y));
        Assert.Equal(TouchState.Start, r.Touches[1].State);
    }

    [Fact]
    public void Mm2_plain_report_has_no_touch_data()
    {
        var r = Mm1.Parse(Mm2.Plain(-3, 4, left: true));
        Assert.Equal((-3, 4, true), (r.Dx, r.Dy, r.Left));
        Assert.False(r.HasTouchData);
    }

    [Fact]
    public void Mm2_rejects_bad_lengths()
    {
        Assert.Null(ReportParser.Parse(new byte[10] { 0x12, 0, 0, 0, 0, 0, 0, 0, 0, 0 }));
        Assert.Null(ReportParser.Parse(new byte[17] { 0x12, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }));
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
