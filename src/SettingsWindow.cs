using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Suiji
{
    internal sealed class SettingsWindow : Window
    {
        public Action<string, string, string, bool, bool> Apply;
        public SettingsWindow(Window owner, Preferences prefs)
        {
            Owner = owner; Title = "随记 · 设置"; Width = 440; Height = 570; ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false; Topmost = true;
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            FontFamily = new FontFamily("Microsoft YaHei UI"); Resources = owner.Resources;
            var card = new Border { Margin = new Thickness(18), CornerRadius = new CornerRadius(14), Background = Brush("#FAFBF7"), BorderBrush = Brush("#E5E6E0"), BorderThickness = new Thickness(1),
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 22, ShadowDepth = 4, Opacity = 0.16 } }; Content = card;
            var layout = new Grid(); layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(40) }); layout.RowDefinitions.Add(new RowDefinition()); card.Child = layout;
            var header = new Grid { Background = Brushes.Transparent, Margin = new Thickness(18, 0, 18, 0) }; layout.Children.Add(header);
            header.Children.Add(new TextBlock { Text = "随记设置", Foreground = Brush("#8A9381"), FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false });
            var closeDot = new Button { Width = 13, Height = 13, Padding = new Thickness(0), Background = Brush("#FF6058"), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, ToolTip = "关闭设置" };
            header.Children.Add(closeDot); closeDot.Click += delegate { Close(); };
            header.MouseLeftButtonDown += delegate(object sender, System.Windows.Input.MouseButtonEventArgs e) { if (e.Source == header && e.ButtonState == System.Windows.Input.MouseButtonState.Pressed) DragMove(); };
            var stack = new StackPanel { Margin = new Thickness(26, 8, 26, 20) }; Grid.SetRow(stack, 1); layout.Children.Add(stack);
            stack.Children.Add(new TextBlock { Text = "让记录更顺手", FontSize = 20, Foreground = Brush("#3D4B34"), Margin = new Thickness(0, 0, 0, 18) });
            TextBox show = Field(stack, "全局唤起 / 保存并收起", prefs.ShowShortcut);
            TextBox close = Field(stack, "关闭浮窗并保存（仅浮窗内生效）", prefs.CloseShortcut);
            TextBox capture = Field(stack, "区域截图（仅浮窗内生效）", prefs.CaptureShortcut);
            stack.Children.Add(new Border { Height = 1, Background = Brush("#E5E9DE"), Margin = new Thickness(0, 6, 0, 14) });
            CheckBox autostart = Toggle(stack, "开机自启", "登录 Windows 后自动运行随记", prefs.StartAtLogin, "StartAtLogin");
            CheckBox silent = Toggle(stack, "静默启动", "启动时仅显示托盘图标，用快捷键呼出", prefs.SilentStartup, "SilentStartup");
            var error = new TextBlock { FontSize = 11, Foreground = Brush("#B35E50"), TextWrapping = TextWrapping.Wrap, MinHeight = 34, Margin = new Thickness(0, 8, 0, 4) }; stack.Children.Add(error);
            var save = new Button { Content = "保存设置", HorizontalAlignment = HorizontalAlignment.Right, Padding = new Thickness(18, 7, 18, 7), Background = Brush("#3D4B34"), Foreground = Brushes.White };
            stack.Children.Add(save);
            save.Click += delegate
            {
                try { Apply(show.Text.Trim(), close.Text.Trim(), capture.Text.Trim(), autostart.IsChecked == true, silent.IsChecked == true); DialogResult = true; }
                catch (Exception exception) { error.Text = exception.Message; }
            };
        }
        private static SolidColorBrush Brush(string color) { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)); }
        private static CheckBox Toggle(StackPanel parent, string label, string description, bool enabled, string name)
        {
            var row = new StackPanel { Margin = new Thickness(0, 0, 0, 12) }; parent.Children.Add(row);
            var toggle = new CheckBox { Name = name, Content = label, IsChecked = enabled, FontSize = 12, Foreground = Brush("#48563E"), VerticalContentAlignment = VerticalAlignment.Center };
            System.Windows.Automation.AutomationProperties.SetName(toggle, label);
            row.Children.Add(toggle);
            row.Children.Add(new TextBlock { Text = description, FontSize = 10, Foreground = Brush("#97A08C"), Margin = new Thickness(20, 4, 0, 0) });
            return toggle;
        }
        private static TextBox Field(StackPanel parent, string label, string value)
        {
            parent.Children.Add(new TextBlock { Text = label, Foreground = Brush("#7C8873"), FontSize = 11, Margin = new Thickness(0, 0, 0, 5) });
            var field = new TextBox { Text = value, FontSize = 13, Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 0, 0, 10), BorderBrush = Brush("#DDE3D5"), Background = Brushes.White };
            parent.Children.Add(field); return field;
        }
    }
}
