using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Media3D;

namespace Lunar.Desktop.Spike.DockLook;

internal sealed class GlassEffect : ShaderEffect
{
    public static readonly DependencyProperty BehindProperty = RegisterPixelShaderSamplerProperty("Behind", typeof(GlassEffect), 0);
    public static readonly DependencyProperty ShapeProperty = DependencyProperty.Register(nameof(Shape), typeof(Point4D), typeof(GlassEffect), new UIPropertyMetadata(new Point4D(100, 100, 20, 16), PixelShaderConstantCallback(0)));
    public static readonly DependencyProperty LookProperty = DependencyProperty.Register(nameof(Look), typeof(Point4D), typeof(GlassEffect), new UIPropertyMetadata(new Point4D(18, 0.5, 1, 0), PixelShaderConstantCallback(1)));
    public static readonly DependencyProperty TintProperty = DependencyProperty.Register(nameof(Tint), typeof(Point4D), typeof(GlassEffect), new UIPropertyMetadata(new Point4D(0, 0, 0, 0.3), PixelShaderConstantCallback(2)));

    private static readonly PixelShader Glass = Load();

    public GlassEffect()
    {
        PixelShader = Glass;
        UpdateShaderValue(BehindProperty);
        UpdateShaderValue(ShapeProperty);
        UpdateShaderValue(LookProperty);
        UpdateShaderValue(TintProperty);
    }

    public Brush Behind { get => (Brush)GetValue(BehindProperty); set => SetValue(BehindProperty, value); }

    public Point4D Shape { get => (Point4D)GetValue(ShapeProperty); set => SetValue(ShapeProperty, value); }

    public Point4D Look { get => (Point4D)GetValue(LookProperty); set => SetValue(LookProperty, value); }

    public Point4D Tint { get => (Point4D)GetValue(TintProperty); set => SetValue(TintProperty, value); }

    private static PixelShader Load()
    {
        var shader = new PixelShader();
        using var stream = typeof(GlassEffect).Assembly.GetManifestResourceStream("glass.ps") ?? throw new InvalidOperationException("no shader");
        shader.SetStreamSource(stream);
        shader.Freeze();
        return shader;
    }
}
