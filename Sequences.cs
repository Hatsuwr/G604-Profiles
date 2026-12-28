using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Linq;

namespace G604
{
    // Keyboard step editor for G604 macro format 1.
    internal static class Sequences
    {
        const byte WaitRelease = 1, WhileHeld = 2;
        const byte Down = 0x43, Up = 0x44, Delay = 0x40, End = 0xff;
        static readonly Dictionary<string, byte> Keys =
            new Dictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        static readonly string[] Names = new string[256];

        static void Group(int start, string list)
        {
            foreach (string name in list.Split(' '))
            {
                Names[start] = name;
                Keys.Add(name, (byte)start++);
            }
        }

        static Sequences()
        {
            Group(4, "A B C D E F G H I J K L M N O P Q R S T U V W X Y Z");
            Group(30, "1 2 3 4 5 6 7 8 9 0 Enter Esc Backspace Tab Space Minus Equal LeftBracket RightBracket Backslash");
            Group(51, "Semicolon Quote Grave Comma Period Slash");
            Group(58, "F1 F2 F3 F4 F5 F6 F7 F8 F9 F10 F11 F12");
            Group(73, "Insert Home PgUp Delete End PgDn Right Left Down Up");
            Group(84, "NumDivide NumMultiply NumMinus NumPlus NumEnter Num1 Num2 Num3 Num4 Num5 Num6 Num7 Num8 Num9 Num0 NumDecimal");
            Group(104, "F13 F14 F15 F16 F17 F18 F19 F20 F21 F22 F23 F24");
            Keys.Add("Escape", 41);
            Keys.Add("Return", 40);
            Keys.Add("PageUp", 75);
            Keys.Add("PageDown", 78);
            Keys.Add("Del", 76);
            Keys.Add("Ins", 73);
            const string symbols = "-=[]\\;'\u0060./";
            int[] codes = { 45, 46, 47, 48, 49, 51, 52, 53, 55, 56 };
            for (int i = 0; i < symbols.Length; i++)
                Keys.Add(symbols[i].ToString(), (byte)codes[i]);
        }

        // USB keyboard modifier bits, low to high.
        static readonly string[] Modifiers = { "Ctrl", "Shift", "Alt", "Win",
            "Right Ctrl", "Right Shift", "Right Alt", "Right Win" };
        static readonly Key[] ModifierKeys = { Key.LeftCtrl, Key.LeftShift, Key.LeftAlt, Key.LWin,
            Key.RightCtrl, Key.RightShift, Key.RightAlt, Key.RWin };

        // Map WPF key identities, independent of the resulting character or Caps Lock.
        static byte Usage(Key key)
        {
            if (key >= Key.A && key <= Key.Z) return (byte)(4 + (key - Key.A));
            if (key >= Key.D1 && key <= Key.D9) return (byte)(30 + (key - Key.D1));
            if (key >= Key.F1 && key <= Key.F12) return (byte)(58 + (key - Key.F1));
            if (key >= Key.F13 && key <= Key.F24) return (byte)(104 + (key - Key.F13));
            if (key >= Key.NumPad1 && key <= Key.NumPad9) return (byte)(89 + (key - Key.NumPad1));
            switch (key)
            {
                case Key.D0: return 39;
                case Key.Return: return 40;
                case Key.Escape: return 41;
                case Key.Back: return 42;
                case Key.Tab: return 43;
                case Key.Space: return 44;
                case Key.OemMinus: return 45;
                case Key.OemPlus: return 46;
                case Key.OemOpenBrackets: return 47;
                case Key.OemCloseBrackets: return 48;
                case Key.OemPipe: return 49;
                case Key.OemSemicolon: return 51;
                case Key.OemQuotes: return 52;
                case Key.OemTilde: return 53;
                case Key.OemComma: return 54;
                case Key.OemPeriod: return 55;
                case Key.OemQuestion: return 56;
                case Key.Insert: return 73;
                case Key.Home: return 74;
                case Key.PageUp: return 75;
                case Key.Delete: return 76;
                case Key.End: return 77;
                case Key.PageDown: return 78;
                case Key.Right: return 79;
                case Key.Left: return 80;
                case Key.Down: return 81;
                case Key.Up: return 82;
                case Key.Divide: return 84;
                case Key.Multiply: return 85;
                case Key.Subtract: return 86;
                case Key.Add: return 87;
                case Key.NumPad0: return 98;
                case Key.Decimal: return 99;
            }
            return 0;
        }

