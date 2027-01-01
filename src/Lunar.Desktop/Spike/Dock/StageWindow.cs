using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace Lunar.Desktop.Spike.DockLook;

/// <summary>A made-up background for the pictures: soft colours with a few lines of text, light or dark, still or moving.</summary>
internal sealed class StageWindow : Window
{
    public StageWindow(bool light, bool moving)
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        var area = SystemParameters.WorkArea;
        Width = 980;
        Height = 190;
        Left = area.Left + ((area.Width - Width) / 2);
        Top = area.Bottom - Height;
        var canvas = new Canvas { ClipToBounds = true, Background = new LinearGradientBrush(light ? Color.FromRgb(255, 250, 240) : Color.FromRgb(8, 12, 30), light ? Color.FromRgb(200, 230, 255) : Color.FromRgb(40, 10, 50), 20) };
        string[] colours = light ? ["#FFD1E8", "#FFFFFF", "#B8F2D8", "#FFE08A", "#BFD7FF"] : ["#2563EB", "#7C3AED", "#0F766E", "#B91C1C", "#1E293B"];
        for (var i = 0; i < 10; i++)
        {
            var ball = new Ellipse { Width = 90 + (i * 13 % 70), Height = 90 + (i * 13 % 70), Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colours[i % 5])) };
            Canvas.SetLeft(ball, i * 105);
            Canvas.SetTop(ball, 40 + (i * 37 % 60));
            canvas.Children.Add(ball);
            if (moving)
                ball.BeginAnimation(Canvas.LeftProperty, new DoubleAnimation(i * 105, (i * 105) + 160, TimeSpan.FromSeconds(1.5)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
        }

        for (var i = 0; i < 7; i++)
        {
            var text = new TextBlock { Text = "The quick brown fox jumps over the lazy dog 0123456789 — the quick brown fox jumps over the lazy dog", FontSize = 17, Foreground = light ? Brushes.Black : Brushes.White };
            Canvas.SetLeft(text, 20 + (i * 9));
            Canvas.SetTop(text, 6 + (i * 26));
            canvas.Children.Add(text);
        }

        Content = canvas;
    }
}
