// Плавные анимации интерфейса TuneKit.
// Правила: анимация только в ответ на действие (смена вкладки, наведение, новые данные) — никаких
// бесконечных эффектов, чтобы окно не грузило ПК во время замеров. Если в Windows выключены
// анимации (Параметры → Специальные возможности → Эффекты анимации) — TuneKit их тоже не показывает.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace TuneKit
{
    public static class Anim
    {
        static readonly bool Sys = SystemParameters.ClientAreaAnimation && (RenderCapability.Tier >> 16) >= 1;
        /// <summary>Выключатель в «Настройках» (по умолчанию включено).</summary>
        public static bool Enabled = true;
        public static bool On { get { return Enabled && Sys; } }
        static readonly IEasingFunction Out = new CubicEase { EasingMode = EasingMode.EaseOut };

        static Duration D(double ms) { return new Duration(TimeSpan.FromMilliseconds(ms)); }

        /// <summary>Появление: прозрачность 0→1 и подъём на dy пикселей.</summary>
        public static void Rise(UIElement e, double delayMs = 0, double dy = 14, double ms = 320)
        {
            if (!On || e == null) return;
            var tt = e.RenderTransform as TranslateTransform;
            if (tt == null || tt.IsFrozen)
            {
                if (e.RenderTransform == null || e.RenderTransform == Transform.Identity) { tt = new TranslateTransform(); e.RenderTransform = tt; }
                else tt = null;   // у элемента своё преобразование — только проявление
            }
            var begin = TimeSpan.FromMilliseconds(delayMs);
            var fade = new DoubleAnimation(0, 1, D(ms)) { BeginTime = begin, EasingFunction = Out };
            fade.Completed += (s, a) => Settle(e);
            e.Opacity = 0;
            e.BeginAnimation(UIElement.OpacityProperty, fade);
            if (tt != null) tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(dy, 0, D(ms)) { BeginTime = begin, EasingFunction = Out });
        }

        /// <summary>Карточки внутри элемента появляются по очереди.</summary>
        public static void Stagger(DependencyObject root, int max = 14, double step = 45)
        {
            if (!On || root == null) return;
            var cards = new List<FrameworkElement>();
            Collect(root, cards, 0);
            int i = 0;
            var moved = new List<FrameworkElement>();
            foreach (var c in cards)
            {
                Hover(c as Border);
                if (i < max && c.IsVisible) { Rise(c, i * step, 12, 300); moved.Add(c); }
                i++;
            }
            // страховка: что бы ни случилось с анимацией (свёрнутое окно, перестройка вкладки), через секунду
            // всё гарантированно видно и стоит на месте — без «пропавших» кнопок
            if (moved.Count > 0) Finish(moved, i * step + 600);
        }

        /// <summary>Снимает анимации и ставит итоговое состояние: полностью видно, без сдвига.</summary>
        public static void Finish(IEnumerable<FrameworkElement> list, double afterMs)
        {
            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(afterMs) };
            t.Tick += (s, a) =>
            {
                t.Stop();
                foreach (var e in list) Settle(e);
            };
            t.Start();
        }

        public static void Settle(UIElement e)
        {
            if (e == null) return;
            e.BeginAnimation(UIElement.OpacityProperty, null); e.Opacity = 1;
            var tt = e.RenderTransform as TranslateTransform;
            if (tt != null && !tt.IsFrozen) { tt.BeginAnimation(TranslateTransform.YProperty, null); tt.Y = 0; }
        }

        static bool IsCard(DependencyObject d)
        {
            var b = d as Border;
            if (b != null) return b.CornerRadius.TopLeft >= 10 && b.BorderThickness.Left > 0 && b.Background != null;
            return d is GroupBox;
        }

        static void Collect(DependencyObject d, List<FrameworkElement> list, int depth)
        {
            if (depth > 40) return;
            int n = VisualTreeHelper.GetChildrenCount(d);
            for (int k = 0; k < n; k++)
            {
                var c = VisualTreeHelper.GetChild(d, k);
                if (IsCard(c)) { list.Add((FrameworkElement)c); continue; }   // вложенные карточки едут вместе с родителем
                Collect(c, list, depth + 1);
            }
        }

        static readonly ConditionalWeakTable<Border, object> hooked = new ConditionalWeakTable<Border, object>();
        static readonly Color Accent = (Color)ColorConverter.ConvertFromString("#2DD4BF");

        /// <summary>Рамка карточки мягко подсвечивается акцентом при наведении.</summary>
        public static void Hover(Border b)
        {
            if (!On || b == null) return;
            object x; if (hooked.TryGetValue(b, out x)) return;
            hooked.Add(b, null);
            var sb = b.BorderBrush as SolidColorBrush; if (sb == null) return;
            Color baseC = sb.Color;
            var hoverC = Color.FromArgb(255, (byte)(baseC.R + (Accent.R - baseC.R) * 0.45), (byte)(baseC.G + (Accent.G - baseC.G) * 0.45), (byte)(baseC.B + (Accent.B - baseC.B) * 0.45));
            var brush = new SolidColorBrush(baseC); b.BorderBrush = brush;
            b.MouseEnter += (s, e) => brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(hoverC, D(180)) { EasingFunction = Out });
            b.MouseLeave += (s, e) => brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(baseC, D(320)) { EasingFunction = Out });
        }


        // ---------- плавные «стрелки» датчиков: значение догоняет цель, пока не догонит ----------
        public interface ITween { bool Step(double k); }
        static readonly List<ITween> tweens = new List<ITween>();
        static bool hookedRender; static TimeSpan lastT;

        public static void Track(ITween t)
        {
            if (!tweens.Contains(t)) tweens.Add(t);
            if (!hookedRender) { hookedRender = true; lastT = TimeSpan.Zero; CompositionTarget.Rendering += OnFrame; }
        }

        static void OnFrame(object s, EventArgs e)
        {
            var now = ((RenderingEventArgs)e).RenderingTime;
            double dt = lastT == TimeSpan.Zero ? 1.0 / 60 : Math.Min(0.1, (now - lastT).TotalSeconds);
            if (now == lastT) return;
            lastT = now;
            double k = 1 - Math.Exp(-dt / 0.08);
            for (int i = tweens.Count - 1; i >= 0; i--) if (!tweens[i].Step(k)) tweens.RemoveAt(i);
            if (tweens.Count == 0) { CompositionTarget.Rendering -= OnFrame; hookedRender = false; }   // всё догнало — кадры не рисуем
        }
    }
}
