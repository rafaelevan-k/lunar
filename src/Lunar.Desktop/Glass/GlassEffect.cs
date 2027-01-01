using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Media3D;

namespace Lunar.Desktop.Glass;

/// <summary>
/// The shader of a pane of glass (<c>glass.hlsl</c>, ADR-0049): bends what is behind near the edge, tints it and adds a light rim. The compiled shader
/// (<c>glass.ps</c>, made with <c>scripts/compile-shader.ps1</c>) is part of the program.
/// </summary>
internal sealed class GlassEffect : ShaderEffect
{
    public static readonly DependencyProperty BehindProperty = RegisterPixelShaderSamplerProperty(nameof(Behind), typeof(GlassEffect), 0);

    public static readonly DependencyProperty ShapeProperty = Constant(nameof(Shape), 0);

    public static readonly DependencyProperty LookProperty = Constant(nameof(Look), 1);

    public static readonly DependencyProperty TintProperty = Constant(nameof(Tint), 2);

    private static readonly PixelShader Shader = Load();

    public GlassEffect()
    {
        PixelShader = Shader;
        UpdateShaderValue(BehindProperty);
        UpdateShaderValue(ShapeProperty);
        UpdateShaderValue(LookProperty);
        UpdateShaderValue(TintProperty);
    }

    /// <summary>What is behind the pane, already soft.</summary>
    public Brush Behind { get => (Brush)GetValue(BehindProperty); set => SetValue(BehindProperty, value); }

    /// <summary>Width, height, radius of the corners and width of the bent edge.</summary>
    public Point4D Shape { get => (Point4D)GetValue(ShapeProperty); set => SetValue(ShapeProperty, value); }

    /// <summary>How far the edge bends, strength of the rim, size of one pixel, nothing.</summary>
    public Point4D Look { get => (Point4D)GetValue(LookProperty); set => SetValue(LookProperty, value); }

    /// <summary>Red, green and blue, and how solid they are.</summary>
    public Point4D Tint { get => (Point4D)GetValue(TintProperty); set => SetValue(TintProperty, value); }

    private static DependencyProperty Constant(string name, int register) =>
        DependencyProperty.Register(name, typeof(Point4D), typeof(GlassEffect), new UIPropertyMetadata(default(Point4D), PixelShaderConstantCallback(register)));

    private static PixelShader Load()
    {
        var shader = new PixelShader();
        using var stream = typeof(GlassEffect).Assembly.GetManifestResourceStream("Lunar.Desktop.Glass.glass.ps") ?? throw new InvalidOperationException("The glass shader is missing.");
        shader.SetStreamSource(stream);
        shader.Freeze();
        return shader;
    }
}
