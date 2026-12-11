using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Media3D;
using MediaBrush = System.Windows.Media.Brush;

namespace LmenV2.Rendering
{
    /// <summary>
    /// Hardware-accelerated Apple Liquid Glass shader effect (ps_3_0).
    /// Optical model adapted from iyinchao/liquid-glass-studio:
    /// continuous squircle SDF, Snell's Law bevel refraction, RGB chromatic dispersion,
    /// frosted backdrop blur, Fresnel grazing reflection, and dual opposing specular glare arcs.
    /// </summary>
    public sealed class LiquidGlassEffect : ShaderEffect
    {
        private static readonly PixelShader Shader = LoadShader();
        private static readonly MediaBrush DefaultTransparentBrush = CreateDefaultBrush();

        public static readonly DependencyProperty InputProperty =
            RegisterPixelShaderSamplerProperty(nameof(Input), typeof(LiquidGlassEffect), 0);

        public static readonly DependencyProperty BackdropProperty =
            RegisterPixelShaderSamplerProperty(
                nameof(Backdrop), typeof(LiquidGlassEffect), 1,
                SamplingMode.Bilinear);

        public static readonly DependencyProperty SizeAndRadiusVecProperty = DependencyProperty.Register(
            nameof(SizeAndRadiusVec), typeof(Point4D), typeof(LiquidGlassEffect),
            new UIPropertyMetadata(new Point4D(200, 44, 22, 0.85), PixelShaderConstantCallback(0)));

        public static readonly DependencyProperty OpticalParamsVecProperty = DependencyProperty.Register(
            nameof(OpticalParamsVec), typeof(Point4D), typeof(LiquidGlassEffect),
            new UIPropertyMetadata(new Point4D(18, 1.42, 24, 1.0), PixelShaderConstantCallback(1)));

        public static readonly DependencyProperty FresnelParamsVecProperty = DependencyProperty.Register(
            nameof(FresnelParamsVec), typeof(Point4D), typeof(LiquidGlassEffect),
            new UIPropertyMetadata(new Point4D(28, 0.28, 0.18, 8), PixelShaderConstantCallback(2)));

        public static readonly DependencyProperty GlareParamsVecProperty = DependencyProperty.Register(
            nameof(GlareParamsVec), typeof(Point4D), typeof(LiquidGlassEffect),
            new UIPropertyMetadata(new Point4D(22, 0.95, 0.16, -2.3561945), PixelShaderConstantCallback(3)));

        public static readonly DependencyProperty GlareExtraVecProperty = DependencyProperty.Register(
            nameof(GlareExtraVec), typeof(Point4D), typeof(LiquidGlassEffect),
            new UIPropertyMetadata(new Point4D(0.48, 0.72, 1.2, 0.35), PixelShaderConstantCallback(4)));

        public static readonly DependencyProperty TintColorProperty = DependencyProperty.Register(
            nameof(TintColor), typeof(Color), typeof(LiquidGlassEffect),
            new UIPropertyMetadata(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF), PixelShaderConstantCallback(5)));

        public static readonly DependencyProperty StyleFlagsVecProperty = DependencyProperty.Register(
            nameof(StyleFlagsVec), typeof(Point4D), typeof(LiquidGlassEffect),
            new UIPropertyMetadata(new Point4D(0, 0, 0.0, 1.1), PixelShaderConstantCallback(6)));

        public static readonly DependencyProperty BackdropMapVecProperty = DependencyProperty.Register(
            nameof(BackdropMapVec), typeof(Point4D), typeof(LiquidGlassEffect),
            new UIPropertyMetadata(new Point4D(0, 0, 1, 1), PixelShaderConstantCallback(7)));

        public LiquidGlassEffect()
        {
            PixelShader = Shader;
            Backdrop = DefaultTransparentBrush;

            UpdateShaderValue(InputProperty);
            UpdateShaderValue(BackdropProperty);
            UpdateShaderValue(SizeAndRadiusVecProperty);
            UpdateShaderValue(OpticalParamsVecProperty);
            UpdateShaderValue(FresnelParamsVecProperty);
            UpdateShaderValue(GlareParamsVecProperty);
            UpdateShaderValue(GlareExtraVecProperty);
            UpdateShaderValue(TintColorProperty);
            UpdateShaderValue(StyleFlagsVecProperty);
            UpdateShaderValue(BackdropMapVecProperty);
        }

        public MediaBrush Input
        {
            get => (MediaBrush)GetValue(InputProperty);
            set => SetValue(InputProperty, value);
        }

        public MediaBrush Backdrop
        {
            get => (MediaBrush)GetValue(BackdropProperty);
            set => SetValue(BackdropProperty, value);
        }

        public Point4D SizeAndRadiusVec
        {
            get => (Point4D)GetValue(SizeAndRadiusVecProperty);
            set => SetValue(SizeAndRadiusVecProperty, value);
        }

        public Point4D OpticalParamsVec
        {
            get => (Point4D)GetValue(OpticalParamsVecProperty);
            set => SetValue(OpticalParamsVecProperty, value);
        }

        public Point4D FresnelParamsVec
        {
            get => (Point4D)GetValue(FresnelParamsVecProperty);
            set => SetValue(FresnelParamsVecProperty, value);
        }

        public Point4D GlareParamsVec
        {
            get => (Point4D)GetValue(GlareParamsVecProperty);
            set => SetValue(GlareParamsVecProperty, value);
        }

        public Point4D GlareExtraVec
        {
            get => (Point4D)GetValue(GlareExtraVecProperty);
            set => SetValue(GlareExtraVecProperty, value);
        }

        public Color TintColor
        {
            get => (Color)GetValue(TintColorProperty);
            set => SetValue(TintColorProperty, value);
        }

        public Point4D StyleFlagsVec
        {
            get => (Point4D)GetValue(StyleFlagsVecProperty);
            set => SetValue(StyleFlagsVecProperty, value);
        }

        public Point4D BackdropMapVec
        {
            get => (Point4D)GetValue(BackdropMapVecProperty);
            set => SetValue(BackdropMapVecProperty, value);
        }

        private static MediaBrush CreateDefaultBrush()
        {
            var bmp = System.Windows.Media.Imaging.BitmapSource.Create(
                1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 0, 0, 0, 0 }, 4);
            bmp.Freeze();
            var b = new ImageBrush(bmp);
            b.Freeze();
            return b;
        }

        private static PixelShader LoadShader()
        {
            var shader = new PixelShader
            {
                UriSource = new Uri(
                    "pack://application:,,,/LmenV2;component/Rendering/Shaders/LiquidGlass.ps",
                    UriKind.Absolute)
            };
            shader.Freeze();
            return shader;
        }
    }
}
