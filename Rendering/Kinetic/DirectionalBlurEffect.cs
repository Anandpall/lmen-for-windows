using System;
using System.Windows;
using System.Windows.Media.Effects;

namespace LmenV2.Rendering.Kinetic
{
    /// <summary>
    /// Hardware-accelerated directional motion blur for fast horizontal/diagonal
    /// lyric whip transitions without out-of-focus vertical smearing.
    /// </summary>
    public sealed class DirectionalBlurEffect : ShaderEffect
    {
        private static readonly PixelShader Shader = LoadShader();

        public static readonly DependencyProperty InputProperty =
            RegisterPixelShaderSamplerProperty(nameof(Input), typeof(DirectionalBlurEffect), 0);

        public static readonly DependencyProperty BlurAmountProperty = DependencyProperty.Register(
            nameof(BlurAmount), typeof(double), typeof(DirectionalBlurEffect),
            new UIPropertyMetadata(0.0, PixelShaderConstantCallback(0)));

        public static readonly DependencyProperty AngleProperty = DependencyProperty.Register(
            nameof(Angle), typeof(double), typeof(DirectionalBlurEffect),
            new UIPropertyMetadata(0.0, PixelShaderConstantCallback(1)));

        public DirectionalBlurEffect()
        {
            PixelShader = Shader;
            UpdateShaderValue(InputProperty);
            UpdateShaderValue(BlurAmountProperty);
            UpdateShaderValue(AngleProperty);
        }

        public System.Windows.Media.Brush Input
        {
            get => (System.Windows.Media.Brush)GetValue(InputProperty);
            set => SetValue(InputProperty, value);
        }

        public double BlurAmount
        {
            get => (double)GetValue(BlurAmountProperty);
            set => SetValue(BlurAmountProperty, value);
        }

        public double Angle
        {
            get => (double)GetValue(AngleProperty);
            set => SetValue(AngleProperty, value);
        }

        private static PixelShader LoadShader()
        {
            var shader = new PixelShader
            {
                UriSource = new Uri(
                    "pack://application:,,,/LmenV2;component/Rendering/Kinetic/Shaders/DirectionalBlur.ps",
                    UriKind.Absolute)
            };
            shader.Freeze();
            return shader;
        }
    }
}
