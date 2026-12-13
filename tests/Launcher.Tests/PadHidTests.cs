using GimzzyLauncher;
using Xunit;

// Report layouts as documented for these controllers (the same SDL and the Linux driver read): synthetic reports,
// which check the reading, not compatibility with a given controller.
public class PadHidTests
{
    static byte[] Report(int len, byte id, int buttonsAt, byte face, byte shoulder)
    {
        var r = new byte[len]; r[0] = id;
        for (int i = 1; i < 5 && i < len; i++) r[i] = 0x80;
        r[buttonsAt] = face; r[buttonsAt + 1] = shoulder; return r;
    }

    [Theory]
    [InlineData((ushort)0x0CE6, 64, (byte)0x01, 8)]   // DualSense, USB
    [InlineData((ushort)0x0CE6, 78, (byte)0x31, 9)]   // DualSense, Bluetooth full report
    [InlineData((ushort)0x0CE6, 10, (byte)0x01, 5)]   // DualSense, Bluetooth short report
    [InlineData((ushort)0x0DF2, 64, (byte)0x01, 8)]   // DualSense Edge, USB
    [InlineData((ushort)0x09CC, 64, (byte)0x01, 5)]   // DualShock 4, USB
    [InlineData((ushort)0x05C4, 78, (byte)0x11, 7)]   // DualShock 4, Bluetooth full report
    [InlineData((ushort)0x05C4, 10, (byte)0x01, 5)]   // DualShock 4, Bluetooth short report
    public void Buttons_are_read_in_every_layout(ushort pid, int len, byte id, int at)
    {
        // cross, hat down-left, L1 and Options
        var m = SonyPad.Parse(pid, Report(len, id, at, 0x20 | 5, 0x01 | 0x20), len);
        Assert.Equal((ushort)(SonyPad.A | SonyPad.Down | SonyPad.Left | SonyPad.LB | SonyPad.Start), m);
        // nothing pressed: hat 8 is "centred"
        Assert.Equal((ushort)0, SonyPad.Parse(pid, Report(len, id, at, 0x08, 0), len));
        // circle and triangle, R1
        Assert.Equal((ushort)(SonyPad.B | SonyPad.Y | SonyPad.RB), SonyPad.Parse(pid, Report(len, id, at, 0x40 | 0x80 | 8, 0x02), len));
    }

    [Fact]
    public void Other_reports_and_devices_are_ignored()
    {
        Assert.Null(SonyPad.Parse(0x0CE6, new byte[] { 0x05, 1, 2, 3, 4, 5, 6, 7, 8, 9 }, 10));   // a feature report
        Assert.Null(SonyPad.Parse(0x0CE6, new byte[] { 0x01, 1, 2 }, 3));                           // too short
        Assert.Null(SonyPad.Parse(0x05C4, Report(78, 0x31, 9, 0x20, 0), 78));                       // 0x31 is not a DualShock 4 report
        Assert.Null(SonyPad.Model(0x045E, 0x0B13));
        Assert.Equal("DualSense", SonyPad.Model(0x054C, 0x0CE6));
        Assert.Equal("DualShock 4", SonyPad.Model(0x054C, 0x09CC));
    }

    [Fact]
    public void Buttons_are_named_after_the_controller_in_hand()
    {
        Assert.Equal("✕", SonyPad.Label(PadFamily.PlayStation, "A"));
        Assert.Equal("Options", SonyPad.Label(PadFamily.PlayStation, "Start"));
        Assert.Equal("A", SonyPad.Label(PadFamily.Xbox, "A"));
        Assert.Equal("LB", SonyPad.Label(PadFamily.None, "LB"));
    }
}
