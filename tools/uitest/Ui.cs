// The launcher's window as a person uses it: elements found through UI Automation, clicked with the real mouse or
// pressed through their Invoke pattern, text typed with the keyboard. Every wait has a limit and says what it waited for.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;

namespace UiTest
{
    sealed class UiFailure : Exception { public UiFailure(string m) : base(m) { } }

    sealed class Ui
    {
        public readonly Process Proc;
        public AutomationElement Window;
        public Ui(Process p) { Proc = p; }

        public static T Wait<T>(Func<T> get, double seconds, string what) where T : class
        {
            var until = DateTime.Now.AddSeconds(seconds);
            Exception last = null;
            while (DateTime.Now < until)
            {
                try { var v = get(); if (v != null) return v; } catch (ElementNotAvailableException e) { last = e; } catch (InvalidOperationException e) { last = e; } catch (COMException e) { last = e; }
                Thread.Sleep(150);
            }
            throw new UiFailure("Non trovato entro " + seconds + " s: " + what + (last != null ? " (" + last.Message + ")" : ""));
        }
        public static void WaitTrue(Func<bool> cond, double seconds, string what) => Wait(() => cond() ? "" : null, seconds, what);

        // after the launcher rebuilt its window (a change of materials or of graphics profile): the new one, by its handle
        public AutomationElement Reattach(double seconds)
        {
            var old = Proc.MainWindowHandle;
            Window = Wait(() =>
            {
                Proc.Refresh();
                if (Proc.HasExited) throw new UiFailure("Il launcher si è chiuso ricostruendo la finestra (codice " + Proc.ExitCode + ")");
                var h = Proc.MainWindowHandle;
                return h == IntPtr.Zero || h == old ? null : AutomationElement.FromHandle(h);
            }, seconds, "nuova finestra del launcher");
            return Window;
        }
        // a choice in a drop-down list, through its Expand and SelectionItem patterns
        public void Choose(AutomationElement combo, string item)
        {
            if (combo.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var ec)) { ((ExpandCollapsePattern)ec).Expand(); Thread.Sleep(300); }
            var it = Wait(() => combo.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, item)), 5, "voce «" + item + "»");
            ((SelectionItemPattern)it.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
            Thread.Sleep(300);
        }

        public AutomationElement Attach(double seconds)
        {
            Window = Wait(() =>
            {
                Proc.Refresh();
                if (Proc.HasExited) throw new UiFailure("Il launcher si è chiuso durante l'avvio (codice " + Proc.ExitCode + ")");
                if (Proc.MainWindowHandle == IntPtr.Zero) return null;
                return AutomationElement.FromHandle(Proc.MainWindowHandle);
            }, seconds, "finestra principale del launcher");
            return Window;
        }

        // ---------- finding ----------
        public IEnumerable<AutomationElement> All(ControlType type = null, AutomationElement root = null)
        {
            Condition c = type == null ? Condition.TrueCondition : new PropertyCondition(AutomationElement.ControlTypeProperty, type);
            return (root ?? Window).FindAll(TreeScope.Descendants, c).Cast<AutomationElement>();
        }
        public AutomationElement ById(string id, AutomationElement root = null)
            => (root ?? Window).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, id));

        // Every button of the process, in whichever top-level window it is: the attached Window can be a
        // rebuilt or replaced one (a dialog over a new window, the old element gone stale), and a button
        // that exists must not read as missing because the search root was yesterday's window.
        public List<AutomationElement> ProcessButtons()
        {
            var found = new List<AutomationElement>();
            try
            {
                foreach (AutomationElement top in AutomationElement.RootElement.FindAll(TreeScope.Children,
                    new PropertyCondition(AutomationElement.ProcessIdProperty, Proc.Id)))
                {
                    try { found.AddRange(top.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button)).Cast<AutomationElement>()); }
                    catch (Exception) { }   // a window that closed while looking
                }
            }
            catch (Exception) { }
            return found;
        }

        // Point Window at the process's current main window again, when there is one.
        public void RefreshWindow()
        {
            try
            {
                Proc.Refresh();
                if (!Proc.HasExited && Proc.MainWindowHandle != IntPtr.Zero) Window = AutomationElement.FromHandle(Proc.MainWindowHandle);
            }
            catch (Exception) { }
        }
        public AutomationElement Button(string name, string row = null)
            => All(ControlType.Button).FirstOrDefault(b => Name(b) == name && b.Current.IsEnabled && (row == null || (b.Current.HelpText ?? "").StartsWith(row, StringComparison.OrdinalIgnoreCase)));
        public AutomationElement WaitButton(string name, string row = null, double seconds = 15)
            => Wait(() => Button(name, row), seconds, "pulsante «" + name + "»" + (row != null ? " della riga «" + row + "»" : ""));
        public AutomationElement Text(Func<string, bool> match)
            => All(ControlType.Text).FirstOrDefault(t => match(t.Current.Name ?? ""));
        public bool HasText(string part) => Text(t => t.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0) != null;
        public string PageTitle() => ById("page-title")?.Current.Name;
        public string DialogTitle() => ById("dialog-title")?.Current.Name;

        // A button's name: its text, or the text inside it when the content is not a plain string (an icon and a label).
        public static string Name(AutomationElement b)
        {
            var n = b.Current.Name;
            if (!string.IsNullOrEmpty(n)) return n;
            var t = b.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text)).Cast<AutomationElement>()
                .Select(x => x.Current.Name).Where(x => !string.IsNullOrEmpty(x) && x.Length > 1).ToList();
            return string.Join(" ", t);
        }

        // ---------- acting ----------
        public void Press(AutomationElement b)
        {
            if (b.TryGetCurrentPattern(InvokePattern.Pattern, out var p)) ((InvokePattern)p).Invoke();
            else Click(b);
        }
        public void Press(string name, string row = null, double seconds = 15) => Press(WaitButton(name, row, seconds));
        public void PressDialog(string style) => Press(Wait(() => ById("dialog-" + style), 10, "pulsante del dialogo (" + style + ")"));

        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extra);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        const uint Down = 0x0002, Up = 0x0004;

        public void Front() { SetForegroundWindow(Proc.MainWindowHandle); Thread.Sleep(120); }

        // A real click at the element's clickable point (or its centre), after bringing the window to the front.
        public void Click(AutomationElement e)
        {
            Front();
            System.Windows.Point pt;
            if (!e.TryGetClickablePoint(out pt))
            {
                var r = e.Current.BoundingRectangle;
                if (r.IsEmpty) throw new UiFailure("Elemento non visibile: " + e.Current.Name);
                pt = new System.Windows.Point(r.X + r.Width / 2, r.Y + r.Height / 2);
            }
            SetCursorPos((int)pt.X, (int)pt.Y); Thread.Sleep(60);
            mouse_event(Down, 0, 0, 0, UIntPtr.Zero); Thread.Sleep(40); mouse_event(Up, 0, 0, 0, UIntPtr.Zero);
            Thread.Sleep(120);
        }

        public void Type(AutomationElement box, string text)
        {
            Front();
            box.SetFocus(); Thread.Sleep(100);
            System.Windows.Forms.SendKeys.SendWait(text.Replace("+", "{+}").Replace("^", "{^}").Replace("%", "{%}").Replace("~", "{~}").Replace("(", "{(}").Replace(")", "{)}"));
            Thread.Sleep(150);
        }
        public void Keys(string keys) { Front(); System.Windows.Forms.SendKeys.SendWait(keys); Thread.Sleep(150); }

        public static string Value(AutomationElement box) => box.TryGetCurrentPattern(ValuePattern.Pattern, out var p) ? ((ValuePattern)p).Current.Value : null;
        public static void SetValue(AutomationElement box, string v) => ((ValuePattern)box.GetCurrentPattern(ValuePattern.Pattern)).SetValue(v);

        public void Nav(string key)
        {
            var rb = Wait(() => ById("nav-" + key), 10, "voce «" + key + "» della barra laterale");
            Click(rb);
        }

        public void Maximize()
        {
            if (Window.TryGetCurrentPattern(WindowPattern.Pattern, out var p))
            {
                var w = (WindowPattern)p;
                if (w.Current.CanMaximize) w.SetWindowVisualState(WindowVisualState.Maximized);
            }
            Thread.Sleep(800);
        }
        public void RequestClose() => ((WindowPattern)Window.GetCurrentPattern(WindowPattern.Pattern)).Close();

        // A system file dialog of the launcher (Apri): the path typed in its name field, then Apri.
        public void ChooseFile(string path)
        {
            var dlg = Wait(() => AutomationElement.RootElement.FindFirst(TreeScope.Descendants, new AndCondition(
                new PropertyCondition(AutomationElement.ProcessIdProperty, Proc.Id), new PropertyCondition(AutomationElement.ClassNameProperty, "#32770"))), 15, "finestra di scelta del file");
            var name = Wait(() => dlg.FindFirst(TreeScope.Descendants, new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
                new PropertyCondition(AutomationElement.AutomationIdProperty, "1148"))), 10, "campo Nome file");
            SetValue(name, path);
            var open = Wait(() => dlg.FindFirst(TreeScope.Children, new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                new PropertyCondition(AutomationElement.AutomationIdProperty, "1"))), 10, "pulsante Apri");
            ((InvokePattern)open.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
            WaitTrue(() => FileDialog() == null, 10, "chiusura della finestra di scelta del file");
        }
        public AutomationElement FileDialog() => AutomationElement.RootElement.FindFirst(TreeScope.Children, new AndCondition(
            new PropertyCondition(AutomationElement.ProcessIdProperty, Proc.Id), new PropertyCondition(AutomationElement.ClassNameProperty, "#32770")));

        public double ScrollPercent()
        {
            var sv = ById("page-scroll");
            return sv != null && sv.TryGetCurrentPattern(ScrollPattern.Pattern, out var p) ? ((ScrollPattern)p).Current.VerticalScrollPercent : -1;
        }
        public void ScrollTo(double percent)
        {
            var sv = Wait(() => ById("page-scroll"), 10, "area scorrevole della pagina");
            ((ScrollPattern)sv.GetCurrentPattern(ScrollPattern.Pattern)).SetScrollPercent(ScrollPattern.NoScroll, percent);
            Thread.Sleep(400);
        }

        public void Screenshot(string file)
        {
            try
            {
                var r = Window.Current.BoundingRectangle;
                using (var bmp = new Bitmap(Math.Max(1, (int)r.Width), Math.Max(1, (int)r.Height)))
                {
                    using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen((int)r.X, (int)r.Y, 0, 0, bmp.Size);
                    bmp.Save(file, ImageFormat.Png);
                }
            }
            catch (Exception) { }
        }
    }
}
