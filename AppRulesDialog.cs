using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace G604 {
internal static class AppRulesDialog {
    internal static SwitchOptions Edit(Window owner, SwitchOptions source, ImageData image) {
        SwitchOptions result = null;
        Create(owner, source, image, value => result = value).ShowDialog();
        return result;
    }

    internal static Window Create(Window owner, SwitchOptions source, ImageData image, Action<SwitchOptions> apply) {
        Theme.Install();
        return new Form(owner, source, image, apply).Window;
    }

    sealed class Rule {
        internal TextBox App;
        internal ComboBox Slot;
    }

    sealed class Form {
        internal readonly Window Window;
        readonly SwitchOptions original;
        readonly ImageData image;
        readonly Action<SwitchOptions> apply;
        readonly CheckBox enabled, startup, hidden;
        readonly ComboBox fallback;
        readonly StackPanel options = new StackPanel();
        readonly StackPanel rows = new StackPanel();
        readonly List<Rule> rules = new List<Rule>();

        static Brush Ink(string color) { return (Brush)new BrushConverter().ConvertFrom(color); }
        static TextBlock Text(string value, double size = 13, bool bold = false) {
            return new TextBlock {
                Text = value, FontSize = size, TextWrapping = TextWrapping.Wrap,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = Ink(bold ? "#EFF4F8" : "#A5B3C2"), VerticalAlignment = VerticalAlignment.Center
            };
        }
        static Border Card(UIElement content) {
            return new Border {
                Child = content, Background = Ink("#191F27"), BorderBrush = Ink("#303B48"),
                CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1),
                Padding = new Thickness(16,14,16,14), Margin = new Thickness(0,0,0,12)
            };
        }
        static CheckBox Check(string caption, bool value) {
            return new CheckBox { Content = caption, IsChecked = value, VerticalAlignment = VerticalAlignment.Center };
        }
        static void OnRight(DockPanel panel, FrameworkElement item) {
            item.Margin = new Thickness(8,0,0,0);
            DockPanel.SetDock(item,Dock.Right);
            panel.Children.Add(item);
        }
        internal Form(Window owner, SwitchOptions source, ImageData image, Action<SwitchOptions> apply) {
            this.image = image;
            this.apply = apply;
            original = source.Copy();
            double width = Math.Min(748, SystemParameters.WorkArea.Width - 12);
            double height = Math.Min(546, SystemParameters.WorkArea.Height - 12);
            Window = new Window {
                Title = "App switching", Width = width, Height = height,
                MinWidth = Math.Min(650, width), MinHeight = Math.Min(385, height),
                WindowStartupLocation = owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
                ShowInTaskbar = owner == null, Background = Ink("#101419"), Foreground = Ink("#EFF4F8"),
                FontFamily = new FontFamily("Segoe UI"), FontSize = 14, UseLayoutRounding = true
            };
            if (owner != null) Window.Owner = owner;
            Theme.Chrome(Window);
            var layout = new DockPanel();
            Window.Content = layout;
            var footer = new StackPanel {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(22,10,22,18)
            };
            var save = new Button {
                Content = "Apply", MinWidth = 96, Style = (Style)Application.Current.FindResource("MainButton")
            };
            save.Click += (s,e) => Accept();
            footer.Children.Add(new Button { Content = "Cancel", MinWidth = 92, Margin = new Thickness(0,0,8,0), IsCancel = true });
            footer.Children.Add(save);
            DockPanel.SetDock(footer,Dock.Bottom);
            layout.Children.Add(footer);
            var body = new StackPanel { Margin = new Thickness(22,18,22,0) };
            layout.Children.Add(new ScrollViewer {
                Content = body, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            });
            var settings = new StackPanel();
            body.Children.Add(Card(settings));
            enabled = Check("Switch onboard slots when I change apps", original.Enabled);
            enabled.FontSize = 17;
            enabled.FontWeight = FontWeights.SemiBold;
            settings.Children.Add(enabled);
            var startupOptions = new WrapPanel { Margin = new Thickness(0,14,0,0) };
            startup = Check("Start in the tray at sign-in", original.Startup);
            startup.Margin = new Thickness(0,0,26,0);
            hidden = Check("Hide the tray icon", original.HideIcon);
            startupOptions.Children.Add(startup);
            startupOptions.Children.Add(hidden);
            settings.Children.Add(startupOptions);

            body.Children.Add(options);
            var unmatched = new DockPanel();
            fallback = Slots("Default slot for other apps", original.DefaultSlot);
            OnRight(unmatched, fallback);
            unmatched.Children.Add(Text("Default slot for all other apps",15,true));
            options.Children.Add(Card(unmatched));

            var apps = new StackPanel();
            options.Children.Add(Card(apps));
            var header = new DockPanel();
            var add = new Button { Content = "+ Add app" };
            add.Click += (s,e) => {
                var empty = rules.Find(r => String.IsNullOrWhiteSpace(r.App.Text));
                if (empty == null) AddRule("",fallback.SelectedIndex + 1,true);
                else { empty.App.Focus(); empty.App.BringIntoView(); }
            };
            OnRight(header, add);
            header.Children.Add(Text("App rules",16,true));
            apps.Children.Add(header);
            add.ToolTip = "Type a filename to match any copy or browse for an exact path.";
            apps.Children.Add(rows);
            foreach (var pair in original.Rules) AddRule(pair.Key,pair.Value,false);
            if (rules.Count == 0) AddRule("",original.DefaultSlot,false);
            enabled.Click += (s,e) => UpdateState();
            startup.Click += (s,e) => UpdateState();
            UpdateState();
        }

        void UpdateState() {
            bool on = enabled.IsChecked == true;
            options.IsEnabled = on && image != null;
            hidden.IsEnabled = on || startup.IsChecked == true;
            options.Opacity = options.IsEnabled ? 1 : 0.64;
            hidden.Opacity = hidden.IsEnabled ? 1 : 0.64;
        }

        ComboBox Slots(string label, int selected) {
            var combo = new ComboBox { Width = 202, Height = 35 };
            AutomationProperties.SetName(combo,label);
            for (int n = 1; n <= 5; n++) {
                bool available = image != null && image.Enabled(n);
                string caption = "Slot " + n;
                if (image != null) caption += available ? "  ·  " + image.Label(n) : "  ·  Disabled";
                combo.Items.Add(new ComboBoxItem { Content = caption, ToolTip = caption, IsEnabled = available });
            }
            combo.SelectedIndex = selected >= 1 && selected <= 5 ? selected - 1 : -1;
            combo.SelectionChanged += (s,e) => {
                var item = combo.SelectedItem as ComboBoxItem;
                combo.ToolTip = item == null ? null : item.Content;
            };
            if (combo.SelectedItem != null) combo.ToolTip = ((ComboBoxItem)combo.SelectedItem).Content;
            return combo;
        }

        void AddRule(string key, int number, bool focus) {
            var rule = new Rule {
                App = new TextBox { Text = key, FontSize = 14, Height = 35 },
                Slot = Slots("Onboard slot",number)
            };
            var line = new Grid { Margin = new Thickness(0,8,0,0) };
            var remove = new Button { Content = "Remove", Padding = new Thickness(10,5,10,5) };
            var browse = new Button { Content = "Browse…", Padding = new Thickness(10,5,10,5) };
            var input = new Grid();
            var sample = Text("chrome.exe",14);
            sample.Margin = new Thickness(11,0,8,0);
            sample.IsHitTestVisible = false;
            input.Children.Add(rule.App);
            input.Children.Add(sample);
            Action label = () => {
                string app = rule.App.Text.Trim();
                sample.Visibility = app.Length == 0 ? Visibility.Visible : Visibility.Hidden;
                rule.App.ToolTip = app.Length == 0 ? null : app;
                AutomationProperties.SetName(rule.App,"Application filename or path");
                AutomationProperties.SetName(rule.Slot,app.Length == 0 ? "Onboard slot" : "Slot for " + app);
                AutomationProperties.SetName(remove,app.Length == 0 ? "Remove empty rule" : "Remove " + app);
            };
            rule.App.TextChanged += (s,e) => label();
            label();
            rule.App.CaretIndex = key.Length;
            browse.Click += (s,e) => {
                var picker = new OpenFileDialog {
                    Title = "Choose an application", Filter = "Applications (*.exe)|*.exe",
                    CheckFileExists = true, Multiselect = false
                };
                if (picker.ShowDialog(Window) == true) {
                    rule.App.Text = picker.FileName;
                    rule.App.CaretIndex = rule.App.Text.Length;
                }
            };
            remove.Click += (s,e) => { rows.Children.Remove(line); rules.Remove(rule); };
            foreach (var field in new FrameworkElement[] {input,browse,rule.Slot,remove}) {
                Grid.SetColumn(field,line.ColumnDefinitions.Count);
                line.ColumnDefinitions.Add(new ColumnDefinition {
                    Width = field == input ? new GridLength(1,GridUnitType.Star) : GridLength.Auto
                });
                if (field != input) field.Margin = new Thickness(8,0,0,0);
                line.Children.Add(field);
            }
            rows.Children.Add(line);
            rules.Add(rule);
            if (focus) {
                line.UpdateLayout();
                rule.App.Focus();
                rule.App.BringIntoView();
            }
        }

        void Problem(FrameworkElement control, string message) {
            Theme.Notice(Window,"Check app switching",message);
            control.Focus();
            control.BringIntoView();
        }

        bool ValidSlot(ComboBox combo) {
            int n = combo.SelectedIndex + 1;
            if (n >= 1 && n <= 5 && image.Enabled(n)) return true;
            Problem(combo,"Choose an enabled slot. To make another slot available, enable it in the editor and save it to the mouse first.");
            return false;
        }

        void Accept() {
            // Turning switching off never depends on a connected mouse or valid old rules.
            var value = original.Copy();
            value.Enabled = enabled.IsChecked == true;
            value.Startup = startup.IsChecked == true;
            value.HideIcon = (value.Enabled || value.Startup) && hidden.IsChecked == true;
            if (value.Enabled) {
                if (image == null) {
                    Problem(enabled,"Connect your G604 and refresh the editor before enabling switching.");
                    return;
                }
                if (!ValidSlot(fallback)) return;
                value.DefaultSlot = fallback.SelectedIndex + 1;
                value.Rules.Clear();
                if (rules.Count == 0) {
                    AddRule("",value.DefaultSlot,true);
                    Problem(rules[0].App,"Add at least one app to enable switching.");
                    return;
                }
                foreach (var rule in rules) {
                    if (String.IsNullOrWhiteSpace(rule.App.Text)) {
                        Problem(rule.App,"Type an application filename like chrome.exe or browse to its executable.");
                        return;
                    }
                    string key;
                    try { key = SwitchOptions.Normalize(rule.App.Text); }
                    catch (Exception ex) { Problem(rule.App,ex.Message); return; }
                    if (value.Rules.ContainsKey(key)) {
                        Problem(rule.App,"This app already has a rule. Choose a different app or remove the duplicate.");
                        return;
                    }
                    if (!ValidSlot(rule.Slot)) return;
                    value.Rules.Add(key,rule.Slot.SelectedIndex + 1);
                }
            }
            apply(value);
            Window.Close();
        }
    }
}
}
