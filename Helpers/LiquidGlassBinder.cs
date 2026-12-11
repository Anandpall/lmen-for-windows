using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using LmenV2.Rendering;

namespace LmenV2.Helpers
{
    public enum LiquidGlassPreset
    {
        DarkCapsule,
        DarkCircle,
        DarkHeroCircle,
        DarkPanel,
        DarkSubCard,
        DarkChip,
        DarkCoralChip,
        DarkCloseCircle,
        DarkMenu,
        LightCard,
        LightBar,
        LightPillBlue,
        LightTintedButton,
        LightPopup
    }

    /// <summary>
    /// Attaches <see cref="LiquidGlassEffect"/> to any WPF surface and keeps its
    /// pixel dimensions, squircle corner radius, and live backdrop refraction region
    /// synchronized with layout changes without altering the visual tree layout.
    /// </summary>
    public static class LiquidGlassBinder
    {
        private readonly record struct PresetSpec(
            double ShapeSmoothing,
            double RefThickness,
            double RefFactor,
            double RefDistance,
            double RefDispersion,
            double FresnelRange,
            double FresnelFactor,
            double FresnelHardness,
            double BlurRadius,
            double GlareRange,
            double GlareFactor,
            double GlareHardness,
            double GlareAngle,
            double GlareConvergence,
            double GlareOppositeFactor,
            double DarkEdgeWidth,
            double DarkEdgeFactor,
            Color DefaultTint,
            bool IsLightTheme,
            double TopSheen,
            double RimThickness);

        private sealed class State
        {
            public readonly FrameworkElement Element;
            public readonly LiquidGlassEffect Effect;
            public VisualBrush? VisualBrush;
            public FrameworkElement? Backdrop;
            public Rect LastViewbox = Rect.Empty;
            public double LastW = -1;
            public double LastH = -1;
            public double LastR = -1;
            public bool LastHasBackdrop;
            public bool IsHooked;

            public State(FrameworkElement element, LiquidGlassEffect effect)
            {
                Element = element;
                Effect = effect;
            }
        }

        private static readonly DependencyProperty StateProperty =
            DependencyProperty.RegisterAttached("State", typeof(State), typeof(LiquidGlassBinder));

        public static readonly DependencyProperty EnableProperty =
            DependencyProperty.RegisterAttached(
                "Enable", typeof(bool), typeof(LiquidGlassBinder),
                new PropertyMetadata(false, OnEnableChanged));

        public static readonly DependencyProperty PresetProperty =
            DependencyProperty.RegisterAttached(
                "Preset", typeof(LiquidGlassPreset), typeof(LiquidGlassBinder),
                new PropertyMetadata(LiquidGlassPreset.DarkCapsule, OnConfigChanged));

        public static readonly DependencyProperty CornerRadiusProperty =
            DependencyProperty.RegisterAttached(
                "CornerRadius", typeof(double), typeof(LiquidGlassBinder),
                new PropertyMetadata(-1.0, OnGeometryChanged));

        public static readonly DependencyProperty BackdropNameProperty =
            DependencyProperty.RegisterAttached(
                "BackdropName", typeof(string), typeof(LiquidGlassBinder),
                new PropertyMetadata(null, OnBackdropNameChanged));

        public static readonly DependencyProperty TintColorProperty =
            DependencyProperty.RegisterAttached(
                "TintColor", typeof(Color?), typeof(LiquidGlassBinder),
                new PropertyMetadata(null, OnTintChanged));

        public static bool GetEnable(DependencyObject obj) => (bool)obj.GetValue(EnableProperty);
        public static void SetEnable(DependencyObject obj, bool value) => obj.SetValue(EnableProperty, value);

        public static LiquidGlassPreset GetPreset(DependencyObject obj) => (LiquidGlassPreset)obj.GetValue(PresetProperty);
        public static void SetPreset(DependencyObject obj, LiquidGlassPreset value) => obj.SetValue(PresetProperty, value);

        public static double GetCornerRadius(DependencyObject obj) => (double)obj.GetValue(CornerRadiusProperty);
        public static void SetCornerRadius(DependencyObject obj, double value) => obj.SetValue(CornerRadiusProperty, value);

        public static string? GetBackdropName(DependencyObject obj) => (string?)obj.GetValue(BackdropNameProperty);
        public static void SetBackdropName(DependencyObject obj, string? value) => obj.SetValue(BackdropNameProperty, value);

