// Xbox-compatible controllers (XInput, the first one connected), as the shortcuts sheet lists them: LB RB previous and next
// page, the D-pad moves the selection, A confirms, B goes back, Y searches, Start plays. Read only while the launcher's window
// is in front and the game is not running, so the controller belongs to the game while playing and nothing polls in the background.
using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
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

        DispatcherTimer padTimer;
        int padUser = -1, padMissed;
        ushort padLast;
        bool padOld, padNone;
        DateTime padRepeat;

        void SetupPad()
        {
            padTimer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(50) };
            padTimer.Tick += (s, e) => PadTick();
            Action sync = () => { if (W.IsActive && !padNone && !Run.Running) padTimer.Start(); else padTimer.Stop(); };
            W.Activated += (s, e) => { padMissed = 0; sync(); };
            W.Deactivated += (s, e) => padTimer.Stop();
            Run.StateChanged += () => W.Dispatcher.BeginInvoke(sync);
            sync();
        }

        bool PadRead(int user, out XInputState st)
        {
            st = default(XInputState);
            try { return (padOld ? GetState910(user, out st) : GetState14(user, out st)) == 0; }
            catch (DllNotFoundException) when (!padOld) { padOld = true; return PadRead(user, out st); }
            catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException) { padNone = true; padTimer.Stop(); Log.W("controller: XInput non disponibile (" + e.Message + ")"); return false; }
        }

        void PadTick()
        {
            if (Run.Running) { padTimer.Stop(); return; }
            var st = default(XInputState);
            if (padUser < 0 || !PadRead(padUser, out st))
            {
                // nobody connected: look again every second, not twenty times a second
                padUser = -1; padLast = 0;
                if (padMissed++ % 20 != 0) return;
                for (int u = 0; u < 4 && !padNone; u++) if (PadRead(u, out st)) { padUser = u; Log.W("controller " + u + " connesso"); break; }
                if (padUser < 0) return;
                padLast = st.Buttons; return;
            }
            ushort now = st.Buttons, pressed = (ushort)(now & ~padLast);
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