        internal static string CapturedName(Key key, byte flags)
        {
            byte usage = Usage(key);
            if (usage == 0 && (key != Key.None || flags == 0)) return null;
            return new Tap { Flags = flags, Key = usage }.Name;
        }

        sealed class Tap
        {
            internal byte Flags, Key;
            internal int Hold, Gap;
            internal string Name {
                get {
                    var parts = Modifiers.Where((name, i) => (Flags & (1 << i)) != 0).ToList();
                    // Plain letter taps type lowercase with Caps Lock off.
                    // Chords retain familiar labels such as Ctrl+A and Shift+A.
                    if (Key != 0) parts.Add(Flags == 0 && Key >= 4 && Key <= 29
                        ? Names[Key].ToLowerInvariant() : Names[Key]);
                    return String.Join("+", parts);
                }
            }
            internal static Tap FromText(string text)
            {
                var tap = new Tap();
                var parts = text.Split('+');
                for (int i = 0; i < parts.Length; i++)
                {
                    string name = parts[i].Trim();
                    if (i == parts.Length - 1 && Keys.TryGetValue(name, out tap.Key)) return tap;
                    if (name.StartsWith("Left ", StringComparison.OrdinalIgnoreCase)) name = name.Substring(5);
                    if (name.Equals("Control", StringComparison.OrdinalIgnoreCase)) name = "Ctrl";
                    if (name.Equals("Right Control", StringComparison.OrdinalIgnoreCase)) name = "Right Ctrl";
                    int mod = Array.FindIndex(Modifiers, s => s.Equals(name, StringComparison.OrdinalIgnoreCase));
                    if (mod < 0 || (tap.Flags & (1 << mod)) != 0) return null;
                    tap.Flags |= (byte)(1 << mod);
                }
                return tap.Flags != 0 ? tap : null;
            }
        }

        sealed class Taps : List<Tap>
        {
            internal int ReleaseAt = -1;
            internal bool Repeat;
            internal long Duration { get { return this.Sum(t => (long)t.Hold + t.Gap); } }
            internal string Summary {
                get {
                    var text = String.Join(" → ", this.Take(Count > 4 ? 3 : Count).Select(t => t.Name));
                    if (Count > 4) text += "  +" + (Count - 3);
                    if (Repeat) return "Repeat · " + text;
                    if (ReleaseAt > 0)
                        return "Press " + this[0].Name + (ReleaseAt > 1 ? " …" : "") +
                            "  /  Release " + this[ReleaseAt].Name + (Count > ReleaseAt+1 ? " …" : "");
                    return text;
                }
            }
        }

        static int ReadDelay(byte[] data, ref int pos)
        {
            int ms = 0;
            while (pos < data.Length && data[pos] == Delay)
            {
                if (pos + 3 > data.Length) return -1;
                ms += ImageData.Word(data, pos + 1);
                pos += 3;
            }
            return ms;
        }

        static bool Event(byte[] data, ref int pos, byte op, int flags, int key)
        {
            if (pos + 3 > data.Length || data[pos] != op || data[pos+1] != flags || data[pos+2] != key)
                return false;
            pos += 3;
            return true;
        }