        public static Color? GetTintColor(DependencyObject obj) => (Color?)obj.GetValue(TintColorProperty);
        public static void SetTintColor(DependencyObject obj, Color? value) => obj.SetValue(TintColorProperty, value);

        private static void OnEnableChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not FrameworkElement el) return;

            if ((bool)e.NewValue)
            {
                var state = (State?)el.GetValue(StateProperty);
                if (state == null)
                {
                    var effect = new LiquidGlassEffect();
                    state = new State(el, effect);
                    el.SetValue(StateProperty, state);
                }

                el.Effect = state.Effect;
                Hook(state);
                ApplyPreset(state);
                UpdateGeometryAndBackdrop(state);
            }
            else
            {
                if (el.GetValue(StateProperty) is State state)
                {
                    Unhook(state);
                    if (ReferenceEquals(el.Effect, state.Effect))
                    {
                        el.Effect = null;
                    }
                    el.ClearValue(StateProperty);
                }
            }
        }

        private static void OnConfigChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is FrameworkElement el && el.GetValue(StateProperty) is State state)
            {
                ApplyPreset(state);
                UpdateGeometryAndBackdrop(state);
            }
        }

        private static void OnGeometryChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is FrameworkElement el && el.GetValue(StateProperty) is State state)
            {
                state.LastW = -1;
                UpdateGeometryAndBackdrop(state);
            }
        }

        private static void OnBackdropNameChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is FrameworkElement el && el.GetValue(StateProperty) is State state)
            {
                state.Backdrop = null;
                state.VisualBrush = null;
                state.LastViewbox = Rect.Empty;
                UpdateGeometryAndBackdrop(state);
            }
        }

        private static void OnTintChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is FrameworkElement el && el.GetValue(StateProperty) is State state)
            {
                var spec = GetSpec(GetPreset(el));
                state.Effect.TintColor = GetTintColor(el) ?? spec.DefaultTint;
            }
        }

        private static void Hook(State state)
        {
            if (state.IsHooked) return;
            state.IsHooked = true;
            state.Element.Loaded += OnElementLoaded;
            state.Element.Unloaded += OnElementUnloaded;
            state.Element.SizeChanged += OnElementSizeChanged;
            state.Element.IsVisibleChanged += OnElementVisibilityChanged;
            // PERF: LayoutUpdated fires on EVERY layout pass (~60/s while any
            // animation runs), and UpdateGeometryAndBackdrop does a
            // TransformToVisual + bounds transform per bound element per pass.
            // With dozens of glass chips that alone could saturate the UI
            // thread. Geometry only changes on load/resize/visibility, which
            // the handlers above already cover — so no per-layout polling.
        }

        private static void Unhook(State state)
        {
            if (!state.IsHooked) return;
            state.IsHooked = false;
            state.Element.Loaded -= OnElementLoaded;
            state.Element.Unloaded -= OnElementUnloaded;
            state.Element.SizeChanged -= OnElementSizeChanged;
            state.Element.IsVisibleChanged -= OnElementVisibilityChanged;
            if (_layoutHandlers.TryGetValue(state, out var handler))
            {
                state.Element.LayoutUpdated -= handler;
                _layoutHandlers.Remove(state);
            }
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<State, EventHandler> _layoutHandlers = new();

        private static EventHandler OnElementLayoutUpdated(State state)
        {
            if (!_layoutHandlers.TryGetValue(state, out var handler))
            {
                handler = (_, _) =>
                {
                    if (state.Element.IsVisible)
                    {
                        UpdateGeometryAndBackdrop(state);
                    }
                };
                _layoutHandlers.Add(state, handler);
            }
            return handler;
        }

        private static void OnElementLoaded(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement el && el.GetValue(StateProperty) is State state)
            {
                state.Backdrop = null;
                UpdateGeometryAndBackdrop(state);
            }
        }

        private static void OnElementUnloaded(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement el && el.GetValue(StateProperty) is State state)
            {
                state.Backdrop = null;
                state.VisualBrush = null;
                state.LastViewbox = Rect.Empty;
            }
        }

        private static void OnElementSizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (sender is FrameworkElement el && el.GetValue(StateProperty) is State state)
            {
                UpdateGeometryAndBackdrop(state);
            }
        }

        private static void OnElementVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (sender is FrameworkElement el && el.IsVisible && el.GetValue(StateProperty) is State state)
            {
                UpdateGeometryAndBackdrop(state);
            }
        }

        private static void ApplyPreset(State state)
        {
            var el = state.Element;
            var spec = GetSpec(GetPreset(el));
            var eff = state.Effect;

            eff.OpticalParamsVec = new Point4D(spec.RefThickness, spec.RefFactor, spec.RefDistance, spec.RefDispersion);
            eff.FresnelParamsVec = new Point4D(spec.FresnelRange, spec.FresnelFactor, spec.FresnelHardness, spec.BlurRadius);
            eff.GlareParamsVec = new Point4D(spec.GlareRange, spec.GlareFactor, spec.GlareHardness, spec.GlareAngle);
            eff.GlareExtraVec = new Point4D(spec.GlareConvergence, spec.GlareOppositeFactor, spec.DarkEdgeWidth, spec.DarkEdgeFactor);
            eff.TintColor = GetTintColor(el) ?? spec.DefaultTint;
            eff.StyleFlagsVec = new Point4D(
                state.LastHasBackdrop ? 1.0 : 0.0,
                spec.IsLightTheme ? 1.0 : 0.0,
                spec.TopSheen,
                spec.RimThickness);
        }

        private static void UpdateGeometryAndBackdrop(State state)
        {
            var el = state.Element;
            double w = el.ActualWidth;
            double h = el.ActualHeight;
            if (w < 2.0 || h < 2.0) return;

            var spec = GetSpec(GetPreset(el));
            double rawR = GetCornerRadius(el);
            double r = rawR < 0 ? Math.Min(w, h) * 0.5 : Math.Min(rawR, Math.Min(w, h) * 0.5);

            if (Math.Abs(w - state.LastW) > 0.25 ||
                Math.Abs(h - state.LastH) > 0.25 ||
                Math.Abs(r - state.LastR) > 0.25)
            {
                state.LastW = w;
                state.LastH = h;
                state.LastR = r;
                state.Effect.SizeAndRadiusVec = new Point4D(w, h, r, spec.ShapeSmoothing);
            }

            string? backdropName = GetBackdropName(el);
            bool hasBackdrop = false;

            if (!string.IsNullOrEmpty(backdropName) && el.IsLoaded)
            {
                var backdrop = state.Backdrop ?? ResolveBackdrop(el, backdropName);
                if (backdrop != null && backdrop.IsVisible && backdrop.ActualWidth > 1 && backdrop.ActualHeight > 1)
                {
                    state.Backdrop = backdrop;
                    try
                    {
                        var transform = el.TransformToVisual(backdrop);
                        var viewbox = transform.TransformBounds(new Rect(0, 0, w, h));
                        if (viewbox.Width > 0.5 && viewbox.Height > 0.5)
                        {
                            // Expand Viewbox by a margin so Snell edge refraction can sample surrounding backdrop pixels
                            const double pad = 32.0;
                            var paddedViewbox = new Rect(
                                viewbox.X - pad,
                                viewbox.Y - pad,
                                viewbox.Width + (2.0 * pad),
                                viewbox.Height + (2.0 * pad));

                            if (state.VisualBrush == null || !ReferenceEquals(state.VisualBrush.Visual, backdrop))
                            {
                                var vb = new VisualBrush(backdrop)
                                {
                                    Stretch = Stretch.Fill,
                                    ViewboxUnits = BrushMappingMode.Absolute,
                                    AlignmentX = AlignmentX.Left,
                                    AlignmentY = AlignmentY.Top
                                };
                                RenderOptions.SetCachingHint(vb, CachingHint.Cache);
                                RenderOptions.SetCacheInvalidationThresholdMinimum(vb, 0.5);
                                RenderOptions.SetCacheInvalidationThresholdMaximum(vb, 2.0);
                                state.VisualBrush = vb;
                                state.Effect.Backdrop = vb;
                            }

                            if (state.LastViewbox.IsEmpty ||
                                Math.Abs(paddedViewbox.X - state.LastViewbox.X) > 0.35 ||
                                Math.Abs(paddedViewbox.Y - state.LastViewbox.Y) > 0.35 ||
                                Math.Abs(paddedViewbox.Width - state.LastViewbox.Width) > 0.35 ||
                                Math.Abs(paddedViewbox.Height - state.LastViewbox.Height) > 0.35)
                            {
                                state.LastViewbox = paddedViewbox;
                                state.VisualBrush.Viewbox = paddedViewbox;
                                state.Effect.BackdropMapVec = new Point4D(
                                    pad / paddedViewbox.Width,
                                    pad / paddedViewbox.Height,
                                    viewbox.Width / paddedViewbox.Width,
                                    viewbox.Height / paddedViewbox.Height);
                            }

                            hasBackdrop = true;
                        }
                    }
                    catch
                    {
                        hasBackdrop = false;
                    }
                }
            }

            if (hasBackdrop != state.LastHasBackdrop)
            {
                state.LastHasBackdrop = hasBackdrop;
                state.Effect.StyleFlagsVec = new Point4D(
                    hasBackdrop ? 1.0 : 0.0,
                    spec.IsLightTheme ? 1.0 : 0.0,
                    spec.TopSheen,
                    spec.RimThickness);
            }
        }

        private static FrameworkElement? ResolveBackdrop(FrameworkElement el, string backdropName)
        {
            var win = Window.GetWindow(el);
            if (win == null) return null;
            return win.FindName(backdropName) as FrameworkElement;
        }

        private static PresetSpec GetSpec(LiquidGlassPreset preset) => preset switch
        {
            LiquidGlassPreset.DarkCapsule => new PresetSpec(
                ShapeSmoothing: 0.90,
                RefThickness: 12, RefFactor: 1.48, RefDistance: 36, RefDispersion: 2.0,
                FresnelRange: 30, FresnelFactor: 0.20, FresnelHardness: 0.06, BlurRadius: 1.5,
                GlareRange: 26, GlareFactor: 0.92, GlareHardness: 0.05, GlareAngle: -2.3561945,
                GlareConvergence: 0.65, GlareOppositeFactor: 0.68,
                DarkEdgeWidth: 1.0, DarkEdgeFactor: 0.24,
                DefaultTint: Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF),
                IsLightTheme: false, TopSheen: 0.0, RimThickness: 1.1),

            LiquidGlassPreset.DarkCircle => new PresetSpec(
                ShapeSmoothing: 0.0,
                RefThickness: 7.5, RefFactor: 1.50, RefDistance: 28, RefDispersion: 2.2,
                FresnelRange: 34, FresnelFactor: 0.20, FresnelHardness: 0.05, BlurRadius: 1.2,
                GlareRange: 28, GlareFactor: 0.96, GlareHardness: 0.04, GlareAngle: -2.3561945,
                GlareConvergence: 0.68, GlareOppositeFactor: 0.65,
                DarkEdgeWidth: 0.9, DarkEdgeFactor: 0.22,
                DefaultTint: Color.FromArgb(0x0D, 0xFF, 0xFF, 0xFF),
                IsLightTheme: false, TopSheen: 0.0, RimThickness: 1.0),

            LiquidGlassPreset.DarkHeroCircle => new PresetSpec(
                ShapeSmoothing: 0.0,
                RefThickness: 10.5, RefFactor: 1.52, RefDistance: 36, RefDispersion: 2.4,
                FresnelRange: 30, FresnelFactor: 0.24, FresnelHardness: 0.07, BlurRadius: 1.5,
                GlareRange: 25, GlareFactor: 1.02, GlareHardness: 0.06, GlareAngle: -2.3561945,
                GlareConvergence: 0.65, GlareOppositeFactor: 0.70,
                DarkEdgeWidth: 1.0, DarkEdgeFactor: 0.20,
                DefaultTint: Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF),
                IsLightTheme: false, TopSheen: 0.0, RimThickness: 1.15),

            LiquidGlassPreset.DarkPanel => new PresetSpec(
                ShapeSmoothing: 0.92,
                RefThickness: 18, RefFactor: 1.46, RefDistance: 42, RefDispersion: 1.8,
                FresnelRange: 28, FresnelFactor: 0.22, FresnelHardness: 0.07, BlurRadius: 8.0,
                GlareRange: 24, GlareFactor: 0.90, GlareHardness: 0.05, GlareAngle: -2.3561945,
                GlareConvergence: 0.65, GlareOppositeFactor: 0.65,
                DarkEdgeWidth: 1.2, DarkEdgeFactor: 0.28,
                DefaultTint: Color.FromArgb(0x88, 0x10, 0x0C, 0x16),
                IsLightTheme: false, TopSheen: 0.03, RimThickness: 1.15),

            LiquidGlassPreset.DarkSubCard => new PresetSpec(
                ShapeSmoothing: 0.88,
                RefThickness: 10, RefFactor: 1.42, RefDistance: 20, RefDispersion: 1.2,
                FresnelRange: 32, FresnelFactor: 0.16, FresnelHardness: 0.04, BlurRadius: 3.0,
                GlareRange: 26, GlareFactor: 0.72, GlareHardness: 0.04, GlareAngle: -2.3561945,
                GlareConvergence: 0.65, GlareOppositeFactor: 0.60,
                DarkEdgeWidth: 0.9, DarkEdgeFactor: 0.18,
                DefaultTint: Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF),
                IsLightTheme: false, TopSheen: 0.0, RimThickness: 0.95),

            LiquidGlassPreset.DarkChip => new PresetSpec(
                ShapeSmoothing: 0.85,
                RefThickness: 8.5, RefFactor: 1.48, RefDistance: 28, RefDispersion: 2.0,
                FresnelRange: 32, FresnelFactor: 0.20, FresnelHardness: 0.05, BlurRadius: 1.5,
                GlareRange: 26, GlareFactor: 0.92, GlareHardness: 0.05, GlareAngle: -2.3561945,
                GlareConvergence: 0.66, GlareOppositeFactor: 0.66,
                DarkEdgeWidth: 0.9, DarkEdgeFactor: 0.22,
                DefaultTint: Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF),
                IsLightTheme: false, TopSheen: 0.0, RimThickness: 1.05),

            LiquidGlassPreset.DarkCoralChip => new PresetSpec(
                ShapeSmoothing: 0.85,
                RefThickness: 9, RefFactor: 1.46, RefDistance: 26, RefDispersion: 1.4,
                FresnelRange: 30, FresnelFactor: 0.24, FresnelHardness: 0.08, BlurRadius: 2.0,
                GlareRange: 25, GlareFactor: 0.98, GlareHardness: 0.07, GlareAngle: -2.3561945,
                GlareConvergence: 0.64, GlareOppositeFactor: 0.68,
                DarkEdgeWidth: 0.9, DarkEdgeFactor: 0.18,
                DefaultTint: Color.FromArgb(0xC2, 0xFF, 0x29, 0x62),
                IsLightTheme: false, TopSheen: 0.06, RimThickness: 1.1),

            LiquidGlassPreset.DarkCloseCircle => new PresetSpec(
                ShapeSmoothing: 0.0,
                RefThickness: 7.5, RefFactor: 1.50, RefDistance: 28, RefDispersion: 2.2,
                FresnelRange: 34, FresnelFactor: 0.20, FresnelHardness: 0.05, BlurRadius: 1.2,
                GlareRange: 28, GlareFactor: 0.96, GlareHardness: 0.04, GlareAngle: -2.3561945,
                GlareConvergence: 0.68, GlareOppositeFactor: 0.65,
                DarkEdgeWidth: 0.9, DarkEdgeFactor: 0.22,
                DefaultTint: Color.FromArgb(0x0D, 0xFF, 0xFF, 0xFF),
                IsLightTheme: false, TopSheen: 0.0, RimThickness: 1.0),

            LiquidGlassPreset.DarkMenu => new PresetSpec(
                ShapeSmoothing: 0.90,
                RefThickness: 14, RefFactor: 1.44, RefDistance: 28, RefDispersion: 1.5,
                FresnelRange: 28, FresnelFactor: 0.22, FresnelHardness: 0.06, BlurRadius: 6.0,
                GlareRange: 24, GlareFactor: 0.90, GlareHardness: 0.05, GlareAngle: -2.3561945,
                GlareConvergence: 0.65, GlareOppositeFactor: 0.65,
                DarkEdgeWidth: 1.0, DarkEdgeFactor: 0.25,
                DefaultTint: Color.FromArgb(0xD4, 0x15, 0x10, 0x1C),
                IsLightTheme: false, TopSheen: 0.03, RimThickness: 1.1),

            LiquidGlassPreset.LightCard => new PresetSpec(
                ShapeSmoothing: 0.92,
                RefThickness: 16, RefFactor: 1.44, RefDistance: 30, RefDispersion: 1.5,
                FresnelRange: 28, FresnelFactor: 0.24, FresnelHardness: 0.08, BlurRadius: 10.0,
                GlareRange: 24, GlareFactor: 0.90, GlareHardness: 0.06, GlareAngle: -2.3561945,
                GlareConvergence: 0.62, GlareOppositeFactor: 0.66,
                DarkEdgeWidth: 1.0, DarkEdgeFactor: 0.14,
                DefaultTint: Color.FromArgb(0xA6, 0xFF, 0xFF, 0xFF),
                IsLightTheme: true, TopSheen: 0.06, RimThickness: 1.15),

            LiquidGlassPreset.LightBar => new PresetSpec(
                ShapeSmoothing: 0.88,
                RefThickness: 12, RefFactor: 1.42, RefDistance: 24, RefDispersion: 1.3,
                FresnelRange: 30, FresnelFactor: 0.22, FresnelHardness: 0.06, BlurRadius: 8.0,
                GlareRange: 25, GlareFactor: 0.85, GlareHardness: 0.05, GlareAngle: -2.3561945,
                GlareConvergence: 0.62, GlareOppositeFactor: 0.64,
                DarkEdgeWidth: 0.9, DarkEdgeFactor: 0.12,
                DefaultTint: Color.FromArgb(0x9A, 0xFF, 0xFF, 0xFF),
                IsLightTheme: true, TopSheen: 0.05, RimThickness: 1.05),

            LiquidGlassPreset.LightPillBlue => new PresetSpec(
                ShapeSmoothing: 0.85,
                RefThickness: 10, RefFactor: 1.46, RefDistance: 24, RefDispersion: 1.1,
                FresnelRange: 30, FresnelFactor: 0.28, FresnelHardness: 0.08, BlurRadius: 2.5,
                GlareRange: 25, GlareFactor: 1.0, GlareHardness: 0.07, GlareAngle: -2.3561945,
                GlareConvergence: 0.62, GlareOppositeFactor: 0.68,
                DarkEdgeWidth: 0.9, DarkEdgeFactor: 0.12,
                DefaultTint: Color.FromArgb(0xDC, 0x00, 0x7A, 0xFF),
                IsLightTheme: true, TopSheen: 0.12, RimThickness: 1.1),

            LiquidGlassPreset.LightTintedButton => new PresetSpec(
                ShapeSmoothing: 0.85,
                RefThickness: 9, RefFactor: 1.44, RefDistance: 20, RefDispersion: 1.3,
                FresnelRange: 30, FresnelFactor: 0.24, FresnelHardness: 0.07, BlurRadius: 5.0,
                GlareRange: 26, GlareFactor: 0.90, GlareHardness: 0.06, GlareAngle: -2.3561945,
                GlareConvergence: 0.62, GlareOppositeFactor: 0.65,
                DarkEdgeWidth: 0.9, DarkEdgeFactor: 0.12,
                DefaultTint: Color.FromArgb(0x8E, 0xE6, 0xF2, 0xFF),
                IsLightTheme: true, TopSheen: 0.08, RimThickness: 1.05),

            LiquidGlassPreset.LightPopup => new PresetSpec(
                ShapeSmoothing: 0.90,
                RefThickness: 12, RefFactor: 1.42, RefDistance: 24, RefDispersion: 1.2,
                FresnelRange: 28, FresnelFactor: 0.24, FresnelHardness: 0.07, BlurRadius: 7.0,
                GlareRange: 24, GlareFactor: 0.86, GlareHardness: 0.06, GlareAngle: -2.3561945,
                GlareConvergence: 0.62, GlareOppositeFactor: 0.64,
                DarkEdgeWidth: 1.0, DarkEdgeFactor: 0.14,
                DefaultTint: Color.FromArgb(0xEA, 0xFF, 0xFF, 0xFF),
                IsLightTheme: true, TopSheen: 0.06, RimThickness: 1.1),

            _ => new PresetSpec(
                0.88, 12, 1.46, 30, 1.8,
                30, 0.20, 0.06, 2.0,
                26, 0.92, 0.05, -2.3561945,
                0.65, 0.66, 1.0, 0.22,
                Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF),
                false, 0.0, 1.1)
        };
    }
}
