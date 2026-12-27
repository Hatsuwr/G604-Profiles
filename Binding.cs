using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace G604
{
    // The picker deals with one four-byte assignment. It never touches the device.
    internal static class BindingPicker
    {
        private const string Mouse = "Mouse", Keyboard = "Keyboard shortcut",
            Media = "Media and volume", Dpi = "DPI", Profiles = "Profiles",
            Shift = "G-Shift", Off = "Disable this input", Default = "Factory default",
            Keep = "Keep current assignment";
        private static readonly string[] Modifiers = {
            "Ctrl", "Shift", "Alt", "Win", "Right Ctrl", "Right Shift", "Right Alt", "Right Win"
        };

        private sealed class Choice
        {
            public readonly string Group, Label;
            public readonly byte[] Bytes;
            public Choice(string group, string label, int type, int sub, int value)
            {
                Group = group;
                Label = label;
                Bytes = new byte[] { (byte)type, (byte)sub, (byte)(value >> 8), (byte)value };
            }
            public override string ToString() { return Label; }
        }

        // HID++ 0x8100, G604 format 3. Mouse masks and consumer codes are big-endian.
        // Keyboard assignments contain a modifier byte followed by one USB HID usage.
        private static readonly List<Choice> Choices = MakeChoices();
        private static List<Choice> MakeChoices()
        {
            var items = new List<Choice>();
            string[] clicks = { "Left click", "Right click", "Middle click", "Back", "Forward" };
            for (int i = 0; i < clicks.Length; i++)
                items.Add(new Choice(Mouse, clicks[i], 0x80, 1, 1 << i));
            items.Add(new Choice(Mouse, "Scroll up", 0x90, 0x11, 0));
            items.Add(new Choice(Mouse, "Scroll down", 0x90, 0x10, 0));
            items.Add(new Choice(Mouse, "Tilt left", 0x90, 1, 0));
            items.Add(new Choice(Mouse, "Tilt right", 0x90, 2, 0));
            items.Add(new Choice(Dpi, "DPI up", 0x90, 3, 0));
            items.Add(new Choice(Dpi, "DPI down", 0x90, 4, 0));
            items.Add(new Choice(Dpi, "Cycle DPI", 0x90, 5, 0));
            items.Add(new Choice(Dpi, "Default DPI", 0x90, 6, 0));
            items.Add(new Choice(Dpi, "DPI Shift", 0x90, 7, 0));
            items.Add(new Choice(Profiles, "Previous profile", 0x90, 9, 0));
            items.Add(new Choice(Profiles, "Next profile", 0x90, 8, 0));
            items.Add(new Choice(Profiles, "Cycle profiles", 0x90, 10, 0));
            items.Add(new Choice(Shift, "G-Shift", 0x90, 11, 0));
            items.Add(new Choice(Off, "Unassigned", 0x90, 0, 0));
            items.Add(new Choice(Media, "Volume up", 0x80, 3, 0xE9));
            items.Add(new Choice(Media, "Volume down", 0x80, 3, 0xEA));
            items.Add(new Choice(Media, "Mute", 0x80, 3, 0xE2));
            items.Add(new Choice(Media, "Play / pause", 0x80, 3, 0xCD));
            items.Add(new Choice(Media, "Previous track", 0x80, 3, 0xB6));
            items.Add(new Choice(Media, "Next track", 0x80, 3, 0xB5));
            items.Add(new Choice(Media, "Stop playback", 0x80, 3, 0xB7));

            Action<int, string> key = (usage, label) =>
                items.Add(new Choice(Keyboard, label, 0x80, 2, usage));
            for (int i = 0; i < 26; i++) key(4 + i, ((char)('A' + i)).ToString());
            key(0x27, "0");
            for (int i = 1; i <= 9; i++) key(0x1D + i, i.ToString());
            for (int i = 1; i <= 24; i++) key(i < 13 ? 0x39 + i : 0x68 + i - 13, "F" + i);
            key(0x28, "Enter"); key(0x29, "Esc"); key(0x2A, "Backspace");
            key(0x2B, "Tab"); key(0x2C, "Space"); key(0x39, "Caps Lock");
            key(0x46, "Print Screen"); key(0x47, "Scroll Lock"); key(0x48, "Pause");
            key(0x49, "Insert"); key(0x4A, "Home"); key(0x4B, "Page Up");
            key(0x4C, "Delete"); key(0x4D, "End"); key(0x4E, "Page Down");
            key(0x4F, "Right"); key(0x50, "Left"); key(0x51, "Down"); key(0x52, "Up");
            key(0x65, "Menu");
            key(0x2D, "-"); key(0x2E, "="); key(0x2F, "["); key(0x30, "]");
            key(0x31, "\\"); key(0x33, ";"); key(0x34, "'"); key(0x35, "\u0060");
            key(0x36, ","); key(0x37, "."); key(0x38, "/");
            key(0x53, "Num Lock"); key(0x54, "Numpad /"); key(0x55, "Numpad *");
            key(0x56, "Numpad -"); key(0x57, "Numpad +"); key(0x58, "Numpad Enter");
            key(0x62, "Numpad 0");
            for (int i = 1; i <= 9; i++) key(0x58 + i, "Numpad " + i);
            key(0x63, "Numpad decimal");
            key(0, "Modifiers only");
            return items;
        }

        private static bool Valid(byte[] b) { return b != null && b.Length == 4; }
        private static bool Same(byte[] a, byte[] b)
        {
            return Valid(a) && Valid(b) && a[0] == b[0] && a[1] == b[1] &&
                a[2] == b[2] && a[3] == b[3];
        }
        private static Choice Lookup(byte[] b)
        {
            if (!Valid(b)) return null;
            foreach (Choice c in Choices)
            {
                if (Same(c.Bytes, b)) return c;
                if (c.Group == Keyboard && b[0] == 0x80 && b[1] == 2 && c.Bytes[3] == b[3])
                    return c;
            }
            return null;
        }

        public static string Describe(byte[] b)
        {
            if (!Valid(b)) return "Unknown";
            if ((b[0] & 0xF0) == 0) return "Macro";
            if (b[0] == 0xFF || (b[0] == 0x80 && b[1] == 0) ||
                (b[0] == 0x90 && b[1] == 0)) return "Unassigned";
            Choice known = Lookup(b);
            if (known != null)
            {
                if (known.Group != Keyboard) return known.Label;
                var parts = new List<string>();
                for (int i = 0; i < Modifiers.Length; i++)
                    if ((b[2] & (1 << i)) != 0) parts.Add(Modifiers[i]);
                if (b[3] != 0) parts.Add(known.Label);
                return parts.Count == 0 ? "Unassigned" : string.Join(" + ", parts);
            }
            // Describe variants while keeping the original bytes out of the editable catalog.
            if (b[0] == 0x90)
            {
                if (b[1] == 0x0C) return "Battery status";
                if (b[1] == 0x0D) return "Profile " + b[3];
                foreach (var c in Choices)
                    if (c.Bytes[0] == 0x90 && c.Bytes[1] == b[1]) return c.Label;
            }
            if ((b[0] & 0xF0) == 0x10) return "Stop macro";
            if ((b[0] & 0xF0) == 0x20) return "Stop all macros";
            return "Custom " + BitConverter.ToString(b);
        }

        public static byte[] Edit(Window owner, string inputName, byte[] current, byte[] factory)
        {
            if (!Valid(current)) throw new ArgumentException("Expected one four-byte assignment.", "current");
            var picker = new Picker(owner, inputName, current, factory);
            return picker.ShowDialog() == true ? picker.Result : null;
        }

        private sealed class Picker : Window
        {
            private readonly byte[] original, factory;
            private readonly ComboBox category = Choose("Assignment type");
            private readonly ComboBox action = Choose("Action");
            private readonly CheckBox[] modifiers = new CheckBox[4];
            private readonly StackPanel actionGroup = new StackPanel();
            private readonly StackPanel modifierGroup = new StackPanel { Orientation = Orientation.Horizontal };
            private readonly TextBlock actionTitle = Label("Action", 14, true);
            private readonly TextBlock guidance = Label("", 13, false);
            private readonly TextBlock preview = Label("", 16, true);
            private readonly Button accept = MakeButton("Use assignment", true);
            private bool updating;
            public byte[] Result { get; private set; }

            private static SolidColorBrush Ink(string hex)
            {
                var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
                brush.Freeze();
                return brush;
            }
            private static TextBlock Label(string text, double size, bool bold)
            {
                return new TextBlock {
                    Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap,
                    Foreground = Ink(bold ? "#EFF4F8" : "#A5B3C2"),
                    FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal
                };
            }
            private static ComboBox Choose(string name)
            {
                var box = new ComboBox {
                    MinHeight = 36, Padding = new Thickness(9, 6, 8, 6),
                    MaxDropDownHeight = 275, Margin = new Thickness(0, 6, 0, 0),
                    VerticalContentAlignment = VerticalAlignment.Center, IsTextSearchEnabled = true
                };
                AutomationProperties.SetName(box, name);
                return box;
            }
            private static Button MakeButton(string title, bool primary)
            {
                return new Button {
                    Content = title, Padding = new Thickness(17, 9, 17, 9),
                    MinWidth = 90, FontWeight = FontWeights.SemiBold,
                    Foreground = Ink(primary ? "#09241F" : "#EFF4F8"),
                    Background = Ink(primary ? "#64E0CA" : "#232C36"),
                    BorderBrush = Ink(primary ? "#64E0CA" : "#354252")
                };
            }

            public Picker(Window window, string inputName, byte[] current, byte[] defaults)
            {
                original = (byte[])current.Clone();
                factory = Valid(defaults) ? (byte[])defaults.Clone() : null;
                Title = "Assign input";
                if (window != null) Owner = window;
                ShowInTaskbar = false;
                WindowStartupLocation = window == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
                ResizeMode = ResizeMode.NoResize;
                Width = Math.Min(482, SystemParameters.WorkArea.Width);
                MaxHeight = SystemParameters.WorkArea.Height;
                SizeToContent = SizeToContent.Height;
                FontFamily = new FontFamily("Segoe UI");
                FontSize = 14;
                Foreground = Ink("#EFF4F8");
                Background = Ink("#101419");
                UseLayoutRounding = true;
                Theme.Chrome(this);
                var body = new StackPanel { Margin = new Thickness(22, 18, 22, 20) };
                Content = new ScrollViewer { Content = body, Background = this.Background,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
                body.Children.Add(Label(inputName, 22, true));
                var currentLabel = Label("Current assignment   " + Describe(original), 14, false);
                currentLabel.Margin = new Thickness(0, 4, 0, 16);
                body.Children.Add(currentLabel);
                var fields = new StackPanel();
                body.Children.Add(new Border {
                    Background = Ink("#191F27"), BorderBrush = Ink("#354252"),
                    BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9),
                    Padding = new Thickness(17, 15, 17, 15), Child = fields
                });
                fields.Children.Add(Label("Assignment type", 14, true));
                fields.Children.Add(category);
                actionGroup.Margin = new Thickness(0, 14, 0, 0);
                actionGroup.Children.Add(actionTitle);
                actionGroup.Children.Add(action);
                modifierGroup.Margin = new Thickness(0, 13, 0, 0);
                for (int i = 0; i < modifiers.Length; i++)
                {
                    var tick = new CheckBox {
                        Content = Modifiers[i], Margin = new Thickness(0, 0, 18, 0),
                        Padding = new Thickness(5, 0, 0, 0), VerticalContentAlignment = VerticalAlignment.Center,
                        MinHeight = 24
                    };
                    modifiers[i] = tick;
                    tick.Checked += Refresh;
                    tick.Unchecked += Refresh;
                    modifierGroup.Children.Add(tick);
                }
                actionGroup.Children.Add(modifierGroup);
                fields.Children.Add(actionGroup);
                guidance.Margin = new Thickness(0, 12, 0, 0);
                fields.Children.Add(guidance);
                preview.Foreground = Ink("#64E0CA");
                body.Children.Add(new Border {
                    Child = preview, Background = Ink("#173635"), CornerRadius = new CornerRadius(7),
                    Padding = new Thickness(15, 12, 15, 12), Margin = new Thickness(0, 13, 0, 18)
                });
                var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
                var cancel = MakeButton("Cancel", false);
                cancel.Margin = new Thickness(0, 0, 9, 0);
                cancel.IsCancel = true;
                footer.Children.Add(cancel);
                accept.IsDefault = true;
                accept.Click += delegate {
                    byte[] proposal = Proposed();
                    if (proposal == null || Same(proposal, original)) return;
                    Result = (byte[])proposal.Clone();
                    DialogResult = true;
                };
                footer.Children.Add(accept);
                body.Children.Add(footer);

                Choice initial = Editable();
                if (initial == null) category.Items.Add(Keep);
                foreach (string item in new[] { Mouse, Keyboard, Media, Dpi, Profiles, Shift, Off })
                    category.Items.Add(item);
                if (factory != null) category.Items.Add(Default);
                category.SelectionChanged += ChangeGroup;
                action.SelectionChanged += Refresh;
                category.SelectedItem = initial == null ? Keep : initial.Group;
                Loaded += delegate { category.Focus(); };
            }

            private Choice Editable()
            {
                Choice selected = Lookup(original);
                // Right-side modifier flags are represented exactly in the description.
                // Do not silently convert them to left-side flags when opening the picker.
                if (selected != null && selected.Group == Keyboard && original[2] > 15) return null;
                return selected;
            }
            private void ChangeGroup(object sender, SelectionChangedEventArgs args)
            {
                updating = true;
                string group = category.SelectedItem as string;
                Choice initial = Editable();
                bool keys = group == Keyboard;
                action.Items.Clear();
                foreach (Choice c in Choices) if (c.Group == group) action.Items.Add(c);
                if (initial != null && initial.Group == group) action.SelectedItem = initial;
                else if (action.Items.Count > 0) action.SelectedIndex = 0;
                actionTitle.Text = keys ? "Key" : "Action";
                AutomationProperties.SetName(action, actionTitle.Text);
                actionGroup.Visibility = action.Items.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
                modifierGroup.Visibility = keys ? Visibility.Visible : Visibility.Collapsed;
                for (int i = 0; i < modifiers.Length; i++)
                    modifiers[i].IsChecked = keys && initial != null && initial.Group == Keyboard && (original[2] & (1 << i)) != 0;
                updating = false;
                Refresh(null, null);
            }
            private byte[] Proposed()
            {
                string group = category.SelectedItem as string;
                if (group == Default) return factory;
                if (group == Keep) return original;
                Choice item = action.SelectedItem as Choice;
                if (item == null) return null;
                if (item.Group != Keyboard) return item.Bytes;
                int flags = 0;
                for (int i = 0; i < modifiers.Length; i++)
                    if (modifiers[i].IsChecked == true) flags |= 1 << i;
                if (item.Bytes[3] == 0 && flags == 0) return null;
                return new byte[] { 0x80, 2, (byte)flags, item.Bytes[3] };
            }
            private void Refresh(object sender, RoutedEventArgs args)
            {
                if (updating) return;
                byte[] proposed = Proposed();
                string group = category.SelectedItem as string;
                accept.IsEnabled = proposed != null && !Same(proposed, original);
                preview.Text = proposed == null ? "Select at least one modifier" :
                    (Same(proposed, original) ? "Unchanged   " : "New assignment   ") + Describe(proposed);
                switch (group)
                {
                    case Keyboard: guidance.Text = "Choose a key and optional modifiers. Punctuation follows the US keyboard layout."; break;
                    case Profiles: guidance.Text = "Switch between enabled onboard profiles. This needs at least two enabled slots."; break;
                    case Dpi: guidance.Text = proposed != null && proposed[1] == 7 ?
                        "Hold to use the profile's shift DPI. Release to return to the previous speed." :
                        "Use the sensitivity levels saved in this profile."; break;
                    case Shift: guidance.Text = "Hold this button to use the second set of assignments on the other buttons."; break;
                    case Off: guidance.Text = "This input will send no action."; break;
                    case Default: guidance.Text = "Restore only this input to its factory assignment."; break;
                    case Keep: guidance.Text = "This assignment is preserved. Choose a different type only if you want to replace it."; break;
                    case Media: guidance.Text = "Volume and playback commands use the active media controls in Windows."; break;
                    default: guidance.Text = "Choose a click, navigation or wheel action."; break;
                }
            }
        }
    }
}
