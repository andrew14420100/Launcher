using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace GimzzyLauncher
{
    // Keyboard: Ctrl K search, [ ] previous and next page, Alt ← Alt → back and forward, Esc closes, ? shows the shortcuts.
    public partial class Shell
    {
        readonly List<string> back = new List<string>(), forward = new List<string>();
        bool walking;

        // called by Show() before the page changes
        void Remember(string from, string to)
        {
            if (walking || from == null || from == to || from == "search") return;
            back.Add(from); if (back.Count > 50) back.RemoveAt(0);
            forward.Clear();
        }
        void Walk(List<string> from, List<string> to)
        {
            if (from.Count == 0) return;
            var key = from[from.Count - 1]; from.RemoveAt(from.Count - 1);
            if (current != null) to.Add(current);
            walking = true; try { Show(key); } finally { walking = false; }
        }
        void Step(int dir)
        {
            var order = railItems.Select(r => r.Key).ToList();
            int i = order.IndexOf(RailKey(current ?? "home")); if (i < 0) i = 0;
            Show(order[(i + dir + order.Count) % order.Count]);
        }

        void SetupKeys()
        {
            W.PreviewKeyDown += (s, e) =>
            {
                if (e.Handled || Keyboard.FocusedElement is TextBox) return;
                var mods = Keyboard.Modifiers;
                var key = e.Key == Key.System ? e.SystemKey : e.Key;
                if (mods == ModifierKeys.Alt && key == Key.Left) { Walk(back, forward); e.Handled = true; }
                else if (mods == ModifierKeys.Alt && key == Key.Right) { Walk(forward, back); e.Handled = true; }
                else if (mods == ModifierKeys.None && key == Key.BrowserBack) { Walk(back, forward); e.Handled = true; }
                else if (dialog == null && mods == ModifierKeys.None && key == Key.OemOpenBrackets) { Step(-1); e.Handled = true; }
                else if (dialog == null && mods == ModifierKeys.None && key == Key.OemCloseBrackets) { Step(1); e.Handled = true; }
            };
            // "?" arrives as text whatever the keyboard layout
            W.PreviewTextInput += (s, e) =>
            {
                if (e.Text == "?" && !(Keyboard.FocusedElement is TextBox)) { if (dialog != null && dialog.Tag as string == "keys") CloseDialog(); else ShowKeys(); e.Handled = true; }
            };
            W.MouseUp += (s, e) => { if (e.ChangedButton == MouseButton.XButton1) Walk(back, forward); else if (e.ChangedButton == MouseButton.XButton2) Walk(forward, back); };
        }

        // .keys: an acrylic sheet over a dark veil, two columns (keyboard, controller)
        void ShowKeys()
        {
            CloseDialog();
            var veil = new Border { Background = new SolidColorBrush(Color.FromArgb(168, 5, 3, 10)), Tag = "keys" };
            var sheet = new Pane(this, Mat.Acr, 26) { Padding = new Thickness(28, 24, 28, 24), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 760 };
            veil.SizeChanged += (s, e) => sheet.Width = Math.Min(760, e.NewSize.Width - 80);
            var body = new StackPanel();
            body.Children.Add(new TextBlock { Text = "Scorciatoie", FontSize = 20, FontWeight = FontWeights.Bold, Foreground = Ink, FontFamily = Look.Archivo(112), Margin = new Thickness(0, 0, 0, 14) });
            var cols = new Grid(); cols.ColumnDefinitions.Add(new ColumnDefinition()); cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) }); cols.ColumnDefinitions.Add(new ColumnDefinition());
            cols.Children.Add(KeyList("Tastiera", ("Ctrl K", "Cerca"), ("[ ]", "Pagina precedente e successiva"), ("Alt ← Alt →", "Indietro e avanti"),
                ("Tab", "Sposta il focus nell'ordine: barra del titolo, ricerca, menu, pagina, dettagli"), ("Esc", "Chiude menu, ricerca e finestre"), ("?", "Questa schermata")));
            Func<string, string> k = x => SonyPad.Label(padFamily, x);
            var pad = KeyList(padFamily == PadFamily.PlayStation ? "Controller PlayStation" : padFamily == PadFamily.Xbox ? "Controller Xbox" : "Controller",
                (k("LB") + " " + k("RB"), "Pagina precedente e successiva"), (padFamily == PadFamily.PlayStation ? "Tasti direzionali" : "Croce direzionale", "Sposta la selezione"), (k("A"), "Conferma"), (k("B"), "Indietro"), (k("Y"), "Cerca"), (k("Start"), "Gioca"));
            if (padFamily == PadFamily.None) ((StackPanel)pad).Children.Add(new TextBlock { Text = "Su DualSense e DualShock 4: ✕ conferma, ○ indietro, △ cerca, L1 R1 pagine, Options gioca.", FontSize = 12, Foreground = Ink3, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) });
            Grid.SetColumn(pad, 2); cols.Children.Add(pad);
            body.Children.Add(cols);
            sheet.Child = body;
            veil.Child = sheet;
            veil.MouseLeftButtonDown += (s, e) => { if (e.OriginalSource == veil) CloseDialog(); };
            rootGrid.Children.Add(veil); dialog = veil;
            veil.BeginAnimation(UIElement.OpacityProperty, Motion.FromTo(0, 1, Motion.Base, Motion.Out));
            DialogIn(sheet);
        }
        // dlgin: from 10 px lower and 95 %, with the spring
        void DialogIn(FrameworkElement sheet)
        {
            var st = new ScaleTransform(.95, .95); var tt = new TranslateTransform(0, 10);
            sheet.RenderTransformOrigin = new Point(.5, .5); sheet.RenderTransform = new TransformGroup { Children = { st, tt } };
            sheet.BeginAnimation(UIElement.OpacityProperty, Motion.FromTo(0, 1, Motion.Gentle, Motion.Out));
            var sp = Motion.To(1, Motion.Gentle, Motion.Spring); st.BeginAnimation(ScaleTransform.ScaleXProperty, sp); st.BeginAnimation(ScaleTransform.ScaleYProperty, sp);
            tt.BeginAnimation(TranslateTransform.YProperty, Motion.To(0, Motion.Gentle, Motion.Spring));
            FollowGlass(500);
        }
        FrameworkElement KeyList(string title, params (string keys, string what)[] rows)
        {
            var sp = new StackPanel();
            sp.Children.Add(new Spaced { Size = 11, Spacing = .14, LineHeight = 16, Margin = new Thickness(0, 0, 0, 8) }.Add(title.ToUpperInvariant(), FontWeights.Bold, Ink3));
            var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            int r = 0;
            foreach (var (keys, what) in rows)
            {
                g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var kp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, r == 0 ? 0 : 8, 14, 0) };
                foreach (var k in keys.Split(' ')) kp.Children.Add(Kbd(k));
                Grid.SetRow(kp, r); g.Children.Add(kp);
                var t = new TextBlock { Text = what, FontSize = 13, Foreground = Ink2, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, r == 0 ? 0 : 8, 0, 0) };
                Grid.SetRow(t, r); Grid.SetColumn(t, 1); g.Children.Add(t);
                r++;
            }
            sp.Children.Add(g);
            return sp;
        }
        // .kbd: 11 px, 1 px 7 px, 6 px corners, a faint ring
        internal static Border Kbd(string k) => new Border
        {
            CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(46, 255, 255, 255)), Background = new SolidColorBrush(Color.FromArgb(13, 255, 255, 255)),
            Padding = new Thickness(7, 1, 7, 1), Margin = new Thickness(0, 0, 4, 0),
            Child = new TextBlock { Text = k, FontSize = 11, LineHeight = 16, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, Foreground = Ink2 }
        };
    }
}
