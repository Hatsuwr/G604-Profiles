using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace G604
{
    // Single-run USB keyboard taps. Each instruction is 3 bytes, except END.
    // No loop, jump, pointer, consumer, modifier or mouse instructions.
    internal static class Sequences
    {
        const int MaxKeys = 16, MaxBytes = 200, MaxDelay = 1000;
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

        sealed class Taps
        {
            internal readonly List<string> Labels = new List<string>();
            internal readonly List<int> Holds = new List<int>(), Gaps = new List<int>();
            internal int Duration;
            internal bool Mixed
            {
                get { return Holds.Exists(x => x != Holds[0]) || Gaps.Exists(x => x != Gaps[0]); }
            }
        }

        static int ReadDelay(byte[] data, ref int pos)
        {
            if (pos >= data.Length || data[pos] != Delay) return 0;
            if (pos + 3 > data.Length) return -1;
            int value = data[pos + 1] * 256 + data[pos + 2];
            pos += 3;
            return value <= MaxDelay ? value : -1;
        }

        static Taps Parse(byte[] data)
        {
            if (data == null || data.Length < 7 || data.Length > MaxBytes || data[data.Length - 1] != End)
                return null;
            Taps t = new Taps();
            int pos = 0;
            while (pos < data.Length - 1)
            {
                if (t.Labels.Count >= MaxKeys) return null;
                if (pos != 0)
                {
                    int gap = ReadDelay(data, ref pos);
                    if (gap < 0) return null;
                    t.Gaps.Add(gap);
                    t.Duration += gap;
                }
                if (pos + 3 > data.Length || data[pos] != Down || data[pos + 1] != 0) return null;
                byte code = data[pos + 2];
                if (Names[code] == null) return null;
                pos += 3;
                int hold = ReadDelay(data, ref pos);
                if (hold < 0 || pos + 3 > data.Length || data[pos] != Up ||
                    data[pos + 1] != 0 || data[pos + 2] != code) return null;
                pos += 3;
                t.Labels.Add(Names[code]);
                t.Holds.Add(hold);
                t.Duration += hold;
            }
            return pos == data.Length - 1 && t.Labels.Count != 0 ? t : null;
        }

        public static bool Valid(byte[] bytes) { return Parse(bytes) != null; }

        public static string Describe(byte[] bytes)
        {
            Taps t = Parse(bytes);
            if (t == null) return null;
            if (t.Labels.Count <= 4) return String.Join(" \u2192 ", t.Labels);
            return String.Join(" \u2192 ", t.Labels.GetRange(0, 3)) + "  +" + (t.Labels.Count - 3);
        }

        static void Pause(List<byte> bytes, int ms)
        {
            if (ms == 0) return;
            bytes.Add(Delay);
            bytes.Add((byte)(ms >> 8));
            bytes.Add((byte)(ms & 255));
        }

        static bool TryMs(string value, out int ms)
        {
            return Int32.TryParse((value ?? "").Trim(), NumberStyles.None,
                CultureInfo.InvariantCulture, out ms) && ms <= MaxDelay;
        }

        // Return the original data on a no-op, even for nonuniform timing.
        static byte[] Encode(string input, string hold, string gap, byte[] original,
            bool keepTiming, out string error)
        {
            error = "Enter the keys in order, separated by commas.";
            if (String.IsNullOrWhiteSpace(input)) return null;
            string[] parts = input.Split(',');
            if (parts.Length > MaxKeys) { error = "Use up to 16 keys."; return null; }
            byte[] keys = new byte[parts.Length];
            for (int i = 0; i < keys.Length; i++)
            {
                if (!Keys.TryGetValue(parts[i].Trim(), out keys[i]))
                {
                    error = "Check key " + (i + 1) + ". Enter one key per item. Use Comma for the comma key.";
                    return null;
                }
            }
            Taps source = Parse(original);
            int h = 0, g = 0;
            if (keepTiming)
            {
                if (source == null || keys.Length != source.Labels.Count)
                {
                    error = "Clear Keep original timing to change the number of keys.";
                    return null;
                }
            }
            else if (!TryMs(hold, out h) || (keys.Length > 1 && !TryMs(gap, out g)))
            {
                error = "Use whole numbers from 0 to 1,000 milliseconds.";
                return null;
            }
            List<byte> bytes = new List<byte>();
            bool same = source != null && keys.Length == source.Labels.Count;
            for (int i = 0; i < keys.Length; i++)
            {
                if (i > 0)
                {
                    int pause = keepTiming ? source.Gaps[i - 1] : g;
                    same = same && pause == source.Gaps[i - 1];
                    Pause(bytes, pause);
                }
                int duration = keepTiming ? source.Holds[i] : h;
                same = same && Names[keys[i]] == source.Labels[i] && duration == source.Holds[i];
                bytes.Add(Down); bytes.Add(0); bytes.Add(keys[i]);
                Pause(bytes, duration);
                bytes.Add(Up); bytes.Add(0); bytes.Add(keys[i]);
            }
            bytes.Add(End);
            byte[] result = same ? (byte[])original.Clone() : bytes.ToArray();
            if (!Valid(result)) { error = "This sequence cannot be stored."; return null; }
            error = null;
            return result;
        }

        static SolidColorBrush ColorOf(string hex)
        {
            return (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
        }

        static TextBlock Label(string text, double size, bool strong, int top)
        {
            return new TextBlock {
                Text = text, FontSize = size, FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = ColorOf(strong ? "#EFF4F8" : "#A5B3C2"),
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 0)
            };
        }

        static TextBox Field(StackPanel panel, string label, string value, int limit)
        {
            panel.Children.Add(Label(label, 13, true, 14));
            TextBox box = new TextBox {
                MaxLength = limit, Text = value, FontSize = 15, Padding = new Thickness(8, 6, 8, 6),
                Margin = new Thickness(0, 5, 0, 0)
            };
            AutomationProperties.SetName(box, label);
            panel.Children.Add(box);
            return box;
        }

        static Button ActionButton(string label, bool primary)
        {
            return new Button {
                Content = label, Padding = new Thickness(17, 9, 17, 9),
                FontWeight = FontWeights.SemiBold, FontSize = 14, MinWidth = 90,
                Foreground = ColorOf(primary ? "#09241F" : "#EFF4F8"),
                Background = ColorOf(primary ? "#64E0CA" : "#232C36"),
                BorderBrush = ColorOf(primary ? "#64E0CA" : "#354252"),
                Margin = new Thickness(10, 0, 0, 0), IsCancel = !primary
            };
        }

        static Window Create(Window owner, string inputName, byte[] existing)
        {
            Taps prior = Parse(existing);
            bool mixed = prior != null && prior.Mixed;
            Window window = new Window {
                Title = "G604  \u00b7  Key sequence", FontFamily = new FontFamily("Segoe UI"),
                Width = Math.Min(520, SystemParameters.WorkArea.Width), SizeToContent = SizeToContent.Height,
                MaxHeight = Math.Max(200, SystemParameters.WorkArea.Height - 16),
                ResizeMode = ResizeMode.NoResize, Background = ColorOf("#101419"), Foreground = ColorOf("#EFF4F8"),
                FontSize = 14, UseLayoutRounding = true,
                ShowInTaskbar = owner == null, WindowStartupLocation = owner == null ?
                    WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner
            };
            if (owner != null) window.Owner = owner;
            Theme.Chrome(window);
            StackPanel pane = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
            window.Content = new ScrollViewer {
                Content = pane, Background = window.Background, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            pane.Children.Add(Label("Key sequence for " + inputName, 22, true, 0));
            pane.Children.Add(Label("Each press plays the sequence once. Enter up to 16 keys in order.", 14, false, 5));
            if (existing != null && prior == null)
            {
                TextBlock warning = Label("The existing macro uses other actions. Using a new sequence will replace this assignment.", 13, true, 9);
                warning.Foreground = ColorOf("#FFBD8A");
                pane.Children.Add(warning);
            }
            TextBox keys = Field(pane, "Keys", prior == null ? "" : String.Join(", ", prior.Labels), 300);
            keys.TextWrapping = TextWrapping.Wrap;
            pane.Children.Add(Label("Try F3, 4 or 1, F2, F1. Use single keys without modifiers.", 13, false, 6));
            Expander examples = new Expander { Header = "Supported keys", Margin = new Thickness(0, 8, 0, 0), FontSize = 13 };
            examples.Content = Label("A\u2013Z, 0\u20139, F1\u2013F24, Space, Enter, Tab, Esc, Backspace, Left, Right, Up, Down, Home, End, PgUp, PgDn, Insert, Delete\n" +
                "Minus, Equal, LeftBracket, RightBracket, Backslash, Semicolon, Quote, Grave, Comma, Period, Slash\n" +
                "Num0\u2013Num9, NumEnter, NumPlus, NumMinus, NumMultiply, NumDivide, NumDecimal", 13, false, 5);
            pane.Children.Add(examples);
            CheckBox keep = new CheckBox { Content = "Keep original timing", Margin = new Thickness(0, 12, 0, 0),
                IsChecked = mixed, Visibility = mixed ? Visibility.Visible : Visibility.Collapsed };
            pane.Children.Add(keep);
            Grid row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition());
            StackPanel a = new StackPanel { Margin = new Thickness(0, 0, 7, 0) };
            StackPanel b = new StackPanel { Margin = new Thickness(7, 0, 0, 0) };
            Grid.SetColumn(b, 1); row.Children.Add(a); row.Children.Add(b); pane.Children.Add(row);
            TextBox hold = Field(a, "Key hold (ms)", prior == null || mixed ? "50" : prior.Holds[0].ToString(), 4);
            TextBox gap = Field(b, "Gap between keys (ms)", prior == null || mixed || prior.Gaps.Count == 0 ? "50" : prior.Gaps[0].ToString(), 4);
            StackPanel preview = new StackPanel();
            TextBlock arrow = Label("", 16, true, 0), detail = Label("", 13, false, 4);
            arrow.Foreground = ColorOf("#64E0CA");
            preview.Children.Add(arrow); preview.Children.Add(detail);
            pane.Children.Add(new Border {
                Child = preview, Background = ColorOf("#173635"), CornerRadius = new CornerRadius(7),
                Padding = new Thickness(15, 12, 15, 12), Margin = new Thickness(0, 16, 0, 0)
            });
            pane.Children.Add(Label("Review and save the profile to apply this assignment to the mouse.", 13, false, 10));
            StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 17, 0, 0) };
            Button cancel = ActionButton("Cancel", false), use = ActionButton("Use sequence", true);
            buttons.Children.Add(cancel); buttons.Children.Add(use); pane.Children.Add(buttons);
            byte[] staged = null;
            Action refresh = delegate {
                string error;
                bool retain = keep.IsChecked == true;
                row.Visibility = retain ? Visibility.Collapsed : Visibility.Visible;
                gap.IsEnabled = keys.Text.Contains(",");
                staged = Encode(keys.Text, hold.Text, gap.Text, existing, retain, out error);
                Taps t = Parse(staged);
                use.IsEnabled = t != null;
                arrow.Text = t == null ? "Preview" : String.Join(" \u2192 ", t.Labels);
                detail.Foreground = ColorOf(t == null && keys.Text.Length > 0 ? "#FFBD8A" : "#A5B3C2");
                detail.Text = t == null ? error : t.Duration + " ms total delay  \u00b7  " + staged.Length + " bytes";
            };
            keys.TextChanged += delegate { refresh(); };
            hold.TextChanged += delegate { refresh(); };
            gap.TextChanged += delegate { refresh(); };
            keep.Checked += delegate { refresh(); };
            keep.Unchecked += delegate { refresh(); };
            use.Click += delegate { if (Valid(staged)) { window.Tag = staged; window.DialogResult = true; } };
            window.Loaded += delegate { keys.Focus(); keys.SelectAll(); };
            refresh();
            return window;
        }

        public static byte[] Edit(Window owner, string inputName, byte[] existing)
        {
            Window window = Create(owner, inputName, existing);
            return window.ShowDialog() == true ? window.Tag as byte[] : null;
        }
    }
}
