// Controllers in the launcher: Xbox-compatible ones through XInput (the first one connected) and PlayStation ones (DualSense,
// DualSense Edge, DualShock 4, USB or Bluetooth) through their HID reports, as the shortcuts sheet lists them: LB RB (L1 R1)
// previous and next page, the D-pad moves the selection, A (cross) confirms, B (circle) goes back, Y (triangle) searches,
// Start (Options) plays. Read only while the launcher's window is in front and the game is not running, so the controller
// belongs to the game while playing and nothing polls in the background. The last controller used names the buttons.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace GimzzyLauncher
{
    public partial class Shell
    {
        [StructLayout(LayoutKind.Sequential)]
        struct XInputState { public uint Packet; public ushort Buttons; public byte LeftTrigger, RightTrigger; public short LX, LY, RX, RY; }

        [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")] static extern int GetState14(int user, out XInputState state);
        [DllImport("xinput9_1_0.dll", EntryPoint = "XInputGetState")] static extern int GetState910(int user, out XInputState state);

        const ushort PadUp = 0x1, PadDown = 0x2, PadLeft = 0x4, PadRight = 0x8, PadStart = 0x10, PadLB = 0x100, PadRB = 0x200, PadA = 0x1000, PadB = 0x2000, PadY = 0x8000;

        [StructLayout(LayoutKind.Sequential)]
        struct RawDevice { public ushort UsagePage, Usage; public uint Flags; public IntPtr Target; }
        [StructLayout(LayoutKind.Explicit, Size = 32)]
        struct RawDeviceInfo { [FieldOffset(0)] public uint Size; [FieldOffset(4)] public uint Type; [FieldOffset(8)] public uint Vendor; [FieldOffset(12)] public uint Product; }
        [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterRawInputDevices(RawDevice[] devices, uint count, uint size);
        [DllImport("user32.dll")] static extern uint GetRawInputData(IntPtr input, uint command, byte[] data, ref uint size, uint headerSize);
        [DllImport("user32.dll", EntryPoint = "GetRawInputDeviceInfoW")] static extern uint GetRawInputDeviceInfo(IntPtr device, uint command, ref RawDeviceInfo info, ref uint size);
        const int WM_INPUT = 0x00FF, WM_INPUT_DEVICE_CHANGE = 0x00FE;

        DispatcherTimer padTimer;
        int padUser = -1, padMissed;
        ushort padLast, hidButtons;
        bool padOld, padNone;
        DateTime padRepeat;
        readonly Dictionary<IntPtr, ushort> hidPads = new Dictionary<IntPtr, ushort>();   // device, product id (0: not ours)
        PadFamily padFamily;

        void SetupPad()
        {
            padTimer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(50) };
            padTimer.Tick += (s, e) => PadTick();
            Action sync = () => { if (W.IsActive && !Run.Running) padTimer.Start(); else { padTimer.Stop(); hidButtons = 0; } };
            try
            {
                var hwnd = new WindowInteropHelper(W).EnsureHandle();
                HwndSource.FromHwnd(hwnd).AddHook(PadHook);
                // game pads and joysticks, only while the window is in front (no RIDEV_INPUTSINK), told when one comes or goes
                var want = new[] { new RawDevice { UsagePage = 1, Usage = 5, Flags = 0x2000, Target = hwnd }, new RawDevice { UsagePage = 1, Usage = 4, Flags = 0x2000, Target = hwnd } };
                if (!RegisterRawInputDevices(want, (uint)want.Length, (uint)Marshal.SizeOf(typeof(RawDevice)))) Log.W("controller: lettura HID non disponibile (" + Marshal.GetLastWin32Error() + ")");
            }
            catch (Exception e) { Log.W("controller: lettura HID non disponibile (" + e.Message + ")"); }
            W.Activated += (s, e) => { padMissed = 0; sync(); };
            W.Deactivated += (s, e) => { padTimer.Stop(); hidButtons = 0; };
            Run.StateChanged += () => W.Dispatcher.BeginInvoke(sync);
            sync();
        }

        bool PadRead(int user, out XInputState st)
        {
            st = default(XInputState);
            try { return (padOld ? GetState910(user, out st) : GetState14(user, out st)) == 0; }
            catch (DllNotFoundException) when (!padOld) { padOld = true; return PadRead(user, out st); }
            catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException) { padNone = true; Log.W("controller: XInput non disponibile (" + e.Message + ")"); return false; }
        }

        IntPtr PadHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_INPUT_DEVICE_CHANGE && (long)wParam == 2 && hidPads.Remove(lParam)) hidButtons = 0;
            if (msg != WM_INPUT || Run.Running) return IntPtr.Zero;
            try { HidReport(lParam); } catch (Exception e) { Log.W("controller HID: " + e.Message); }
            return IntPtr.Zero;
        }

        void HidReport(IntPtr input)
        {
            int header = IntPtr.Size == 8 ? 24 : 16;
            uint size = 0;
            GetRawInputData(input, 0x10000003, null, ref size, (uint)header);
            if (size == 0 || size > 4096) return;
            var data = new byte[size];
            if (GetRawInputData(input, 0x10000003, data, ref size, (uint)header) != size) return;
            if (BitConverter.ToUInt32(data, 0) != 2) return;   // RIM_TYPEHID
            var device = IntPtr.Size == 8 ? (IntPtr)BitConverter.ToInt64(data, 8) : (IntPtr)BitConverter.ToInt32(data, 8);
            if (!hidPads.TryGetValue(device, out var pid))
            {
                var info = new RawDeviceInfo { Size = 32 }; uint isz = 32;
                pid = 0;
                if (GetRawInputDeviceInfo(device, 0x2000000b, ref info, ref isz) != uint.MaxValue && info.Type == 2)
                {
                    var model = SonyPad.Model((ushort)info.Vendor, (ushort)info.Product);
                    if (model != null) { pid = (ushort)info.Product; Log.W("controller " + model + " (HID " + info.Product.ToString("X4") + ") connesso"); }
                }
                hidPads[device] = pid;
            }
            if (pid == 0) return;
            int each = BitConverter.ToInt32(data, header), count = BitConverter.ToInt32(data, header + 4);
            if (each <= 0 || count <= 0 || header + 8 + each * count > data.Length) return;
            var report = new byte[each];
            Buffer.BlockCopy(data, header + 8 + each * (count - 1), report, 0, each);
            var m = SonyPad.Parse(pid, report, each);
            if (m != null) hidButtons = m.Value;
        }

        // In the game the controller is the engine's business: say what the installed port shows, never more.
        UIElement RuntimePadSupport()
        {
            var port = P.Port; var name = port?.Name ?? "il motore";
            bool sdl = port != null && System.IO.File.Exists(System.IO.Path.Combine(P.Ports.BinOf(port), "SDL3.dll"));
            return sdl
                ? Check(true, "Nel gioco: DualSense, DualShock 4 e Xbox", name + " usa SDL3, che li gestisce via USB e Bluetooth. Icone e touchpad dipendono dalle modifiche qui sopra.")
                : Check(false, "Nel gioco: dipende da " + name, "Il port non include SDL3 e non dichiara quali controller gestisce: il launcher non lo può verificare. Nel launcher DualSense e Xbox funzionano comunque.", true);
        }

        void PadUsed(PadFamily f)
        {
            if (f == padFamily) return;
            padFamily = f;
            // the shortcuts sheet open on screen names the buttons of the controller now in hand
            if (dialog?.Tag as string == "keys") ShowKeys();
        }

        void PadTick()
        {
            if (Run.Running) { padTimer.Stop(); return; }
            var st = default(XInputState);
            ushort xi = 0;
            if (!padNone)
            {
                if (padUser >= 0 && PadRead(padUser, out st)) xi = st.Buttons;
                else if (padMissed++ % 20 == 0)
                {
                    // nobody connected: look again every second, not twenty times a second
                    padUser = -1;
                    for (int u = 0; u < 4 && !padNone; u++) if (PadRead(u, out st)) { padUser = u; Log.W("controller " + u + " connesso"); padLast |= st.Buttons; xi = st.Buttons; break; }
                }
                else padUser = -1;
            }
            ushort hid = hidButtons;
            ushort now = (ushort)(xi | hid), pressed = (ushort)(now & ~padLast);
            if ((pressed & hid) != 0) PadUsed(PadFamily.PlayStation);
            else if ((pressed & xi) != 0) PadUsed(PadFamily.Xbox);
            const ushort dpad = PadUp | PadDown | PadLeft | PadRight;
            // a direction held down repeats, after a pause, like a key
            if ((now & dpad) != 0 && (now & dpad) == (padLast & dpad) && DateTime.UtcNow >= padRepeat) { pressed |= (ushort)(now & dpad); padRepeat = DateTime.UtcNow.AddMilliseconds(110); }
            else if ((pressed & dpad) != 0) padRepeat = DateTime.UtcNow.AddMilliseconds(420);
            padLast = now;
            if (pressed == 0) return;

            if ((pressed & PadUp) != 0) PadMove(FocusNavigationDirection.Up);
            if ((pressed & PadDown) != 0) PadMove(FocusNavigationDirection.Down);
            if ((pressed & PadLeft) != 0) PadMove(FocusNavigationDirection.Left);
            if ((pressed & PadRight) != 0) PadMove(FocusNavigationDirection.Right);
            if ((pressed & PadA) != 0) PadActivate();
            if ((pressed & PadB) != 0) { if (dialog != null) CloseDialog(); else Walk(back, forward); }
            if (dialog != null) return;
            if ((pressed & PadLB) != 0) Step(-1);
            if ((pressed & PadRB) != 0) Step(1);
            if ((pressed & PadY) != 0) { searchBox?.Focus(); searchBox?.SelectAll(); }
            if ((pressed & PadStart) != 0 && (Run.State == RunState.Ready || Run.State == RunState.Stopped || Run.State == RunState.Error)) { Run.Acknowledge(); Launch(); }
        }

        void PadMove(FocusNavigationDirection dir)
        {
            if (Keyboard.FocusedElement is UIElement el && el.IsVisible) { el.MoveFocus(new TraversalRequest(dir)); return; }
            W.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        }

        static void PadActivate()
        {
            var el = Keyboard.FocusedElement as UIElement;
            if (el == null) return;
            if (el is ComboBox cb) { cb.IsDropDownOpen = !cb.IsDropDownOpen; return; }
            var peer = UIElementAutomationPeer.CreatePeerForElement(el);
            if (peer?.GetPattern(PatternInterface.Invoke) is IInvokeProvider inv) inv.Invoke();
            else if (peer?.GetPattern(PatternInterface.Toggle) is IToggleProvider tog) tog.Toggle();
            else if (peer?.GetPattern(PatternInterface.SelectionItem) is ISelectionItemProvider sel) sel.Select();
            else if (peer?.GetPattern(PatternInterface.ExpandCollapse) is IExpandCollapseProvider ex)
            { if (ex.ExpandCollapseState == System.Windows.Automation.ExpandCollapseState.Collapsed) ex.Expand(); else ex.Collapse(); }
        }
    }
}
