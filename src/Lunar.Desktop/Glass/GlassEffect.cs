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

    public static readonly DependencyProperty PlaceProperty = Constant(nameof(Place), 3);

    public static readonly DependencyProperty SourceProperty = Constant(nameof(Source), 4);

    public static readonly DependencyProperty DimProperty = Constant(nameof(Dim), 5);

    private const double Bezel = 16;

    public GlassEffect()
    {
        PixelShader = Load(); // its own: a shared one would hold every pane that ever was, and its window with it
        UpdateShaderValue(BehindProperty);
        UpdateShaderValue(ShapeProperty);
        UpdateShaderValue(LookProperty);
        UpdateShaderValue(TintProperty);
        UpdateShaderValue(PlaceProperty);
        UpdateShaderValue(SourceProperty);
        UpdateShaderValue(DimProperty);
    }

    /// <summary>What is behind the pane, already soft.</summary>
    public Brush Behind { get => (Brush)GetValue(BehindProperty); set => SetValue(BehindProperty, value); }

    /// <summary>Width, height, radius of the corners and width of the bent edge.</summary>
    public Point4D Shape { get => (Point4D)GetValue(ShapeProperty); set => SetValue(ShapeProperty, value); }

    /// <summary>How far the edge bends, strength of the rim, size of one pixel, nothing.</summary>
    public Point4D Look { get => (Point4D)GetValue(LookProperty); set => SetValue(LookProperty, value); }

    /// <summary>Red, green and blue, and how solid they are.</summary>
    public Point4D Tint { get => (Point4D)GetValue(TintProperty); set => SetValue(TintProperty, value); }

    /// <summary>Size of the element the pane is drawn in, and where the middle of the pane is in it. Only this and <see cref="Shape"/> change while it moves.</summary>
    public Point4D Place { get => (Point4D)GetValue(PlaceProperty); set => SetValue(PlaceProperty, value); }

    /// <summary>Which part of <see cref="Behind"/> is behind the element: its size, then its start, as parts of the picture.</summary>
    public Point4D Source { get => (Point4D)GetValue(SourceProperty); set => SetValue(SourceProperty, value); }

    /// <summary>How bright the pane may be where text is, and the slope and the start of the change from the edge.</summary>
    public Point4D Dim { get => (Point4D)GetValue(DimProperty); set => SetValue(DimProperty, value); }

    /// <summary>Where the element is over the part of the window that the picture shows. Outside of it the last pixel of the picture goes on.</summary>
    internal void Aim(Rect element, Rect picture)
    {
        var source = new Point4D(element.Width / picture.Width, element.Height / picture.Height, (element.X - picture.X) / picture.Width, (element.Y - picture.Y) / picture.Height);
        if (Source != source)
            Source = source;
    }

    /// <summary>The colour and the light of a pane.</summary>
    /// <param name="brightest">How bright it may be where text is, see <see cref="GlassLook.Brightest"/>; 0 when a plate is below the text.</param>
    internal void Paint(Color ground, int transparency, double pixel, double brightest = 0)
    {
        var light = (0.2126 * ground.R) + (0.7152 * ground.G) + (0.0722 * ground.B) > 127;
        Look = new Point4D(18, light ? 0.5 : 0.35, pixel, 0);
        Tint = new Point4D(ground.R / 255d, ground.G / 255d, ground.B / 255d, GlassLook.Tint(transparency));
        Dim = brightest > 0 ? new Point4D(brightest, 1 / 4d, -1 / 4d, 0) : default; // from 1 to 5 away from the edge
    }

    /// <summary>A pane that is as large as its element.</summary>
    internal void Fill(double width, double height, double radius) => Put(width, height, width / 2, height / 2, width, height, radius);

    /// <summary>A pane with its middle at a point of an element that is larger.</summary>
    internal void Put(double elementWidth, double elementHeight, double x, double y, double width, double height, double radius)
    {
        Shape = new Point4D(Math.Max(1, width), Math.Max(1, height), radius, Math.Min(Bezel, Math.Max(1, height / 2)));
        Place = new Point4D(Math.Max(1, elementWidth), Math.Max(1, elementHeight), x, y);
    }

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