        static Tap ReadTap(byte[] data, ref int pos)
        {
            if (pos + 3 > data.Length || data[pos] != Down) return null;
            var tap = new Tap();
            // Native format 1 includes the modifiers in both keyboard events.
            if (data[pos+2] < 0xe0)
            {
                tap.Flags = data[pos+1];
                tap.Key = data[pos+2];
                if (tap.Key == 0 ? tap.Flags == 0 : Names[tap.Key] == null) return null;
                pos += 3;
                tap.Hold = ReadDelay(data, ref pos);
                return tap.Hold >= 0 && Event(data,ref pos,Up,tap.Flags,tap.Key) ? tap : null;
            }

            // v0.9.6 emitted separate modifier pairs around the main key.
            // Verify the exact reverse order and keep the bytes on an unchanged edit.
            int start = pos;
            while (pos + 3 <= data.Length && data[pos] == Down && data[pos+2] >= 0xe0)
            {
                int mod = data[pos+2] - 0xe0;
                if (mod >= 8 || (tap.Flags & (1 << mod)) != 0 || !Event(data,ref pos,Down,1 << mod,0xe0+mod))
                    return null;
                tap.Flags |= (byte)(1 << mod);
            }
            int last = pos - 3;
            if (pos + 3 <= data.Length && data[pos] == Down)
            {
                tap.Key = data[pos+2];
                if (Names[tap.Key] == null || !Event(data,ref pos,Down,0,tap.Key)) return null;
            }
            else if (last != start) return null;
            tap.Hold = ReadDelay(data, ref pos);
            if (tap.Hold < 0 || (tap.Key != 0 && !Event(data,ref pos,Up,0,tap.Key))) return null;
            for (int i = last; i >= start; i -= 3)
                if (!Event(data,ref pos,Up,data[i+1],data[i+2])) return null;
            return tap;
        }

        // Accept only balanced steps. Mixed or unfamiliar macros stay opaque.
        // Never accept 03 (repeat indefinitely) or a modifier across a boundary.
        static Taps Parse(byte[] data)
        {
            if (data == null || data.Length < 7 || data.Length > MacroBank.MaxCodeBytes || data[data.Length-1] != End)
                return null;
            var taps = new Taps();
            int pos = 0;
            while (pos < data.Length - 1)
            {
                var tap = ReadTap(data, ref pos);
                if (tap == null) return null;
                taps.Add(tap);
                if (pos >= data.Length) return null;
                if (data[pos] == WaitRelease)
                {
                    if (taps.ReleaseAt >= 0 || ++pos >= data.Length-1) return null;
                    taps.ReleaseAt = taps.Count;
                    continue;
                }
                int before = pos;
                tap.Gap = ReadDelay(data, ref pos);
                if (tap.Gap < 0 || pos >= data.Length) return null;
                if (data[pos] == WhileHeld)
                {
                    if (taps.ReleaseAt >= 0 || ++pos != data.Length-1 || taps.Duration == 0) return null;
                    taps.Repeat = true;
                }
                else if (pos != before && pos == data.Length-1) return null;
            }
            return pos == data.Length-1 && taps.Count != 0 ? taps : null;
        }

        public static bool Valid(byte[] bytes) { return Parse(bytes) != null; }
        public static string Describe(byte[] bytes)
        {
            var taps = Parse(bytes);
            return taps == null ? null : taps.Summary;
        }

        static void Pause(List<byte> code, int ms)
        {
            while (ms > 0)
            {
                int wait = Math.Min(ms, UInt16.MaxValue);
                code.Add(Delay); code.Add((byte)(wait >> 8)); code.Add((byte)wait);
                ms -= wait;
            }
        }
        static bool TryMs(string value, out int ms)
        {
            return Int32.TryParse(value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out ms);
        }

