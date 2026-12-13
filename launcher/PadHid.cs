// PlayStation controllers read by the launcher itself, from their HID reports: DualSense, DualSense Edge and DualShock 4,
// over USB and Bluetooth, without Steam or other drivers. Only the buttons the launcher needs, turned into the same bits
// XInput uses, so one navigation serves both families.
using System;

namespace GimzzyLauncher
{
    public enum PadFamily { None, Xbox, PlayStation }

    public static class SonyPad
    {
        public const ushort Vendor = 0x054C;
        // XInput's bits, the ones Pad.cs reads
        public const ushort Up = 0x1, Down = 0x2, Left = 0x4, Right = 0x8, Start = 0x10, Back = 0x20, LB = 0x100, RB = 0x200, A = 0x1000, B = 0x2000, X = 0x4000, Y = 0x8000;

        public static string Model(ushort vid, ushort pid)
        {
            if (vid != Vendor) return null;
            switch (pid)
            {
                case 0x0CE6: return "DualSense";
                case 0x0DF2: return "DualSense Edge";
                case 0x05C4: case 0x09CC: case 0x0BA0: return "DualShock 4";
                default: return null;
            }
        }

        static bool DualSense(ushort pid) => pid == 0x0CE6 || pid == 0x0DF2;

        // Where the hat-and-face byte is, by report: the full USB report, the Bluetooth one after the controller was switched
        // to it (0x31 DualSense, 0x11 DualShock 4), and the short report both send over Bluetooth until then.
        static int ButtonsAt(ushort pid, byte[] r, int len)
        {
            if (len < 8) return -1;
            switch (r[0])
            {
                case 0x01: return DualSense(pid) && len >= 64 ? 8 : 5;
                case 0x31: return DualSense(pid) && len >= 12 ? 9 : -1;
                case 0x11: return !DualSense(pid) && len >= 10 ? 7 : -1;
                default: return -1;
            }
        }

        // The buttons pressed, as XInput bits; null when the report is not one of the input reports above.
        public static ushort? Parse(ushort pid, byte[] r, int len)
        {
            int b = ButtonsAt(pid, r, Math.Min(len, r.Length));
            if (b < 0 || b + 2 >= Math.Min(len, r.Length)) return null;
            int face = r[b], shoulder = r[b + 1];
            ushort m = 0;
            switch (face & 0x0F)
            {
                case 0: m |= Up; break;
                case 1: m |= Up | Right; break;
                case 2: m |= Right; break;
                case 3: m |= Down | Right; break;
                case 4: m |= Down; break;
                case 5: m |= Down | Left; break;
                case 6: m |= Left; break;
                case 7: m |= Up | Left; break;
            }
            if ((face & 0x10) != 0) m |= X;       // square
            if ((face & 0x20) != 0) m |= A;       // cross
            if ((face & 0x40) != 0) m |= B;       // circle
            if ((face & 0x80) != 0) m |= Y;       // triangle
            if ((shoulder & 0x01) != 0) m |= LB;  // L1
            if ((shoulder & 0x02) != 0) m |= RB;  // R1
            if ((shoulder & 0x10) != 0) m |= Back;  // Create / Share
            if ((shoulder & 0x20) != 0) m |= Start; // Options
            return m;
        }

        // The names on the controller in hand, for the shortcuts sheet
        public static string Label(PadFamily f, string xbox)
        {
            if (f != PadFamily.PlayStation) return xbox;
            switch (xbox)
            {
                case "A": return "✕";
                case "B": return "○";
                case "X": return "□";
                case "Y": return "△";
                case "LB": return "L1";
                case "RB": return "R1";
                case "Start": return "Options";
                case "Back": return "Create";
                default: return xbox;
            }
        }
    }
}
