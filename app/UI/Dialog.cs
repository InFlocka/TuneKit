// Всплывающие окна в стиле TuneKit (вместо серых окон Windows): тёмная карточка, акцентная кнопка,
// Enter — главное действие, Esc — отмена, окно можно двигать за заголовок.
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace TuneKit
{
    public static class Dialog
    {
        static SolidColorBrush B(string c) { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(c)); }

        /// <summary>Вопрос «Да / Нет». warn — жёлтый значок (опасное действие).</summary>
        public static bool Ask(Window owner, string text, string title = "TuneKit", bool warn = false)
        {
            return Show(owner, title, Body(text), Loc.T("Да"), Loc.T("Нет"), warn ? "warn" : "ask") == true;
        }

        /// <summary>Сообщение с одной кнопкой «Понятно».</summary>
        public static void Info(Window owner, string text, string title = "TuneKit")
        {
            Show(owner, title, Body(text), Loc.T("Понятно"), null, "info");
        }

        static UIElement Body(string text)
        {
            // первая строка-абзац — главное, остальное — пояснение помельче
            string t = (text ?? "").Replace("\r", "");
            int k = t.IndexOf("\n\n", StringComparison.Ordinal);
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = k > 0 ? t.Substring(0, k) : t, TextWrapping = TextWrapping.Wrap, FontSize = 14, Foreground = B("#E7EDF3"), LineHeight = 20 });
            if (k > 0) sp.Children.Add(new TextBlock { Text = t.Substring(k + 2).Trim(), TextWrapping = TextWrapping.Wrap, FontSize = 12.5, Foreground = B("#8FA0AE"), Margin = new Thickness(0, 8, 0, 0), LineHeight = 18 });
            return sp;
        }

        /// <summary>Окно с произвольным содержимым. Возвращает true — главная кнопка, false — вторая, null — закрыто.</summary>
        public static bool? Show(Window owner, string title, UIElement content, string ok, string cancel, string kind = "info", double width = 460)
        {
            var w = new Window
            {
                WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.Height, Width = width,
                Background = Brushes.Transparent, AllowsTransparency = true, ShowInTaskbar = false, Title = title,
                FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"), FontSize = 13, Foreground = B("#E7EDF3"),
                WindowStartupLocation = owner != null && owner.IsLoaded ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen
            };
            if (owner != null && owner.IsLoaded) { w.Owner = owner; try { w.Resources.MergedDictionaries.Add(owner.Resources); } catch { } }
            bool? result = null;

            var card = new Border
            {
                Background = B("#10161D"), BorderBrush = B("#243140"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Margin = new Thickness(16),
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 6, Opacity = 0.55, Color = Colors.Black }
            };
            var root = new DockPanel();
            // заголовок со значком
            var head = new DockPanel { Margin = new Thickness(20, 16, 14, 0), Background = Brushes.Transparent };
            string ic = kind == "warn" ? "" : kind == "ask" ? "" : "";
            string icc = kind == "warn" ? "#FBBF24" : "#2DD4BF";
            var icon = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(9), Background = B(kind == "warn" ? "#33270F" : "#0F2A2A"), Margin = new Thickness(0, 0, 12, 0),
                Child = new TextBlock { Text = ic, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 15, Foreground = B(icc), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            DockPanel.SetDock(icon, Dock.Left); head.Children.Add(icon);
            var close = new Button { Content = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 10, Padding = new Thickness(8, 6, 8, 6), Background = Brushes.Transparent, BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Top, Cursor = Cursors.Hand, IsCancel = cancel == null };
            close.Click += (s, e) => w.Close();
            DockPanel.SetDock(close, Dock.Right); head.Children.Add(close);
            head.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold, FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"), VerticalAlignment = VerticalAlignment.Center });
            head.MouseLeftButtonDown += (s, e) => { try { w.DragMove(); } catch { } };
            DockPanel.SetDock(head, Dock.Top); root.Children.Add(head);
            // кнопки
            var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(20, 4, 20, 18) };
            if (cancel != null)
            {
                var no = new Button { Content = cancel, MinWidth = 96, Margin = new Thickness(0, 0, 8, 0), IsCancel = true };
                no.Click += (s, e) => { result = false; w.Close(); };
                bar.Children.Add(no);
            }
            var yes = new Button { Content = ok, MinWidth = 96, IsDefault = true };
            try { yes.Style = (Style)w.FindResource("Primary"); } catch { }
            yes.Click += (s, e) => { result = true; w.Close(); };
            bar.Children.Add(yes);
            DockPanel.SetDock(bar, Dock.Bottom); root.Children.Add(bar);
            // содержимое
            var body = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 520, Margin = new Thickness(62, 10, 24, 16) };
            root.Children.Add(body);
            card.Child = root;
            w.Content = card;
            w.Loaded += (s, e) => { if (Anim.On) Anim.Rise(card, 0, 10, 200); yes.Focus(); };
            w.ShowDialog();
            return result;
        }
    }
}