        // Budget the encoded bytes first so even an enormous pasted number
        // cannot allocate more memory than a complete G604 macro bank.
        static byte[] Encode(Taps taps, byte[] original, Taps prior)
        {
            bool same = prior != null && taps.Count == prior.Count && prior.Repeat == taps.Repeat &&
                        prior.ReleaseAt == taps.ReleaseAt;
            long size = taps.Repeat || taps.ReleaseAt >= 0 ? 2 : 1;
            for (int i = 0; i < taps.Count; i++)
            {
                var tap = taps[i];
                if (same) same = tap.Hold == prior[i].Hold && tap.Gap == prior[i].Gap &&
                                 tap.Key == prior[i].Key && tap.Flags == prior[i].Flags;
                size += 6;
                size += 3 * ((tap.Hold + 65534L) / 65535 + (tap.Gap + 65534L) / 65535);
            }
            if (same) return original;
            if (size > MacroBank.MaxCodeBytes) return null;
            var bytes = new List<byte>((int)size);
            for (int i = 0; i < taps.Count; i++)
            {
                if (i == taps.ReleaseAt) bytes.Add(WaitRelease);
                var t = taps[i];
                bytes.Add(Down); bytes.Add(t.Flags); bytes.Add(t.Key);
                Pause(bytes, t.Hold);
                bytes.Add(Up); bytes.Add(t.Flags); bytes.Add(t.Key);
                Pause(bytes, t.Gap);
            }
            if (taps.Repeat) bytes.Add(WhileHeld);
            bytes.Add(End);
            return bytes.ToArray();
        }

        // Created only when the user selects Key sequence in the picker.
        internal sealed class TapEditor : StackPanel
        {
            // Even without any waits each tap needs a down and an up. This
            // bounds UI creation on bad pastes, independent of the space check.
            const int PhysicalBound = (MacroBank.MaxCodeBytes - 1) / 6;
            readonly byte[] original;
            readonly Taps prior;
            readonly Func<byte[],string> checkSpace;
            readonly ComboBox mode = new ComboBox { MinHeight = 32 };
            readonly TextBox keys = KeyField("Keys"), release = KeyField("On release");
            readonly DockPanel releaseRow;
            readonly StackPanel timing = new StackPanel(), rows = new StackPanel();
            readonly Button copy = new Button { Content = "Apply first row to all", FontSize = 12,
                Padding = new Thickness(9,4,9,4), HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0,6,0,0) };
            readonly List<Step> pressRows = new List<Step>(), releaseRows = new List<Step>();
            readonly TextBlock prompt = Label(""), releaseHeader = Label("On release");
            bool updating;
            int visiblePress = -1, visibleRelease = -1;
            internal event Action Changed;
            internal byte[] Value { get; private set; }
            internal string Message { get; private set; }
            internal bool HasError { get { return Value == null && !String.IsNullOrWhiteSpace(keys.Text); } }
            internal string Hint {
                get {
                    if (mode.SelectedIndex == 1) return "Experimental on G604. The last gap sets the pause between cycles. The current cycle may finish after release.";
                    if (mode.SelectedIndex == 2) return "Experimental on G604. The second group waits for you to release the button.";
                    return "Plays once per press. Each gap starts when the key is released.";
                }
            }
            static TextBox KeyField(string name)
            {
                var box = new TextBox { TextWrapping = TextWrapping.Wrap, MaxLines = 2,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0,4,0,4) };
                AutomationProperties.SetName(box, name);
                return box;
            }

