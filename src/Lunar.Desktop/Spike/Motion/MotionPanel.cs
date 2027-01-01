using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

namespace Lunar.Desktop.Spike.Motion;

/// <summary>The owner's window: today's movement on the left, the new one on the right, started together (ADR-0034 §6).</summary>
internal sealed class MotionPanel : Window
{
    private readonly List<MotionIsland> _islands = [];
    private readonly CheckBox _notch = new() { Content = "Gaya Notch", Margin = new Thickness(0, 10, 0, 0) };
    private readonly CheckBox _slow = new() { Content = "Gerak lambat (5 kali)", Margin = new Thickness(0, 6, 0, 0) };
    private readonly CheckBox _reduced = new() { Content = "Kurangi gerakan", Margin = new Thickness(0, 6, 0, 0) };
    private readonly ComboBox _method = new() { ItemsSource = new[] { "A: pegas, cara gambar lama", "B: hanya garis luar yang bergerak", "C: seperti B, isi ikut membesar" }, SelectedIndex = 2, Margin = new Thickness(0, 4, 0, 0) };

    public MotionPanel(bool controls)
    {
        Title = "Prototipe gerakan Lunar";
        Width = 420;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.NoResize;
        if (!controls)
        {
            // While measuring the panel only keeps the application open and gives the display's scaling.
            WindowStyle = WindowStyle.ToolWindow;
            ShowInTaskbar = false;
            Left = 0;
            Content = new TextBlock { Text = "Sedang mengukur. Jangan gerakkan apa pun di atas layar.", Margin = new Thickness(16) };
            WindowStartupLocation = WindowStartupLocation.Manual;
            Loaded += (_, _) => Top = SystemParameters.WorkArea.Bottom - ActualHeight;
            return;
        }

        var button = new Button { Content = "Buka / tutup keduanya (spasi)", Padding = new Thickness(12, 8, 12, 8), IsDefault = true };
        button.Click += (_, _) => _islands.ForEach(i => i.Toggle());
        var stack = new StackPanel { Margin = new Thickness(16) };
        stack.Children.Add(new TextBlock { Text = "Di atas layar ada dua island. Kiri: gerakan sekarang. Kanan: gerakan baru.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
        stack.Children.Add(button);
        stack.Children.Add(new TextBlock { Text = "Cara menggambar gerakan baru", Margin = new Thickness(0, 14, 0, 0) });
        stack.Children.Add(_method);
        stack.Children.Add(_notch);
        stack.Children.Add(_slow);
        stack.Children.Add(_reduced);
        stack.Children.Add(new TextBlock { Text = "Tekan tombolnya lagi saat masih bergerak untuk melihat gerakan berbalik arah.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 0), Opacity = 0.7 });
        Content = stack;
        _method.SelectionChanged += (_, _) => Rebuild();
        foreach (var box in new[] { _notch, _slow, _reduced })
            box.Click += (_, _) => Rebuild();
        Loaded += (_, _) =>
        {
            Rebuild();
            button.Focus();
        };
        Closed += (_, _) => _islands.ForEach(i => i.Close());
    }

    private void Rebuild()
    {
        _islands.ForEach(i => i.Close());
        _islands.Clear();
        var notch = _notch.IsChecked == true;
        foreach (var method in new[] { MotionMethod.Today, (MotionMethod)(_method.SelectedIndex + 1) })
        {
            var island = new MotionIsland(method, notch, _reduced.IsChecked == true, 1) { Slowness = _slow.IsChecked == true ? 5 : 1 };
            var middle = SystemParameters.PrimaryScreenWidth * (_islands.Count == 0 ? 0.26 : 0.74);
            island.Left = middle - (island.Width / 2);
            island.Top = notch ? 0 : 8;
            island.Show();
            _islands.Add(island);
        }

        Activate();
    }
}
