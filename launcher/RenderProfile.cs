using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace GimzzyLauncher
{
    // Profilo grafico: how hard the launcher lets the PC work for its looks. The design is the same in every profile; what
    // changes is the glass chosen while "Qualità degli effetti" is on Automatica, the frames a second animations get, how
    // often live readings are taken and whether the world follows the pointer.
    //   max  · Qualità massima: liquid glass, animations up to 120 frames a second, parallax
    //   eco  · Risparmio risorse: light glass, animations at 60 frames, readings every 2 s, no parallax
    //   auto · Automatica: max when a graphics card with its vendor's driver draws the window on mains power, eco otherwise
    public static class RenderProfile
    {
        public static string Choice(Config cfg) { var c = cfg["graphics_profile", "auto"]; return c == "max" || c == "eco" ? c : "auto"; }

        public static string Resolve(Config cfg, out string why)
        {
            var c = Choice(cfg);
            if (c != "auto") { why = "scelta nelle impostazioni"; return c; }
            return Shell.AutoMaterial(out why) == "liquido" ? "max" : "eco";
        }

        public static string Name(string p) => p == "max" ? "Qualità massima" : p == "eco" ? "Risparmio risorse" : "Automatica";

        // Animations, set once per process before the first window (WPF keeps the default of a property for good):
        // a change of profile reaches them at the next start.
        public static int FrameRate { get; private set; } = 60;
        public static int DisplayHz { get; private set; } = 60;
        static bool applied;
        public static void Apply(Config cfg)
        {
            if (applied) return;
            applied = true;
            var p = Resolve(cfg, out var why);
            DisplayHz = RefreshRate();
            // WPF animates at 60 frames a second unless asked. Qualità massima follows the display up to 120:
            // past that the extra frames of a launcher's decorative motion cost more than they show, and on a
            // 240 Hz screen every animation would repaint the glass twice as often for no visible gain.
            FrameRate = p == "max" ? Math.Max(60, Math.Min(120, DisplayHz)) : 60;
            if (FrameRate != 60) Timeline.DesiredFrameRateProperty.OverrideMetadata(typeof(Timeline), new FrameworkPropertyMetadata { DefaultValue = (int?)FrameRate });
            Log.W("graphics profile " + p + " (" + Choice(cfg) + ": " + why + "), display " + DisplayHz + " Hz, animations " + FrameRate + " fps, render tier " + (RenderCapability.Tier >> 16));
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DevMode
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
            public short SpecVersion, DriverVersion, Size, DriverExtra;
            public int Fields, PositionX, PositionY, DisplayOrientation, DisplayFixedOutput;
            public short Color, Duplex, YResolution, TTOption, Collate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FormName;
            public short LogPixels;
            public int BitsPerPel, PelsWidth, PelsHeight, DisplayFlags, DisplayFrequency, ICMMethod, ICMIntent, MediaType, DitherType, Reserved1, Reserved2, PanningWidth, PanningHeight;
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern bool EnumDisplaySettings(string device, int mode, ref DevMode dm);

        // the highest refresh rate among the displays on the desktop, in their current mode; 60 when Windows does not say
        public static int RefreshRate()
        {
            int best = 0;
            try
            {
                for (int i = 0; i < 16; i++)
                {
                    var dd = new Shell.DisplayDevice { cb = Marshal.SizeOf(typeof(Shell.DisplayDevice)) };
                    if (!Shell.EnumDisplayDevices(null, i, ref dd, 0)) break;
                    if ((dd.Flags & 1) == 0) continue;   // DISPLAY_DEVICE_ATTACHED_TO_DESKTOP
                    var dm = new DevMode { Size = (short)Marshal.SizeOf(typeof(DevMode)) };
                    if (EnumDisplaySettings(dd.Name, -1, ref dm) && dm.DisplayFrequency > 1) best = Math.Max(best, dm.DisplayFrequency);   // ENUM_CURRENT_SETTINGS
                }
            }
            catch (Exception e) { Log.W("display refresh rate: " + e.Message); }
            return best > 1 ? best : 60;
        }
    }

    public partial class Shell
    {
        // Hardware and software drawing can swap while the launcher is open (a remote desktop session, a driver being
        // updated, a graphics card going to sleep): WPF says so with TierChanged. With Automatica the glass follows; a
        // material chosen by hand stays as it is.
        void WatchRenderTier()
        {
            EventHandler changed = null;
            changed = (s, e) => W.Dispatcher.BeginInvoke(new Action(() =>
            {
                var before = Material; autoMaterial = null; eco = null;
                var after = Material;
                Log.W("render tier now " + (RenderCapability.Tier >> 16) + ": effects " + before + " -> " + after + " (" + AutoWhy() + ")");
                if (after != before && !reloading && W.IsLoaded) Reload();
            }));
            RenderCapability.TierChanged += changed;
            W.Closed += (s, e) => RenderCapability.TierChanged -= changed;
        }
    }
}