            // Only a deliberately focused Record button handles these events.
            // The adjacent text field keeps normal selection, paste and undo.
            static DockPanel KeyRow(TextBox field, string name)
            {
                var row = new DockPanel();
                var record = new Button { Content = "Record", Width = 75, FontSize = 13,
                    Padding = new Thickness(5,4,5,4), Margin = new Thickness(7,4,0,4),
                    ToolTip = "Append shortcuts. Esc or a change of focus stops recording." };
                AutomationProperties.SetName(record, "Record " + name);
                DockPanel.SetDock(record, Dock.Right);
                row.Children.Add(record);
                row.Children.Add(field);
                bool active = false;
                byte pending = 0;
                Action<bool> listen = on => {
                    active = on;
                    pending = 0;
                    record.Content = on ? "Stop" : "Record";
                    record.Foreground = Theme.Ink(on ? "#64E0CA" : "#EFF4F8");
                    AutomationProperties.SetName(record, (on ? "Stop recording " : "Record ") + name);
                };
                Action<string> append = step => {
                    string current = field.Text.TrimEnd();
                    field.Text = current + (current.Length == 0 ? "" : current.EndsWith(",") ? " " : ", ") + (step ?? "?");
                    field.CaretIndex = field.Text.Length;
                    field.ScrollToEnd();
                };
                record.Click += delegate { listen(!active && record.Focus()); };
                record.LostKeyboardFocus += delegate { listen(false); };
                record.IsVisibleChanged += delegate { if (!record.IsVisible) listen(false); };
                record.PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                    if (!active) return;
                    e.Handled = true;
                    var key = e.Key == Key.System ? e.SystemKey : e.Key;
                    if (e.IsRepeat) return;
                    if (key == Key.Escape) { listen(false); return; }
                    byte flags = 0;
                    for (int i=0; i<ModifierKeys.Length; i++)
                        if (e.KeyboardDevice.IsKeyDown(ModifierKeys[i])) flags |= (byte)(1 << i);
                    if (Array.IndexOf(ModifierKeys, key) >= 0) { pending = flags; return; }
                    pending = 0;
                    append(CapturedName(key, flags));
                };
                record.PreviewKeyUp += delegate(object sender, KeyEventArgs e) {
                    if (!active) return;
                    e.Handled = true;
                    var key = e.Key == Key.System ? e.SystemKey : e.Key;
                    if (pending == 0 || Array.IndexOf(ModifierKeys, key) < 0) return;
                    append(CapturedName(Key.None, pending));
                    pending = 0;
                };
                return row;
            }

            sealed class Step
            {
                internal Grid Row;
                internal TextBlock Key;
                internal TextBox Hold, Gap;
            }

            static TextBlock Label(string text)
            {
                return new TextBlock { Text = text, Foreground = Theme.Ink("#B8C8D6"), FontSize = 13,
                    TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            }

            static Grid Row(FrameworkElement key, FrameworkElement hold, FrameworkElement gap)
            {
                var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
                row.ColumnDefinitions.Add(new ColumnDefinition());
                for (int i = 1; i <= 2; i++)
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(108) });
                Grid.SetColumn(hold, 1);
                Grid.SetColumn(gap, 2);
                row.Children.Add(key);
                row.Children.Add(hold);
                row.Children.Add(gap);
                return row;
            }

            TextBox DelayField(int ms)
            {
                var box = new TextBox { FontSize = 14, Padding = new Thickness(7, 4, 7, 4),
                    Text = ms.ToString(CultureInfo.InvariantCulture), Margin = new Thickness(0, 0, 8, 0) };
                box.GotKeyboardFocus += delegate { box.SelectAll(); };
                box.TextChanged += delegate { if (!updating) Refresh(); };
                return box;
            }

            internal TapEditor(byte[] existing, Func<byte[],string> capacity)
            {
                original = existing;
                prior = Parse(existing);
                checkSpace = capacity;
                Margin = new Thickness(0, 12, 0, 0);
                var top = new DockPanel { Margin = new Thickness(0,0,0,9) };
                var title = Label("Playback"); title.Width = 88;
                top.Children.Add(title);
                AutomationProperties.SetName(mode,"Playback");
                mode.Items.Add("Once");
                mode.Items.Add("Repeat while held");
                mode.Items.Add("On press and release");
                mode.SelectedIndex = prior == null ? 0 : prior.Repeat ? 1 : prior.ReleaseAt >= 0 ? 2 : 0;
                top.Children.Add(mode);
                Children.Add(top);
                Children.Add(prompt);
                if (prior != null)
                {
                    int split = prior.ReleaseAt < 0 ? prior.Count : prior.ReleaseAt;
                    keys.Text = String.Join(", ", prior.Take(split).Select(t=>t.Name));
                    release.Text = String.Join(", ", prior.Skip(split).Select(t=>t.Name));
                }
                Children.Add(KeyRow(keys, "keys"));
                Children.Add(releaseHeader);
                releaseRow = KeyRow(release, "release keys");
                Children.Add(releaseRow);
                var help = new Expander { Header = "Supported keys", FontSize = 13, Content = Label(
                    "Ctrl, Shift, Alt or Win + a key, e.g. Ctrl+Shift+T or Right Alt+E. Use Comma for a comma.\n" +
                    "A–Z, 0–9, F1–F24, Space, Enter, Tab, Esc, Backspace, Left, Right, Up, Down, Home, End, PgUp, PgDn, Insert, Delete\n" +
                    "Minus, Equal, LeftBracket, RightBracket, Backslash, Semicolon, Quote, Grave, Comma, Period, Slash\n" +
                    "Num0–Num9, NumEnter, NumPlus, NumMinus, NumMultiply, NumDivide, NumDecimal") };
                Children.Add(help);
                timing.Margin = new Thickness(0, 10, 0, 0);
                var header = Row(Label("Step     Key"), Label("Hold (ms)"), Label("Gap after (ms)"));
                timing.Children.Add(header);
                var scroll = new ScrollViewer { Content = rows, MaxHeight = 170,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
                scroll.ScrollChanged += delegate {
                    header.Margin = new Thickness(0, 2, Math.Max(0, scroll.ActualWidth - scroll.ViewportWidth), 2);
                };
                timing.Children.Add(scroll);
                timing.Children.Add(copy);
                Children.Add(timing);
                copy.Click += delegate {
                    updating = true;
                    foreach (Step step in pressRows.Take(visiblePress).Concat(releaseRows.Take(visibleRelease)))
                    {
                        step.Hold.Text = pressRows[0].Hold.Text;
                        if (pressRows[0].Gap.Visibility == Visibility.Visible && step.Gap.Visibility == Visibility.Visible)
                            step.Gap.Text = pressRows[0].Gap.Text;
                    }
                    updating = false;
                    Refresh();
                };
                mode.SelectionChanged += delegate { Refresh(); };
                keys.TextChanged += delegate { Refresh(); };
                release.TextChanged += delegate { Refresh(); };
                Refresh();
            }

            Step GetStep(int i, bool onRelease)
            {
                var group = onRelease ? releaseRows : pressRows;
                if (group.Count > i) return group[i];
                Tap old = null;
                if (prior != null)
                {
                    int split = prior.ReleaseAt < 0 ? prior.Count : prior.ReleaseAt;
                    if (onRelease && split+i < prior.Count) old = prior[split+i];
                    if (!onRelease && i < split) old = prior[i];
                }
                var step = new Step {
                    Key = Label(""),
                    Hold = DelayField(old == null ? 50 : old.Hold),
                    Gap = DelayField(old == null ? 50 : old.Gap)
                };
                var key = new DockPanel();
                var index = Label((i+1).ToString());
                index.Width = 40;
                key.Children.Add(index);
                step.Key.FontWeight = FontWeights.SemiBold;
                step.Key.Foreground = Theme.Ink("#EFF4F8");
                key.Children.Add(step.Key);
                step.Row = Row(key, step.Hold, step.Gap);
                step.Row.MinHeight = 30;
                group.Add(step);
                return step;
            }

            void LayoutSteps(int press, int up)
            {
                if (visiblePress == press && visibleRelease == up) return;
                visiblePress = press; visibleRelease = up;
                rows.Children.Clear();
                for (int i=0;i<press;i++) rows.Children.Add(GetStep(i,false).Row);
                if (up > 0)
                {
                    var divider = Label("On release");
                    divider.Foreground = Theme.Ink("#81E8D5");
                    divider.Margin = new Thickness(0,6,0,3);
                    rows.Children.Add(divider);
                    for (int i=0;i<up;i++) rows.Children.Add(GetStep(i,true).Row);
                }
                timing.Visibility = press+up == 0 ? Visibility.Collapsed : Visibility.Visible;
                copy.Visibility = press > 0 && press+up > 1 ? Visibility.Visible : Visibility.Collapsed;
            }

            static string[] Parts(string text)
            {
                return String.IsNullOrWhiteSpace(text) ? new string[0] :
                    text.Split(new[]{','}, PhysicalBound+1);
            }

            void Refresh()
            {
                bool split = mode.SelectedIndex == 2, repeat = mode.SelectedIndex == 1;
                prompt.Text = split ? "On press" : "Click Record to capture keys, or type names with + and commas.";
                releaseHeader.Visibility = releaseRow.Visibility = split ? Visibility.Visible : Visibility.Collapsed;
                string[] press = Parts(keys.Text), up = split ? Parts(release.Text) : new string[0];
                int count = press.Length+up.Length;
                string error = press.Length == 0 ? "" :
                    split && up.Length == 0 ? "Enter the keys to play on release." : null;
                var taps = new Taps { Repeat = repeat, ReleaseAt = split ? press.Length : -1 };
                if (count > PhysicalBound)
                {
                    count = 0;
                    error = "These steps exceed the mouse’s entire macro memory.";
                    LayoutSteps(0,0);
                }
                else LayoutSteps(press.Length,up.Length);
                for (int i=0; i<count; i++)
                {
                    bool onRelease = i >= press.Length;
                    int n = onRelease ? i-press.Length : i;
                    Step step = GetStep(n,onRelease);
                    bool hasGap = repeat || n+1 < (onRelease ? up.Length : press.Length);
                    step.Gap.Visibility = hasGap ? Visibility.Visible : Visibility.Hidden;
                    var tap = Tap.FromText(onRelease ? up[n] : press[n]);
                    string key = tap == null ? "?" : tap.Name;
                    string label = (onRelease ? "release step " : "step ") + (n+1);
                    if (step.Key.Text != key)
                    {
                        step.Key.Text = key;
                        AutomationProperties.SetName(step.Hold, "Hold " + label + " " + key + " (ms)");
                        AutomationProperties.SetName(step.Gap, "Gap after " + label + " " + key + " (ms)");
                    }
                    int hold, gap = 0;
                    bool validHold = TryMs(step.Hold.Text,out hold);
                    bool validGap = !hasGap || TryMs(step.Gap.Text,out gap);
                    step.Hold.BorderBrush = Theme.Ink(validHold ? "#3A4959" : "#FF9898");
                    step.Gap.BorderBrush = Theme.Ink(validGap ? "#3A4959" : "#FF9898");
                    if (error == null && tap == null) error = "Check " + label + ". Use a key or a shortcut like Ctrl+T.";
                    if (error == null && (!validHold || !validGap))
                        error = "Check " + label + ". Use whole milliseconds, starting at zero.";
                    if (error == null)
                    {
                        tap.Hold = hold; tap.Gap = gap;
                        taps.Add(tap);
                    }
                }
                int ms;
                bool copyGap = visiblePress > 0 && pressRows[0].Gap.Visibility == Visibility.Visible;
                copy.Content = copyGap ? "Apply first row to all" : "Apply first hold to all";
                copy.IsEnabled = visiblePress > 0 && TryMs(pressRows[0].Hold.Text,out ms) &&
                    (!copyGap || TryMs(pressRows[0].Gap.Text,out ms));
                if (error == null && repeat && taps.Duration == 0) error = "Enter a hold or a gap before repeating.";
                Value = error == null ? Encode(taps,original,prior) : null;
                if (error == null && Value == null) error = "The sequence needs more memory than the mouse has.";
                if (error == null && checkSpace != null && !Object.ReferenceEquals(original,Value))
                    error = checkSpace(Value);
                if (error != null) Value = null;
                Message = error ?? (taps.Count + (taps.Count == 1 ? " step" : " steps") + "   ·   " +
                    taps.Duration.ToString("N0") + " ms   ·   " + Value.Length + " bytes");
                if (Changed != null) Changed();
            }
        }
    }
}
