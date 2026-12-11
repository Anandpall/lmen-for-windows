using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using LmenV2.Models;
using LmenV2.Services;

namespace LmenV2.Rendering.Kinetic
{
    /// <summary>
    /// Kinetic typography stage engine for WPF styled after the rolling
    /// 3-slot fisheye drum (pink sticker badge -> giant coral red-orange type -> top fade).
    /// Dynamically adopts the color palette from the playing album cover.
    /// </summary>
    public sealed class KineticStageRenderer
    {
        private readonly Canvas _hostCanvas;
        private readonly Canvas _cameraCanvas;
        private readonly Canvas _rippleCanvas;
        private readonly Canvas _titleCardCanvas;

        private TrackLyrics? _lyrics;
        private string _songTitle = "Ready to Play";
        private string _artistName = "Play music to begin";
        private string _genre = "";
        private uint _songSeed = 1337;

        private KineticTemplate _activeTemplateChoice = KineticTemplate.Fisheye;
        private KineticPalette _palette = KineticPalette.CreateFallback(1337);

        private int _currentLineIndex = -2;
        private int _revealedWords = 0;
        private double _lineElapsed = 0.0;
        private double _ambientTime = 0.0;

        // Rolling drum state
        private KineticSpring _drumScrollSpring = KineticSpring.Create(0.0, 260.0, 28.0);
        private KineticSpring _drumDepthSpring = KineticSpring.Create(0.0, 210.0, 25.0);
        private readonly List<LyricWord> _activeLineWords = new List<LyricWord>();
        private double _drumBaseFontSize = 72.0;
        private FisheyeEffect? _fisheyeEffect;

        // Expressive album-themed phrase stage state (Auto/Sticker/Pop styles)
        private KineticSpring _whipXSpring = KineticSpring.Create(0.0, 290.0, 22.0);
        private KineticSpring _whipScaleSpring = KineticSpring.Create(1.0, 280.0, 22.0);
        private KineticSpring _whipRotSpring = KineticSpring.Create(0.0, 270.0, 22.0);
        private DirectionalBlurEffect? _directionalBlurEffect;
        private readonly List<PhraseScene> _phraseScenes = new List<PhraseScene>();
        private readonly List<PhraseWordAnim> _phraseWordAnims = new List<PhraseWordAnim>();
        private int _phraseStyleIndex = 0;
        private bool _currentSceneWordSynced = false;

        // Expressive 3-role album harmonic palette (high-contrast over soft pastel radial glow)
        private Color _phraseInkColor = Color.FromRgb(28, 27, 36);
        private Color _phrasePrimaryAccent = Color.FromRgb(198, 32, 64);
        private Color _phraseSecondaryAccent = Color.FromRgb(32, 152, 130);

        private readonly TransformGroup _cameraTransformGroup;
        private readonly RotateTransform _cameraRotateTransform;
        private readonly TranslateTransform _cameraTranslateTransform;
        private readonly ScaleTransform _cameraScaleTransform;

        // TitleCard UI elements
        private readonly StackPanel _titleCardPanel;
        private readonly TextBlock _titleCardTitle;
        private readonly TextBlock _titleCardArtist;
        private readonly Ellipse _titleCardDot;
        private readonly TranslateTransform _titleCardTranslate = new TranslateTransform(0, 0);
        private double _lastTitleW = -1;
        private double _lastTitleH = -1;
        private bool _titleNeedsMeasure = true;

        // Fallback palette constants matching the original coral-red & hot-pink aesthetic
        private static readonly Color VideoCoralRed = Color.FromRgb(255, 68, 54);     // #FF4436
        private static readonly Color VideoDeepRed = Color.FromRgb(145, 38, 36);     // #912624
        private static readonly Color VideoCream = Color.FromRgb(255, 234, 218);     // #FFEADA
        private static readonly Color VideoHotPink = Color.FromRgb(255, 56, 124);    // #FF387C
        private static readonly Color VideoFadeMaroon = Color.FromRgb(92, 26, 44);   // #5C1A2C
        private static readonly Color VideoPeekPink = Color.FromRgb(198, 48, 102);   // #C63066
        private static readonly Color VideoIconPink = Color.FromRgb(255, 78, 142);   // #FF4E8E

        // Dynamic album-reactive palette fields (updated per song art)
        private Color _drumBadgeColor = VideoHotPink;
        private Color _drumBadgePeek = VideoPeekPink;
        private Color _drumBadgeFade = VideoFadeMaroon;
        private Color _drumBadgeIcon = VideoIconPink;
        private Color _drumCenterColor = VideoCoralRed;
        private Color _drumTopColor = VideoDeepRed;
        private Color _drumCreamColor = VideoCream;
        private Color _drumOppositeColor = Color.FromRgb(54, 255, 220);

        // Active line nodes cache
        private readonly List<KineticWordElement> _activeWordElements = new List<KineticWordElement>();

        public KineticTemplate CurrentTemplateChoice => _activeTemplateChoice;

        public KineticStageRenderer(Canvas hostCanvas)
        {
            _hostCanvas = hostCanvas ?? throw new ArgumentNullException(nameof(hostCanvas));
            _hostCanvas.ClipToBounds = true;
            _hostCanvas.Background = Brushes.Transparent;

            // Ripple layer in background (kept for structural compatibility)
            _rippleCanvas = new Canvas
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                IsHitTestVisible = false
            };
            _hostCanvas.Children.Add(_rippleCanvas);

            // Camera canvas containing lyric lines
            _cameraCanvas = new Canvas
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                Background = Brushes.Transparent,
                IsHitTestVisible = false
            };
            _cameraRotateTransform = new RotateTransform(0);
            _cameraTranslateTransform = new TranslateTransform(0, 0);
            _cameraScaleTransform = new ScaleTransform(1, 1);
            _cameraTransformGroup = new TransformGroup();
            _cameraTransformGroup.Children.Add(_cameraScaleTransform);
            _cameraTransformGroup.Children.Add(_cameraRotateTransform);
            _cameraTransformGroup.Children.Add(_cameraTranslateTransform);
            _cameraCanvas.RenderTransform = _cameraTransformGroup;
            _cameraCanvas.RenderTransformOrigin = new Point(0.5, 0.5);
            try
            {
                _fisheyeEffect = new FisheyeEffect
                {
                    Center = new Point(0.5, 0.5),
                    Strength = 0.46,
                    Aspect = 1.6
                };
            }
            catch (Exception ex)
            {
                App.Log($"[KineticStageRenderer] FisheyeEffect unavailable, continuing without lens warp: {ex.Message}");
                _fisheyeEffect = null;
            }
            ApplyActiveCanvasEffect();
            _hostCanvas.Children.Add(_cameraCanvas);

            // Title card layer
            _titleCardCanvas = new Canvas
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                IsHitTestVisible = false
            };
            _hostCanvas.Children.Add(_titleCardCanvas);

            // Create TitleCard UI
            _titleCardPanel = new StackPanel
            {
                Orientation = Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransform = _titleCardTranslate,
                Opacity = 1.0
            };

            _titleCardTitle = new TextBlock
            {
                Text = "READY TO PLAY",
                FontFamily = new FontFamily("Segoe UI, Inter, Arial"),
                FontWeight = FontWeights.Black,
                FontSize = 54,
                Foreground = new SolidColorBrush(_phraseInkColor),
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 0, 0, 14)
            };
            var titleShadow = new DropShadowEffect
            {
                Color = Colors.White,
                BlurRadius = 18,
                ShadowDepth = 0,
                Opacity = 0.45,
                RenderingBias = RenderingBias.Performance
            };
            titleShadow.Freeze();
            _titleCardTitle.Effect = titleShadow;

            var artistRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center
            };

            _titleCardDot = new Ellipse
            {
                Width = 10,
                Height = 10,
                Fill = new SolidColorBrush(_drumBadgeColor),
                Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            _titleCardDot.Effect = new DropShadowEffect
            {
                Color = _drumBadgeColor,
                BlurRadius = 14,
                ShadowDepth = 0,
                Opacity = 0.8,
                RenderingBias = RenderingBias.Performance
            };

            _titleCardArtist = new TextBlock
            {
                Text = "Play music to begin",
                FontFamily = new FontFamily("Segoe UI, Inter"),
                FontWeight = FontWeights.SemiBold,
                FontSize = 22,
                Foreground = new SolidColorBrush(_phraseSecondaryAccent),
                VerticalAlignment = VerticalAlignment.Center
            };

            artistRow.Children.Add(_titleCardDot);
            artistRow.Children.Add(_titleCardArtist);

            _titleCardPanel.Children.Add(_titleCardTitle);
            _titleCardPanel.Children.Add(artistRow);
            _titleCardCanvas.Children.Add(_titleCardPanel);
        }

        private bool IsFisheyeDrumMode => _activeTemplateChoice == KineticTemplate.Fisheye;

        private void ApplyActiveCanvasEffect()
        {
            // PERF: the Fisheye ShaderEffect forces WPF to re-render the whole
            // camera canvas to an offscreen surface and run the pixel shader
            // over every pixel, every frame — at fullscreen that alone can
            // peg the GPU and starve the scroll animations. The refraction
            // reads as a subtle blur/swell that the drum's own scale/opacity
            // animation already sells, so the lens is dropped entirely.
            // (Effect property left null; _fisheyeEffect is kept unapplied.)
            _cameraCanvas.Effect = null;
        }

        public void SetTemplateChoice(KineticTemplate template)
        {
            _activeTemplateChoice = template;
            ApplyActiveCanvasEffect();
            _currentLineIndex = -2;
        }

        public void CycleTemplate()
        {
            var values = (KineticTemplate[])Enum.GetValues(typeof(KineticTemplate));
            int next = ((int)_activeTemplateChoice + 1) % values.Length;
            SetTemplateChoice(values[next]);
        }

        public string GetCurrentTemplateDisplayName()
        {
            return _activeTemplateChoice switch
            {
                KineticTemplate.Auto => "Auto Style",
                KineticTemplate.Stack => "Stack",
                KineticTemplate.Slide => "Slide",
                KineticTemplate.Zoom => "Zoom",
                KineticTemplate.Letters => "Letters",
                KineticTemplate.Scatter => "Scatter",
                KineticTemplate.Graph => "Graph",
                KineticTemplate.Flow => "Flow",
                KineticTemplate.Sticker => "Sticker",
                KineticTemplate.Fisheye => "Fisheye Lens",
                _ => "Auto Style"
            };
        }

        public void SetLyrics(TrackLyrics? lyrics, string title, string artist, Color dominant, Color accent, string genre = "")
        {
            _lyrics = lyrics;
            _songTitle = string.IsNullOrWhiteSpace(title) ? "Ready to Play" : title;
            _artistName = string.IsNullOrWhiteSpace(artist) ? "Play music to begin" : artist;
            _genre = genre;
            _songSeed = KineticLayout.HashString(_songTitle + " " + _artistName);
            _palette = KineticPalette.FromDominantAndAccent(dominant, accent, (int)_songSeed);

            // Dynamically adapt palettes to the album cover colors
            UpdateDrumPalette(dominant, accent);
            SyncTitleCardColors();

            _titleCardTitle.Text = _songTitle.ToUpperInvariant();
            _titleCardArtist.Text = _artistName;
            _titleNeedsMeasure = true;

            _currentLineIndex = -2;
            _revealedWords = 0;
            _activeWordElements.Clear();
            _phraseWordAnims.Clear();
            _activeLineWords.Clear();
            _phraseScenes.Clear();
            _cameraCanvas.Children.Clear();

            if (lyrics != null && lyrics.IsSynced && lyrics.Lines != null && lyrics.Lines.Count > 0)
            {
                BuildPhraseScenes(lyrics);
            }
        }

        public void SetPalette(Color dominant, Color accent)
        {
            _palette = KineticPalette.FromDominantAndAccent(dominant, accent, (int)_songSeed);
            UpdateDrumPalette(dominant, accent);
            SyncTitleCardColors();

            // Live-recolor currently displayed phrase elements seamlessly on artwork update
            for (int i = 0; i < _phraseWordAnims.Count; i++)
            {
                var pw = _phraseWordAnims[i];
                Color target = pw.Role switch
                {
                    PhraseRole.Hero => _phrasePrimaryAccent,
                    PhraseRole.Callout => _phraseSecondaryAccent,
                    _ => _phraseInkColor
                };
                if (pw.TextBrush != null && !pw.TextBrush.IsFrozen)
                {
                    pw.TextBrush.Color = pw.IsBadge ? Colors.White : target;
                }
                if (pw.BadgeBrush != null && !pw.BadgeBrush.IsFrozen)
                {
                    pw.BadgeBrush.Color = target;
                }
            }
        }

        private void SyncTitleCardColors()
        {
            Color titleColor = IsFisheyeDrumMode ? Colors.White : _phraseInkColor;
            Color artistColor = IsFisheyeDrumMode ? Color.FromArgb(215, 255, 255, 255) : _phraseSecondaryAccent;

            if (_titleCardTitle.Foreground is SolidColorBrush tb && !tb.IsFrozen) tb.Color = titleColor;
            else _titleCardTitle.Foreground = new SolidColorBrush(titleColor);

            if (_titleCardArtist.Foreground is SolidColorBrush ab && !ab.IsFrozen) ab.Color = artistColor;
            else _titleCardArtist.Foreground = new SolidColorBrush(artistColor);

            if (_titleCardDot.Fill is SolidColorBrush dotBrush && !dotBrush.IsFrozen)
                dotBrush.Color = IsFisheyeDrumMode ? _drumBadgeColor : _phrasePrimaryAccent;
            else
                _titleCardDot.Fill = new SolidColorBrush(IsFisheyeDrumMode ? _drumBadgeColor : _phrasePrimaryAccent);

            if (_titleCardDot.Effect is DropShadowEffect dse)
            {
                dse.Color = IsFisheyeDrumMode ? _drumBadgeColor : _phrasePrimaryAccent;
            }
        }

        private void UpdateDrumPalette(Color dominant, Color accent)
        {
            // Album-reactive, color-theory palette on the black stage:
            //   Badge  = cover dominant, vivid at a legible mid-lightness
            //   Center = its true complement (hue + 180°) — maximum contrast,
            //            so the giant word always sings against the badge hue
            //   Top    = complement deepened toward maroon for the fade-out slot
            //   Cream  = warm near-white transition tint of the complement
            // Near-grey covers (saturation ~0) have no hue to complement, so
            // they fall back to the reference coral / hot-pink pairing rather
            // than muddying out. Dark or washed covers are lifted into the
            // same vivid band so white badge text stays readable.
            KineticPalette.RgbToHsl(dominant, out double dh, out double ds0, out double dl0);

            double ds = ds0 < 0.14 ? 0.92 : Math.Clamp(ds0 * 1.05, 0.62, 0.95);
            double hue = ds0 < 0.14 ? 0.955 : dh; // 0.955 ≈ reference hot coral-pink
            if (ds0 < 0.14) { ds = 0.88; }

            double badgeL = Math.Clamp(Math.Max(dl0, 0.60), 0.52, 0.66);
            _drumBadgeColor = KineticPalette.HslToRgb(hue, ds, badgeL);
            _drumBadgePeek = KineticPalette.HslToRgb(hue, ds, badgeL * 0.72);
            _drumBadgeFade = KineticPalette.HslToRgb(hue, Math.Clamp(ds * 0.9, 0.5, 0.95), 0.20);
            _drumBadgeIcon = KineticPalette.HslToRgb(hue, ds, Math.Clamp(badgeL + 0.10, 0.62, 0.78));

            double compHue = (hue + 0.5) % 1.0;
            _drumCenterColor = KineticPalette.HslToRgb(compHue, ds, 0.60);
            _drumTopColor = KineticPalette.HslToRgb(compHue, Math.Clamp(ds * 0.85, 0.45, 0.9), 0.34);
            _drumCreamColor = KineticPalette.HslToRgb(compHue, 0.30, 0.93);
            _drumOppositeColor = _drumBadgeColor;

            Color primary = _drumBadgeColor;
            Color secondary = _drumCenterColor;
            KineticPalette.RgbToHsl(primary, out dh, out double dsP, out _);
            KineticPalette.RgbToHsl(secondary, out double ah, out double asat, out _);
            Color opposite = _drumBadgeColor;
            KineticPalette.RgbToHsl(opposite, out double oh, out double os, out double ol);
            _ = dsP; _ = oh; _ = os; _ = ol;

            // Expressive 3-role editorial album palette (matches soft Apple-style radial theme):
            // 1. Ink: crisp deep charcoal softly tinted with dominant hue (#1C1B24 range)
            double radHue = ds < 0.14 ? 0.74 : dh;
            _phraseInkColor = KineticPalette.HslToRgb(radHue, 0.14, 0.12);

            // 2. Hero primary accent: rich editorial ruby/crimson/berry/album-primary (NEVER raw neon RGB)
            KineticPalette.RgbToHsl(dominant, out double domH, out double domS, out _);
            KineticPalette.RgbToHsl(accent, out double accH, out double accS, out _);
            double primaryH = accS >= 0.35 ? accH : (domS >= 0.25 ? domH : 0.96);
            // Steer hero away from harsh electric pure blue [0.60..0.70] into refined ruby/plum/coral
            if (primaryH >= 0.58 && primaryH <= 0.71)
            {
                primaryH = 0.95;
            }
            double primaryS = Math.Clamp(Math.Max(accS, domS) * 0.92, 0.68, 0.84);
            _phrasePrimaryAccent = KineticPalette.HslToRgb(primaryH, primaryS, 0.43);

            // 3. Secondary callout: tasteful seafoam teal / sage / coral / amber — NEVER pure blue #0000FF
            double diffPrimarySec = Math.Abs(ah - primaryH);
            if (diffPrimarySec > 0.5) diffPrimarySec = 1.0 - diffPrimarySec;
            double calloutH = diffPrimarySec >= 0.22 ? ah : (primaryH + 0.45) % 1.0;
            if (calloutH >= 0.56 && calloutH <= 0.72)
            {
                // Keep contrasting secondary in lush seafoam teal instead of electric RGB blue
                calloutH = 0.45;
            }
            _phraseSecondaryAccent = KineticPalette.HslToRgb(calloutH, Math.Clamp(asat * 0.72, 0.54, 0.72), 0.38);
        }

        public void UpdateFrame(TimeSpan position, double dt)
        {
            try
            {
                if (dt < 0.0) dt = 0.0;
                if (dt > 0.05) dt = 0.05;

                double w = _hostCanvas.ActualWidth;
                double h = _hostCanvas.ActualHeight;
                if (w < 40 || h < 40) return;

                if (_cameraCanvas.Width != w) _cameraCanvas.Width = w;
                if (_cameraCanvas.Height != h) _cameraCanvas.Height = h;
                if (!_cameraCanvas.ClipToBounds) _cameraCanvas.ClipToBounds = true;
                if (_fisheyeEffect != null)
                {
                    _fisheyeEffect.Aspect = w / Math.Max(1.0, h);
                }

                _ambientTime += dt;

                double driftY = Math.Sin(_ambientTime * 0.9) * 2.0;
                double driftX = Math.Cos(_ambientTime * 0.7) * 1.5;

                if (_lyrics == null || !_lyrics.HasLyrics || _lyrics.Lines == null || _lyrics.Lines.Count == 0)
                {
                    ShowTitleCard(true, w, h, driftX, driftY);
                    return;
                }

                if (!IsFisheyeDrumMode && _phraseScenes.Count > 0)
                {
                    int activeSceneIdx = -1;
                    for (int i = 0; i < _phraseScenes.Count; i++)
                    {
                        var sc = _phraseScenes[i];
                        if (position >= sc.StartTime && position < sc.EndTime)
                        {
                            activeSceneIdx = i;
                            break;
                        }
                    }

                    if (activeSceneIdx == -1)
                    {
                        if (ShowTitleCardForPause(position))
                        {
                            ShowTitleCard(true, w, h, driftX, driftY);
                        }
                        else if (_phraseWordAnims.Count > 0)
                        {
                            ShowTitleCard(false, w, h, driftX, driftY);
                            UpdatePhraseAnimations(position, dt, w, h, holdAtEnd: true);
                        }
                        else
                        {
                            ShowTitleCard(true, w, h, driftX, driftY);
                        }
                        return;
                    }

                    ShowTitleCard(false, w, h, driftX, driftY);
                    var scene = _phraseScenes[activeSceneIdx];

                    if (activeSceneIdx != _currentLineIndex)
                    {
                        bool isSequential = _currentLineIndex >= 0 && Math.Abs(activeSceneIdx - _currentLineIndex) <= 2;
                        _currentLineIndex = activeSceneIdx;
                        _revealedWords = 0;
                        _lineElapsed = 0.0;
                        BuildPhraseLine(scene, activeSceneIdx, isSequential, w, h);
                    }

                    _lineElapsed += dt;
                    UpdatePhraseAnimations(position, dt, w, h, holdAtEnd: false);
                    return;
                }

                int activeLineIdx = -1;
                for (int i = 0; i < _lyrics.Lines.Count; i++)
                {
                    var l = _lyrics.Lines[i];
                    if (l.IsGap) continue;

                    TimeSpan effectiveEnd = l.EndTime;
                    if (effectiveEnd <= l.StartTime)
                    {
                        effectiveEnd = (i + 1 < _lyrics.Lines.Count)
                            ? _lyrics.Lines[i + 1].StartTime
                            : l.StartTime + TimeSpan.FromSeconds(4.0);
                        if (effectiveEnd <= l.StartTime) effectiveEnd = l.StartTime + TimeSpan.FromSeconds(3.0);
                    }

                    if (position >= l.StartTime && position < effectiveEnd)
                    {
                        activeLineIdx = i;
                        break;
                    }
                }

                if (activeLineIdx == -1)
                {
                    if (ShowTitleCardForPause(position))
                    {
                        ShowTitleCard(true, w, h, driftX, driftY);
                    }
                    else if (_activeWordElements.Count > 0)
                    {
                        ShowTitleCard(false, w, h, driftX, driftY);
                    }
                    else
                    {
                        ShowTitleCard(true, w, h, driftX, driftY);
                    }
                    return;
                }

                ShowTitleCard(false, w, h, driftX, driftY);

                var line = _lyrics.Lines[activeLineIdx];
                if (activeLineIdx != _currentLineIndex)
                {
                    _currentLineIndex = activeLineIdx;
                    _revealedWords = 0;
                    _lineElapsed = 0.0;
                    BuildDrumLine(line, w, h);
                }

                _lineElapsed += dt;

                if (_activeLineWords.Count == 0 || _activeWordElements.Count == 0)
                {
                    return;
                }

                // Determine active sung word index
                int activeWordIdx = 0;
                for (int i = 0; i < _activeLineWords.Count; i++)
                {
                    if (position >= _activeLineWords[i].StartTime)
                    {
                        activeWordIdx = i;
                    }
                    else
                    {
                        break;
                    }
                }

                _revealedWords = activeWordIdx + 1;

                double targetHead = activeWordIdx;
                bool hasNextPeek = false;
                if (activeWordIdx + 1 < _activeLineWords.Count)
                {
                    double timeToNext = (_activeLineWords[activeWordIdx + 1].StartTime - position).TotalSeconds;
                    double curWordDur = Math.Max(0.08, (_activeLineWords[activeWordIdx + 1].StartTime - _activeLineWords[activeWordIdx].StartTime).TotalSeconds);

                    if (timeToNext <= 0.48 || curWordDur <= 0.65)
                    {
                        hasNextPeek = true;
                        if (timeToNext <= 0.15)
                        {
                            double preRoll = 1.0 - Math.Clamp(timeToNext / 0.15, 0.0, 1.0);
                            targetHead += preRoll * 0.22;
                        }
                    }
                }

                if (Math.Abs(targetHead - _drumScrollSpring.Value) > 2.5)
                {
                    _drumScrollSpring.Value = targetHead;
                    _drumScrollSpring.Velocity = 0.0;
                    _drumDepthSpring.Value = Math.Clamp(targetHead, 0.0, 2.0);
                    _drumDepthSpring.Velocity = 0.0;
                }

                _drumScrollSpring.Target = targetHead;
                _drumScrollSpring.Update(dt);

                double targetDepth = Math.Clamp(targetHead, 0.0, 2.0);
                _drumDepthSpring.Target = targetDepth;
                _drumDepthSpring.Update(dt);

                UpdateDrumWordAnimations(
                    _drumScrollSpring.Value,
                    _drumDepthSpring.Value,
                    activeWordIdx,
                    hasNextPeek,
                    dt,
                    w,
                    h);
            }
            catch (Exception ex)
            {
                App.Log($"[KineticStageRenderer] Error in UpdateFrame: {ex}");
            }
        }

        private bool ShowTitleCardForPause(TimeSpan position)
        {
            var lines = _lyrics?.Lines;
            if (lines == null || lines.Count == 0) return true;

            if (position < lines[0].StartTime) return true;

            var last = lines[^1];
            if (position >= last.EndTime) return true;

            foreach (var line in lines)
            {
                if (line.IsGap && position >= line.StartTime && position < line.EndTime) return true;
            }

            for (int i = 0; i < lines.Count - 1; i++)
            {
                var line = lines[i];
                if (line.IsGap) continue;
                var next = lines[i + 1];
                if (position >= line.EndTime && position < next.StartTime)
                {
                    return (next.StartTime - line.EndTime).TotalSeconds > 2.8;
                }
            }

            return false;
        }

        private void HideStage()
        {
            if (_cameraCanvas.Visibility != Visibility.Collapsed)
            {
                _cameraCanvas.Visibility = Visibility.Collapsed;
            }

            if (_titleCardPanel.Visibility != Visibility.Collapsed)
            {
                _titleCardPanel.Opacity = 0.0;
                _titleCardPanel.Visibility = Visibility.Collapsed;
            }

            _currentLineIndex = -2;
        }

        private void ShowTitleCard(bool show, double w, double h, double driftX, double driftY)
        {
            if (show)
            {
                if (_titleCardPanel.Visibility != Visibility.Visible)
                {
                    _titleCardPanel.Visibility = Visibility.Visible;
                }
                _titleCardPanel.Opacity = Math.Min(1.0, _titleCardPanel.Opacity + 0.08);

                if (Math.Abs(w - _lastTitleW) > 1.0 || Math.Abs(h - _lastTitleH) > 1.0 || _titleNeedsMeasure)
                {
                    _titleCardPanel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    double panelW = _titleCardPanel.DesiredSize.Width;
                    double panelH = _titleCardPanel.DesiredSize.Height;
                    Canvas.SetLeft(_titleCardPanel, (w - panelW) / 2.0);
                    Canvas.SetTop(_titleCardPanel, (h - panelH) / 2.0);
                    _lastTitleW = w;
                    _lastTitleH = h;
                    _titleNeedsMeasure = false;
                }

                _titleCardTranslate.X = driftX;
                _titleCardTranslate.Y = driftY;

                if (_cameraCanvas.Visibility != Visibility.Collapsed)
                {
                    _cameraCanvas.Visibility = Visibility.Collapsed;
                }
            }
            else
            {
                if (_titleCardPanel.Opacity > 0.01)
                {
                    _titleCardPanel.Opacity = Math.Max(0.0, _titleCardPanel.Opacity - 0.12);
                    if (_titleCardPanel.Opacity <= 0.01)
                    {
                        _titleCardPanel.Visibility = Visibility.Collapsed;
                    }
                }
                if (_cameraCanvas.Visibility != Visibility.Visible)
                {
                    _cameraCanvas.Visibility = Visibility.Visible;
                }
            }
        }

        #region Video Drum Builder & Per-Frame Animator

        private void BuildDrumLine(LyricLine line, double stageW, double stageH)
        {
            _activeWordElements.Clear();
            _activeLineWords.Clear();
            _cameraCanvas.Children.Clear();

            _cameraRotateTransform.Angle = 0.0;
            _cameraScaleTransform.ScaleX = 1.0;
            _cameraScaleTransform.ScaleY = 1.0;
            _cameraTranslateTransform.X = 0.0;
            _cameraTranslateTransform.Y = 0.0;

            // NEVER split a word into syllable fragments on this stage. The
            // scroller's word timings are the truth; when a line has none,
            // fall back to evenly spreading the plain words across the line
            // span so every drum slot still gets its own correct interval.
            List<LyricWord> usable = (line.Words != null && line.Words.Count > 0)
                ? line.Words
                : CreateFallbackWords(line.Text, line.StartTime, line.EndTime);

            if (usable == null || usable.Count == 0)
            {
                ShowTitleCard(true, stageW, stageH, 0, 0);
                return;
            }

            // One word per drum slot, with a monotonic non-overlapping timeline.
            // Parser output can leave words zero-length, stacked at the same
            // instant, or out of order; normalize defensively so the drum
            // spring never has to chase impossible targets (the visible jitter).
            double lineSpan = Math.Max(0.1, (line.EndTime - line.StartTime).TotalSeconds);
            double cursor = line.StartTime.TotalSeconds;
            for (int i = 0; i < usable.Count; i++)
            {
                string text = CleanWordText(usable[i].Text);
                if (string.IsNullOrWhiteSpace(text)) continue;

                double start = usable[i].StartTime.TotalSeconds;
                double end = usable[i].EndTime.TotalSeconds;
                if (end <= start) end = start + Math.Max(0.05, lineSpan / Math.Max(1, usable.Count));
                if (start < cursor) start = cursor;
                if (end <= start) end = start + 0.05;

                _activeLineWords.Add(new LyricWord
                {
                    Index = _activeLineWords.Count,
                    Text = text,
                    StartTime = TimeSpan.FromSeconds(start),
                    EndTime = TimeSpan.FromSeconds(end)
                });
                cursor = end;
            }

            // Base font size scaled to stage height (accounting for FisheyeEffect center magnification)
            _drumBaseFontSize = Math.Clamp(Math.Min(stageH * 0.135, stageW * 0.132), 30.0, 118.0);

            for (int i = 0; i < _activeLineWords.Count; i++)
            {
                string text = _activeLineWords[i].Text;
                var elem = CreateDrumWordElement(text, _drumBaseFontSize, stageW);
                _activeWordElements.Add(elem);
                _cameraCanvas.Children.Add(elem.Container);
            }

            _drumScrollSpring = KineticSpring.Create(0.0, 260.0, 28.0);
            _drumDepthSpring = KineticSpring.Create(0.0, 210.0, 25.0);
        }

        private static string CleanWordText(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return "";
            // Trim trailing commas/periods while keeping apostrophes (e.g. "I'm")
            return text.Trim().Trim(',', '.', ';', ':', '!', '?', '"', '“', '”');
        }

        private KineticWordElement CreateDrumWordElement(string text, double baseFontSize, double stageW)
        {
            // Fit long words so they never overflow the stage width even when magnified
            double visualEm = Math.Max(1.8, KineticLayout.VisualLength(text));
            double maxAllowedFont = (stageW * 0.62) / (visualEm * 0.62);
            double wordFontSize = Math.Min(baseFontSize, maxAllowedFont);
            double widthFitRatio = wordFontSize / Math.Max(1.0, baseFontSize);

            var textBrush = new SolidColorBrush(Colors.White);
            var boxBrush = new SolidColorBrush(_drumBadgeColor);

            var tb = new TextBlock
            {
                Text = text,
                FontFamily = new FontFamily("Inter, Helvetica Neue, Arial, Segoe UI"),
                FontWeight = FontWeights.Bold,
                FontSize = wordFontSize,
                Foreground = textBrush,
                TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                // Tight negative vertical margins trim internal ascent/descent padding
                // so the badge hugs the glyphs like a razor-tight cut vinyl strip.
                Margin = new Thickness(0, -wordFontSize * 0.22, 0, -wordFontSize * 0.18)
            };

            var badge = new Border
            {
                Background = boxBrush,
                CornerRadius = new CornerRadius(0),
                Padding = new Thickness(wordFontSize * 0.05, 0, wordFontSize * 0.05, 0),
                Child = tb,
                VerticalAlignment = VerticalAlignment.Center
            };

            var rowPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            SolidColorBrush? iconBrush = null;
            FrameworkElement? iconElement = TryCreateWordIcon(text, wordFontSize, _drumBadgeIcon, out bool iconOnLeft, out iconBrush);

            if (iconElement != null && iconOnLeft)
            {
                rowPanel.Children.Add(iconElement);
            }

            rowPanel.Children.Add(badge);

            if (iconElement != null && !iconOnLeft)
            {
                rowPanel.Children.Add(iconElement);
            }

            var scale = new ScaleTransform(1, 1);
            var skew = new SkewTransform(0, 0);
            var rotate = new RotateTransform(0);
            var translate = new TranslateTransform(0, 0);

            var tg = new TransformGroup();
            tg.Children.Add(scale);
            tg.Children.Add(skew);
            tg.Children.Add(rotate);
            tg.Children.Add(translate);

            rowPanel.RenderTransform = tg;
            rowPanel.RenderTransformOrigin = new Point(0.5, 0.5);
            rowPanel.Opacity = 0.0;

            // Measure once so we can center each row accurately on the stage canvas
            rowPanel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

            // Subtle organic sticker tilt (±2.1°) for active badge rows, straightening as they roll up
            uint wordHash = KineticLayout.HashString(text);
            double tiltDeg = ((int)(wordHash % 11) - 5) * 0.42;

            return new KineticWordElement
            {
                Container = rowPanel,
                BadgeBorder = badge,
                TextBlock = tb,
                TextBrush = textBrush,
                BoxBrush = boxBrush,
                IconBrush = iconBrush,
                IconElement = iconElement,
                MeasuredWidth = Math.Max(10.0, rowPanel.DesiredSize.Width),
                MeasuredHeight = Math.Max(10.0, rowPanel.DesiredSize.Height),
                WidthFitRatio = Math.Clamp(widthFitRatio, 0.62, 1.0),
                BaseTiltDeg = tiltDeg,
                ScaleTransform = scale,
                SkewTransform = skew,
                RotateTransform = rotate,
                TranslateTransform = translate
            };
        }

        private void UpdateDrumWordAnimations(
            double scrollHead,
            double stackDepth,
            int activeWordIdx,
            bool hasNextPeek,
            double dt,
            double stageW,
            double stageH)
        {
            // Center shift:
            // - When only 1 word is sung (stackDepth == 0), rel == 0 sits at visualSlot == 0 (center).
            // - When 2 words are sung (stackDepth == 1), rel == -1 sits at -0.5 and rel == 0 sits at +0.5.
            // - When 3+ words are sung (stackDepth == 2), rel == -2 sits at -1 (top), rel == -1 at 0 (middle), rel == 0 at +1 (bottom).
            double centerRel = -0.5 * Math.Clamp(stackDepth, 0.0, 2.0);
            double soloFactor = 1.0 - Math.Clamp(stackDepth, 0.0, 1.0);
            double rowSpacing = _drumBaseFontSize * 1.12;

            for (int i = 0; i < _activeWordElements.Count; i++)
            {
                var elem = _activeWordElements[i];
                double rel = i - scrollHead;

                // Hide words outside the visible drum window
                bool isFutureHidden = (i > activeWordIdx + 1) || (i == activeWordIdx + 1 && !hasNextPeek && rel > 0.65);
                if (rel < -2.65 || rel > 1.35 || isFutureHidden)
                {
                    if (elem.Container.Visibility != Visibility.Collapsed)
                    {
                        elem.Container.Visibility = Visibility.Collapsed;
                    }
                    continue;
                }

                if (elem.Container.Visibility != Visibility.Visible)
                {
                    elem.Container.Visibility = Visibility.Visible;
                }

                // Z-order: active badge (rel ~ 0) sits on top of the peeking next word (rel > 0.05)
                // and on top of departing words; middle giant word sits on top of fading top word.
                int zIndex = rel > 0.08
                    ? 30
                    : (int)Math.Round(200.0 - Math.Abs(rel) * 55.0);
                System.Windows.Controls.Panel.SetZIndex(elem.Container, zIndex);

                // Compute overall row opacity
                double opacity;
                if (rel < -2.0)
                {
                    opacity = 1.0 - SmoothStep(-2.0, -2.58, rel);
                }
                else if (rel > 0.0)
                {
                    // Peeking word directly below/behind the active pink badge stays legible (~0.45-0.82)
                    opacity = Lerp(0.82, 0.45, SmoothStep(0.05, 1.15, rel));
                }
                else
                {
                    opacity = 1.0;
                }

                elem.Container.Opacity = Math.Clamp(opacity, 0.0, 1.0);

                // Compute scale X & Y across the 4 drum zones (tuned for FisheyeEffect center magnification):
                // rel = -2 (Top small accent) -> rel = -1 (Middle huge accent) -> rel = 0 (Bottom badge) -> rel = +1 (Peek)
                double scaleX;
                double scaleY;

                if (rel <= -1.0)
                {
                    double t = Math.Clamp((-rel - 1.0), 0.0, 1.5);
                    scaleX = Lerp(1.18, 0.56, Math.Min(1.0, t));
                    scaleY = Lerp(1.22, 0.52, Math.Min(1.0, t));
                    if (t > 1.0)
                    {
                        double extra = t - 1.0;
                        scaleX *= Math.Max(0.35, 1.0 - extra * 0.45);
                        scaleY *= Math.Max(0.30, 1.0 - extra * 0.55);
                    }
                }
                else if (rel <= 0.0)
                {
                    double t = Math.Clamp(-rel, 0.0, 1.0); // 0 at active bottom box, 1 at middle giant text
                    double activeScaleX = Lerp(0.88, 1.18, soloFactor);
                    double activeScaleY = Lerp(0.78, 1.12, soloFactor);

                    scaleX = Lerp(activeScaleX, 1.18, SmoothStep(0.0, 1.0, t));
                    scaleY = Lerp(activeScaleY, 1.22, SmoothStep(0.0, 1.0, t));
                }
                else
                {
                    double t = Math.Clamp(rel, 0.0, 1.2);
                    double activeScaleX = Lerp(0.88, 1.18, soloFactor);
                    double activeScaleY = Lerp(0.78, 1.12, soloFactor);

                    scaleX = Lerp(activeScaleX, 0.50, SmoothStep(0.0, 1.0, t));
                    scaleY = Lerp(activeScaleY, 0.44, SmoothStep(0.0, 1.0, t));
                }

                // Cap scaled width so FisheyeEffect center magnification (~1.46x) never clips stage edges
                double maxScaledWidth = stageW * 0.72;
                double scaledWidth = elem.MeasuredWidth * scaleX;
                if (scaledWidth > maxScaledWidth && scaledWidth > 0.0)
                {
                    double fit = maxScaledWidth / scaledWidth;
                    scaleX *= fit;
                    scaleY *= fit;
                }

                elem.ScaleTransform.ScaleX = scaleX;
                elem.ScaleTransform.ScaleY = scaleY;

                // Vertical position on the cylindrical drum
                double visualSlot = rel - centerRel;
                double offsetY;
                if (rel > 0.0)
                {
                    // Tuck the peeking word directly behind the bottom edge of the active pink badge
                    double activeY = (0.0 - centerRel) * rowSpacing;
                    offsetY = activeY + _drumBaseFontSize * Lerp(0.74, 0.92, soloFactor) * Math.Min(1.10, rel);
                }
                else if (rel >= -1.0)
                {
                    offsetY = visualSlot * rowSpacing;
                }
                else
                {
                    // Top slot sits close above the huge middle word
                    double midY = (-1.0 - centerRel) * rowSpacing;
                    double topDelta = (-rel - 1.0);
                    offsetY = midY - rowSpacing * (0.98 * Math.Min(1.0, topDelta) + 0.64 * Math.Max(0.0, topDelta - 1.0));
                }

                // Subtle organic sticker tilt on active/peeking badge, straightening as it rolls into the center drum
                elem.SkewTransform.AngleX = 0.0;
                elem.RotateTransform.Angle = elem.BaseTiltDeg * (1.0 - SmoothStep(0.0, 0.72, -rel));

                // Badge opacity & color transition:
                // - rel >= 0: solid badge rectangle
                // - -0.82 < rel < 0: darkens to fade tone and fades to 0 as word becomes giant center text
                // - rel <= -0.82: completely transparent background (0 opacity)
                Color boxColor;
                double boxAlpha;
                if (rel >= 0.0)
                {
                    double peekT = SmoothStep(0.0, 1.0, rel);
                    boxColor = LerpColor(_drumBadgeColor, _drumBadgePeek, peekT);
                    boxAlpha = Lerp(1.0, 0.85, peekT);
                }
                else if (rel > -0.82)
                {
                    double fadeT = SmoothStep(0.0, 0.82, -rel);
                    boxColor = LerpColor(_drumBadgeColor, _drumBadgeFade, fadeT);
                    boxAlpha = 1.0 - fadeT;
                }
                else
                {
                    boxColor = _drumBadgeFade;
                    boxAlpha = 0.0;
                }

                if (elem.BoxBrush != null)
                {
                    elem.BoxBrush.Color = Color.FromArgb(
                        (byte)Math.Clamp(Math.Round(boxAlpha * 255.0), 0, 255),
                        boxColor.R,
                        boxColor.G,
                        boxColor.B);
                }

                // Text color transition:
                // - Inside badge (rel >= -0.15): pure White
                // - Transitioning out of badge (-0.15 > rel > -0.75): White -> warm Cream -> Center Color
                // - Middle & Top slots (-0.75 >= rel >= -2.0): vibrant Center Color
                // - Exiting top (rel < -2.0): deepens to muted top color
                Color textColor;
                if (rel >= -0.15)
                {
                    textColor = Colors.White;
                }
                else if (rel >= -0.45)
                {
                    double t = SmoothStep(-0.15, -0.45, rel);
                    textColor = LerpColor(Colors.White, _drumCreamColor, t);
                }
                else if (rel >= -0.78)
                {
                    double t = SmoothStep(-0.45, -0.78, rel);
                    textColor = LerpColor(_drumCreamColor, _drumCenterColor, t);
                }
                else if (rel >= -1.95)
                {
                    textColor = _drumCenterColor;
                }
                else
                {
                    double t = SmoothStep(-1.95, -2.55, rel);
                    textColor = LerpColor(_drumCenterColor, _drumTopColor, t);
                }

                if (elem.TextBrush != null)
                {
                    elem.TextBrush.Color = textColor;
                }

                // Tint paired monochrome vector icon (badge icon tint when near bottom/top accent, center color when fading out)
                if (elem.IconBrush != null)
                {
                    Color iconColor = rel > -1.35
                        ? _drumBadgeIcon
                        : LerpColor(_drumBadgeIcon, _drumCenterColor, SmoothStep(-1.35, -2.1, rel));
                    elem.IconBrush.Color = iconColor;
                }

                // Center element on stage canvas and apply drum vertical offset.
                // Nudge the whole drum up 6% so the bottom-anchored control bar
                // (track pill + lyrics tools + Close) never overlaps the words.
                double left = (stageW - elem.MeasuredWidth) * 0.5;
                double top = (stageH - elem.MeasuredHeight) * 0.5 - stageH * 0.06 + offsetY;
                Canvas.SetLeft(elem.Container, left);
                Canvas.SetTop(elem.Container, top);
            }
        }

        #endregion

        #region Monochrome Vector Icon Factory

        private static FrameworkElement? TryCreateWordIcon(
            string rawWord,
            double fontSize,
            Color iconColor,
            out bool placeOnLeft,
            out SolidColorBrush? iconBrush)
        {
            placeOnLeft = false;
            iconBrush = null;

            if (string.IsNullOrWhiteSpace(rawWord)) return null;

            // Bundled rows can contain two words. Try each token so a known word
            // (e.g. "love") still gets its sticker icon inside a pair.
            string[] tokens = rawWord.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length > 1)
            {
                foreach (var token in tokens)
                {
                    var match = TryCreateWordIcon(token, fontSize, iconColor, out bool tokenOnLeft, out SolidColorBrush? tokenBrush);
                    if (match != null)
                    {
                        placeOnLeft = tokenOnLeft;
                        iconBrush = tokenBrush;
                        return match;
                    }
                }
                return null;
            }

            string clean = rawWord.Trim().ToLowerInvariant().Trim('\'', '"', ',', '.', '!', '?');
            if (string.IsNullOrEmpty(clean)) return null;

            string? pathData = null;
            bool isStrokeOnly = false;
            double aspectW = 1.0;
            double aspectH = 1.0;

            switch (clean)
            {
                // Person silhouette ("You", "you")
                case "you":
                case "somebody":
                case "someone":
                    placeOnLeft = false;
                    aspectW = 1.05;
                    aspectH = 0.88;
                    pathData = "M50,10 A16,16 0 1,1 49.9,10 Z M14,84 C14,58 32,48 50,48 C68,48 86,58 86,84 C86,89 82,92 76,92 L24,92 C18,92 14,89 14,84 Z";
                    break;

                // Speech bubble ("tell", "Telling", "say", "said", "talk", "talking")
                case "tell":
                case "telling":
                case "talk":
                case "talking":
                case "say":
                case "said":
                    placeOnLeft = clean == "telling";
                    aspectW = 1.12;
                    aspectH = 0.90;
                    pathData = "M14,10 L86,10 Q96,10 96,22 L96,60 Q96,72 86,72 L44,72 L24,90 L28,72 L14,72 Q4,72 4,60 L4,22 Q4,10 14,10 Z";
                    break;

                // Basketball ("ballin", "ball", "swish")
                case "ballin":
                case "ballin'":
                case "ball":
                    placeOnLeft = false;
                    aspectW = 0.95;
                    aspectH = 0.95;
                    pathData = "M50,4 A46,46 0 1,0 50,96 A46,46 0 1,0 50,4 Z M12,34 Q50,46 88,34 M12,66 Q50,54 88,66 M50,4 L50,96 M24,12 Q46,50 24,88 M76,12 Q54,50 76,88";
                    isStrokeOnly = true;
                    break;

                // Eye ("see", "look", "watch", "eyes")
                case "see":
                case "look":
                case "watch":
                case "eyes":
                    placeOnLeft = false;
                    aspectW = 1.25;
                    aspectH = 0.82;
                    pathData = "M4,50 C20,18 40,10 50,10 C60,10 80,18 96,50 C80,82 60,90 50,90 C40,90 20,82 4,50 Z M50,26 A24,24 0 1,0 50,74 A24,24 0 1,0 50,26 Z M50,38 A12,12 0 1,1 49.9,38 Z";
                    break;

                // Car ("cars", "car", "drive", "riding", "whip")
                case "cars":
                case "car":
                case "drive":
                case "whip":
                    placeOnLeft = true;
                    aspectW = 1.15;
                    aspectH = 0.85;
                    pathData = "M22,20 L78,20 L90,46 L96,52 L96,78 L84,78 L84,88 L70,88 L70,78 L30,78 L30,88 L16,88 L16,78 L4,78 L4,52 L10,46 Z M26,28 L18,46 L82,46 L74,28 Z M22,58 A7,7 0 1,0 22,72 A7,7 0 1,0 22,58 Z M78,58 A7,7 0 1,0 78,72 A7,7 0 1,0 78,58 Z";
                    break;

                // Play / Start triangle ("start", "play", "begin")
                case "start":
                case "play":
                case "begin":
                    placeOnLeft = true;
                    aspectW = 0.82;
                    aspectH = 0.82;
                    pathData = "M18,12 Q12,8 12,16 L12,84 Q12,92 18,88 L86,54 Q92,50 86,46 Z";
                    break;

                // Running figure with speed lines ("push", "run", "running", "go", "fast")
                case "push":
                case "run":
                case "running":
                case "fast":
                    placeOnLeft = false;
                    aspectW = 1.18;
                    aspectH = 0.92;
                    pathData = "M68,12 A9,9 0 1,1 67.9,12 Z M42,34 L62,28 L76,42 L88,36 L92,44 L74,52 L64,42 L56,56 L74,68 L70,90 L60,88 L64,72 L48,62 L36,84 L26,78 L42,52 L48,38 L36,44 L32,36 Z M4,34 L24,34 L24,40 L4,40 Z M8,52 L26,52 L26,58 L8,58 Z M2,70 L20,70 L20,76 L2,76 Z";
                    break;

                // Dice ("chances", "chance", "dice", "luck", "bet")
                case "chances":
                case "chance":
                case "dice":
                case "luck":
                    placeOnLeft = true;
                    aspectW = 1.05;
                    aspectH = 0.92;
                    pathData = "M18,18 L72,10 Q80,9 82,17 L90,70 Q91,78 83,80 L29,88 Q21,89 19,81 L11,28 Q10,20 18,18 Z M32,28 A5,5 0 1,0 32,38 A5,5 0 1,0 32,28 Z M64,24 A5,5 0 1,0 64,34 A5,5 0 1,0 64,24 Z M50,44 A5,5 0 1,0 50,54 A5,5 0 1,0 50,44 Z M36,64 A5,5 0 1,0 36,74 A5,5 0 1,0 36,64 Z M68,58 A5,5 0 1,0 68,68 A5,5 0 1,0 68,58 Z";
                    break;

                // Wind gust swirls ("blew", "blow", "wind", "air", "breeze")
                case "blew":
                case "blow":
                case "wind":
                case "air":
                    placeOnLeft = true;
                    aspectW = 1.10;
                    aspectH = 0.85;
                    pathData = "M6,34 L72,34 C82,34 88,26 88,18 C88,10 80,6 72,10 C66,13 66,20 70,22 M4,52 L84,52 C92,52 96,58 96,66 C96,74 88,80 80,76 M14,70 L62,70 C70,70 74,76 72,84 C70,90 62,92 56,88";
                    isStrokeOnly = true;
                    break;

                // Heart ("love", "heart")
                case "love":
                case "heart":
                    placeOnLeft = false;
                    aspectW = 1.0;
                    aspectH = 0.90;
                    pathData = "M50,88 C50,88 10,62 10,32 C10,16 22,6 35,6 C43,6 48,11 50,16 C52,11 57,6 65,6 C78,6 90,16 90,32 C90,62 50,88 50,88 Z";
                    break;

                // Fire ("fire", "lit", "burn", "hot")
                case "fire":
                case "lit":
                case "burn":
                case "hot":
                    placeOnLeft = false;
                    aspectW = 0.88;
                    aspectH = 1.0;
                    pathData = "M52,4 C56,24 40,34 44,50 C46,42 56,36 58,26 C76,42 86,58 82,76 C78,90 64,96 48,96 C30,96 16,84 16,66 C16,44 36,28 52,4 Z";
                    break;
            }

            iconBrush = new SolidColorBrush(iconColor);
            double iconSize = fontSize * 0.80;

            if (pathData != null)
            {
                var path = new Path
                {
                    Data = Geometry.Parse(pathData),
                    Stretch = Stretch.Uniform,
                    Width = iconSize * aspectW,
                    Height = iconSize * aspectH,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = placeOnLeft
                        ? new Thickness(0, 0, fontSize * 0.14, 0)
                        : new Thickness(fontSize * 0.14, 0, 0, 0)
                };

                if (isStrokeOnly)
                {
                    path.Stroke = iconBrush;
                    path.StrokeThickness = Math.Max(3.5, fontSize * 0.065);
                    path.StrokeStartLineCap = PenLineCap.Round;
                    path.StrokeEndLineCap = PenLineCap.Round;
                }
                else
                {
                    path.Fill = iconBrush;
                }

                return path;
            }

            return null;
        }

        #endregion

        #region Expressive Album-Themed Phrase Stage (Video Style)

        private void BuildPhraseScenes(TrackLyrics lyrics)
        {
            _phraseScenes.Clear();
            var lines = lyrics.Lines;
            if (lines == null || lines.Count == 0) return;

            for (int i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                if (line.IsGap || string.IsNullOrWhiteSpace(line.Text)) continue;

                TimeSpan effectiveEnd = line.EndTime;
                if (effectiveEnd <= line.StartTime)
                {
                    effectiveEnd = (i + 1 < lines.Count)
                        ? lines[i + 1].StartTime
                        : line.StartTime + TimeSpan.FromSeconds(4.0);
                    if (effectiveEnd <= line.StartTime)
                    {
                        effectiveEnd = line.StartTime + TimeSpan.FromSeconds(3.0);
                    }
                }

                var rawWords = (line.Words != null && line.Words.Count > 0)
                    ? line.Words
                    : CreateFallbackWords(line.Text, line.StartTime, line.EndTime);
                if (rawWords == null || rawWords.Count == 0) continue;

                bool hasRealWordSync = lyrics.HasWordSync &&
                    !(rawWords.Count == 1
                        ? (rawWords[0].StartTime == TimeSpan.Zero && line.StartTime > TimeSpan.FromSeconds(0.4))
                        : (rawWords[^1].StartTime <= rawWords[0].StartTime ||
                           (rawWords[0].StartTime == TimeSpan.Zero && line.StartTime > TimeSpan.FromSeconds(0.4))));

                var normalized = NormalizeWordTimings(rawWords, line.StartTime, effectiveEnd, !hasRealWordSync);
                var merged = MergeSplitSyllables(normalized);
                if (merged.Count == 0) continue;

                var chunks = SplitIntoSubChunks(merged, line.StartTime, effectiveEnd);
                foreach (var (chunkStart, chunkEnd, chunkWords) in chunks)
                {
                    _phraseScenes.Add(new PhraseScene
                    {
                        StartTime = chunkStart,
                        EndTime = chunkEnd,
                        Words = chunkWords,
                        HasWordSync = hasRealWordSync,
                        SourceLineIndex = i
                    });
                }
            }
        }

        private static List<LyricWord> NormalizeWordTimings(
            IReadOnlyList<LyricWord> rawWords,
            TimeSpan lineStart,
            TimeSpan lineEnd,
            bool synthesize)
        {
            var list = new List<LyricWord>(rawWords.Count);
            if (synthesize)
            {
                double totalSec = Math.Max(0.75, (lineEnd - lineStart).TotalSeconds);
                double totalWeight = 0.0;
                var weights = new double[rawWords.Count];
                for (int i = 0; i < rawWords.Count; i++)
                {
                    string cw = CleanPhraseWordText(rawWords[i].Text);
                    weights[i] = Math.Max(2.0, cw.Length + 1.5);
                    totalWeight += weights[i];
                }

                double acc = 0.0;
                for (int i = 0; i < rawWords.Count; i++)
                {
                    string cw = CleanPhraseWordText(rawWords[i].Text);
                    if (string.IsNullOrWhiteSpace(cw)) continue;
                    double f0 = acc / Math.Max(1.0, totalWeight);
                    acc += weights[i];
                    double f1 = acc / Math.Max(1.0, totalWeight);

                    list.Add(new LyricWord
                    {
                        Index = list.Count,
                        Text = cw,
                        StartTime = lineStart + TimeSpan.FromSeconds(totalSec * f0),
                        EndTime = lineStart + TimeSpan.FromSeconds(totalSec * f1)
                    });
                }
            }
            else
            {
                for (int i = 0; i < rawWords.Count; i++)
                {
                    string cw = CleanPhraseWordText(rawWords[i].Text);
                    if (string.IsNullOrWhiteSpace(cw)) continue;
                    list.Add(new LyricWord
                    {
                        Index = list.Count,
                        Text = cw,
                        StartTime = rawWords[i].StartTime,
                        EndTime = rawWords[i].EndTime > rawWords[i].StartTime
                            ? rawWords[i].EndTime
                            : rawWords[i].StartTime + TimeSpan.FromSeconds(0.35)
                    });
                }
            }
            return list;
        }

        // Pure suffix fragments (never precede as a separate word unless broken from a stem)
        private static readonly HashSet<string> TrueSuffixNonWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ly", "ing", "tion", "sion", "cious", "tial", "ment", "ness", "less", "able", "ible",
            "gize", "gizes", "tween", "ery", "tery", "apolo", "toge", "ther"
        };

        private static readonly HashSet<string> SplitCompoundWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "apolo", // intermediate join for "apol" + "o" -> "apolo" + "gize"
            "lonely", "only", "baby", "apologize", "apologizes", "wanna", "gonna", "gotta", "kinda", "sorta",
            "something", "someone", "somebody", "somehow", "somewhere", "sometimes",
            "nothing", "nobody", "nowhere",
            "everything", "everyone", "everybody", "everywhere", "everyday",
            "anything", "anyone", "anybody", "anywhere", "anyway",
            "between", "because", "before", "behind", "believe", "belong", "begin", "beside", "besides", "beyond", "become",
            "tonight", "today", "tomorrow", "together", "forever", "forget", "forgive", "without", "within",
            "myself", "yourself", "himself", "herself", "itself", "ourselves", "themselves",
            "away", "alone", "around", "again", "about", "alive", "almost", "already", "always", "until", "over", "under", "after",
            "inside", "outside", "into", "onto", "maybe", "calling", "falling", "waiting", "feeling", "thinking", "looking",
            "running", "coming", "going", "making", "taking", "giving", "trying", "crying", "dying", "lying", "flying"
        };

        private static List<LyricWord> MergeSplitSyllables(List<LyricWord> words)
        {
            if (words.Count <= 1) return words;

            var current = new List<LyricWord>(words.Count);
            foreach (var w in words)
            {
                current.Add(new LyricWord
                {
                    Index = w.Index,
                    Text = w.Text,
                    StartTime = w.StartTime,
                    EndTime = w.EndTime
                });
            }

            // Up to 2 merge passes handles 3-syllable splits like "apol" + "o" + "gize" -> "apolo" + "gize" -> "apologize"
            for (int pass = 0; pass < 2; pass++)
            {
                var next = new List<LyricWord>(current.Count);
                bool mergedAny = false;
                int i = 0;
                while (i < current.Count)
                {
                    if (i + 1 < current.Count && ShouldMergeTokens(current[i].Text, current[i + 1].Text))
                    {
                        var a = current[i];
                        var b = current[i + 1];
                        next.Add(new LyricWord
                        {
                            Index = next.Count,
                            Text = a.Text + b.Text,
                            StartTime = a.StartTime,
                            EndTime = b.EndTime > a.StartTime ? b.EndTime : a.EndTime
                        });
                        mergedAny = true;
                        i += 2;
                    }
                    else
                    {
                        var cur = current[i];
                        cur.Index = next.Count;
                        next.Add(cur);
                        i++;
                    }
                }
                current = next;
                if (!mergedAny) break;
            }

            return current;
        }

        private static bool ShouldMergeTokens(string aRaw, string bRaw)
        {
            if (string.IsNullOrEmpty(aRaw) || string.IsNullOrEmpty(bRaw)) return false;

            // Never merge across sentence/phrase punctuation attached to the first token (e.g. "night," + "baby")
            char lastCharA = aRaw[^1];
            if (lastCharA is ',' or '.' or '!' or '?' or ';' or ':') return false;

            string aCore = aRaw.Trim('\'', '(', ')');
            string bCore = bRaw.Trim(',', '.', '!', '?', ';', ':', '\'', '(', ')');
            if (aCore.Length < 2 || bCore.Length == 0) return false;

            // Only merge ASCII letter runs cleanly
            if (!IsAsciiLetters(aCore) || !IsAsciiLetters(bCore)) return false;

            string combined = aCore + bCore;
            if (SplitCompoundWords.Contains(combined)) return true;

            // Definite broken suffix fragments (e.g. "lone"+"ly", "apolo"+"gize", "be"+"tween", "ev"+"ery")
            if (TrueSuffixNonWords.Contains(bCore)) return true;
            if (string.Equals(aCore, "apol", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(aCore, "apolo", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return false;
        }

        private static bool IsAsciiLetters(string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '\'')) return false;
            }
            return true;
        }

        private static List<(TimeSpan Start, TimeSpan End, List<LyricWord> Words)> SplitIntoSubChunks(
            List<LyricWord> words,
            TimeSpan lineStart,
            TimeSpan lineEnd)
        {
            var chunks = new List<(TimeSpan, TimeSpan, List<LyricWord>)>();
            if (words.Count <= 5)
            {
                chunks.Add((lineStart, lineEnd, words));
                return chunks;
            }

            int idx = 0;
            while (idx < words.Count)
            {
                int remaining = words.Count - idx;
                if (remaining <= 5)
                {
                    var tail = words.GetRange(idx, remaining);
                    TimeSpan st = idx == 0 ? lineStart : tail[0].StartTime;
                    chunks.Add((st, lineEnd, tail));
                    break;
                }

                // Target 3-4 words (5 only if punctuation lands right there); never leave a 1-word orphan
                int take = Math.Min(4, remaining - 2);
                take = Math.Max(2, take);

                // Prefer breaking right after a comma / question / exclamation inside [idx+1 .. idx+4]
                for (int k = 1; k < Math.Min(5, remaining - 1); k++)
                {
                    string wt = words[idx + k].Text;
                    if (wt.EndsWith(",") || wt.EndsWith("?") || wt.EndsWith("!"))
                    {
                        take = k + 1;
                        break;
                    }
                }

                var sub = words.GetRange(idx, take);
                TimeSpan cStart = idx == 0 ? lineStart : sub[0].StartTime;
                TimeSpan cEnd = words[idx + take].StartTime;
                if (cEnd <= cStart) cEnd = sub[^1].EndTime;
                if (cEnd <= cStart) cEnd = cStart + TimeSpan.FromSeconds(0.5);

                chunks.Add((cStart, cEnd, sub));
                idx += take;
            }

            return chunks;
        }

        private void BuildPhraseLine(PhraseScene scene, int sceneIndex, bool isSequential, double stageW, double stageH)
        {
            _activeWordElements.Clear();
            _phraseWordAnims.Clear();
            _activeLineWords.Clear();
            _cameraCanvas.Children.Clear();
            ApplyActiveCanvasEffect();

            var cleaned = scene.Words;
            if (cleaned == null || cleaned.Count == 0) return;

            _activeLineWords.AddRange(cleaned);
            _currentSceneWordSynced = scene.HasWordSync;

            string combinedText = string.Join(" ", cleaned.Select(w => w.Text));
            uint lineSeed = _songSeed ^ KineticLayout.HashString(combinedText) ^ (uint)(sceneIndex * 2654435761u);
            _phraseStyleIndex = _activeTemplateChoice switch
            {
                KineticTemplate.Stack => 2,
                KineticTemplate.Slide => 1,
                KineticTemplate.Zoom => 0,
                KineticTemplate.Sticker => 0,
                _ => (int)(lineSeed % 3)
            };

            var roles = ClassifyPhraseRoles(cleaned, lineSeed);
            var rows = GroupPhraseRows(cleaned, roles);

            double baseFont = Math.Clamp(Math.Min(stageH * 0.115, stageW * 0.082), 34.0, 96.0);
            if (cleaned.Count <= 3) baseFont *= 1.10;

            var rowPanels = new List<(StackPanel Panel, double Width, double Height, double TiltDeg, double OffsetX)>(rows.Count);
            double maxRowW = 0.0;
            double totalH = 0.0;
            double rowGap = baseFont * 0.06;

            for (int r = 0; r < rows.Count; r++)
            {
                var rowIndices = rows[r];
                var rowStack = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };

                bool rowHasHero = rowIndices.Any(idx => roles[idx] == PhraseRole.Hero);
                bool isTopCurvedRow = (r == 0 && !rowHasHero && rowIndices.Count >= 2);

                for (int k = 0; k < rowIndices.Count; k++)
                {
                    int wIdx = rowIndices[k];
                    var lw = cleaned[wIdx];
                    PhraseRole role = roles[wIdx];

                    string styledText = FormatExpressiveWordText(lw.Text, role, wIdx, lineSeed);
                    double roleScale = role switch
                    {
                        PhraseRole.Hero => rowIndices.Count == 1 ? 1.24 : 1.12,
                        PhraseRole.Callout => 0.68,
                        _ => 0.56
                    };
                    double fontSize = baseFont * roleScale;

                    double approxEm = Math.Max(1.6, KineticLayout.VisualLength(styledText));
                    double maxWordFont = (stageW * 0.72) / (approxEm * 0.62);
                    fontSize = Math.Min(fontSize, maxWordFont);

                    Color wordColor = role switch
                    {
                        PhraseRole.Hero => _phrasePrimaryAccent,
                        PhraseRole.Callout => _phraseSecondaryAccent,
                        _ => _phraseInkColor
                    };

                    var textBrush = new SolidColorBrush(wordColor);

                    var tb = new TextBlock
                    {
                        Text = styledText,
                        FontFamily = new FontFamily("Segoe UI, Arial Rounded MT Bold, Helvetica Neue, Arial"),
                        FontWeight = role switch
                        {
                            PhraseRole.Hero => FontWeights.Black,
                            PhraseRole.Callout => FontWeights.Bold,
                            _ => FontWeights.SemiBold
                        },
                        FontSize = fontSize,
                        Foreground = textBrush,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(
                            fontSize * 0.11,
                            -fontSize * 0.08,
                            fontSize * 0.14,
                            -fontSize * 0.05)
                    };

                    // Subtle organic curve arc along top connector rows (like "Saw your" / "is this" in video)
                    double wordBaseTilt = 0.0;
                    double wordArcY = 0.0;
                    if (isTopCurvedRow)
                    {
                        double tNorm = rowIndices.Count <= 1 ? 0.0 : (k / (double)(rowIndices.Count - 1)) * 2.0 - 1.0; // -1..+1
                        wordBaseTilt = tNorm * 4.0;
                        wordArcY = (tNorm * tNorm - 0.5) * 8.0; // gentle arch peak in the middle
                    }
                    else if (role == PhraseRole.Hero && _phraseStyleIndex == 1)
                    {
                        wordBaseTilt = ((lineSeed & 1) == 0) ? -1.4 : 1.4;
                    }

                    var wScale = new ScaleTransform(0.64, 0.64);
                    var wRotate = new RotateTransform(wordBaseTilt);
                    var wTrans = new TranslateTransform(0, 14 + wordArcY);
                    var wGroup = new TransformGroup();
                    wGroup.Children.Add(wScale);
                    wGroup.Children.Add(wRotate);
                    wGroup.Children.Add(wTrans);
                    tb.RenderTransform = wGroup;
                    tb.RenderTransformOrigin = new Point(0.5, 0.5);

                    // Words start hidden/pop-ready except word 0 unless immediately in range
                    tb.Opacity = wIdx == 0 ? 1.0 : 0.0;

                    rowStack.Children.Add(tb);

                    _phraseWordAnims.Add(new PhraseWordAnim
                    {
                        Element = tb,
                        TextBrush = textBrush,
                        BadgeBrush = null,
                        Role = role,
                        IsBadge = false,
                        WordIndex = wIdx,
                        BaseArcY = wordArcY,
                        StartTime = lw.StartTime,
                        ScaleTransform = wScale,
                        TranslateTransform = wTrans,
                        PopSpring = KineticSpring.Create(wIdx == 0 ? 0.72 : 0.60, 410.0, 19.0)
                    });
                }

                rowStack.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                double rw = Math.Max(10.0, rowStack.DesiredSize.Width);
                double rh = Math.Max(10.0, rowStack.DesiredSize.Height);

                // Smooth cohesive row framing — avoid harsh zigzag angles
                double tiltDeg = _phraseStyleIndex switch
                {
                    0 => 0.0,
                    1 => r == 0 ? (((lineSeed & 1) == 0) ? -2.2 : 2.2) : 0.0,
                    _ => r == rows.Count - 1 ? 0.0 : (((lineSeed & 2) == 0) ? -1.8 : 1.8)
                };

                double offsetX = _phraseStyleIndex == 1 && r == 0
                    ? (((lineSeed & 4) == 0) ? -16.0 : 16.0)
                    : 0.0;

                rowPanels.Add((rowStack, rw, rh, tiltDeg, offsetX));
                maxRowW = Math.Max(maxRowW, rw + Math.Abs(offsetX) * 2.0);
                totalH += rh + (r > 0 ? rowGap : 0.0);
            }

            double fitScale = Math.Min(1.0, Math.Min(
                (stageW * 0.80) / Math.Max(1.0, maxRowW),
                (stageH * 0.66) / Math.Max(1.0, totalH)));

            double curY = (stageH - totalH * fitScale) * 0.5 - stageH * 0.06;
            for (int r = 0; r < rowPanels.Count; r++)
            {
                var (panel, rw, rh, tiltDeg, offsetX) = rowPanels[r];
                var rtg = new TransformGroup();
                rtg.Children.Add(new ScaleTransform(fitScale, fitScale));
                rtg.Children.Add(new RotateTransform(tiltDeg));
                panel.RenderTransform = rtg;
                panel.RenderTransformOrigin = new Point(0.5, 0.5);

                double left = (stageW - rw) * 0.5 + offsetX * fitScale;
                double top = curY + (rh * (fitScale - 1.0)) * 0.5;
                Canvas.SetLeft(panel, left);
                Canvas.SetTop(panel, top);
                _cameraCanvas.Children.Add(panel);

                curY += (rh + rowGap) * fitScale;
            }

            // High-energy whip transition matching reference video directional blur cuts
            if (isSequential)
            {
                int whipMode = (int)(lineSeed % 3);
                if (whipMode == 0)
                {
                    _whipXSpring = KineticSpring.Create(((sceneIndex % 2) == 0 ? 310.0 : -310.0), 290.0, 22.0);
                    _whipScaleSpring = KineticSpring.Create(0.95, 280.0, 22.0);
                    _whipRotSpring = KineticSpring.Create(((sceneIndex % 2) == 0 ? -2.4 : 2.4), 270.0, 22.0);
                }
                else if (whipMode == 1)
                {
                    _whipXSpring = KineticSpring.Create(((sceneIndex % 2) == 0 ? -220.0 : 220.0), 290.0, 22.0);
                    _whipScaleSpring = KineticSpring.Create(1.26, 290.0, 22.0);
                    _whipRotSpring = KineticSpring.Create(((sceneIndex % 2) == 0 ? 2.0 : -2.0), 270.0, 22.0);
                }
                else
                {
                    _whipXSpring = KineticSpring.Create(((sceneIndex % 2) == 0 ? 260.0 : -260.0), 290.0, 22.0);
                    _whipScaleSpring = KineticSpring.Create(1.12, 280.0, 22.0);
                    _whipRotSpring = KineticSpring.Create(0.0, 270.0, 22.0);
                }
            }
            else
            {
                _whipXSpring = KineticSpring.Create(0.0, 300.0, 23.0);
                _whipScaleSpring = KineticSpring.Create(0.86, 300.0, 22.0);
                _whipRotSpring = KineticSpring.Create(0.0, 270.0, 22.0);
            }
            _whipXSpring.Target = 0.0;
            _whipScaleSpring.Target = 1.0;
            _whipRotSpring.Target = 0.0;
        }

        private void UpdatePhraseAnimations(TimeSpan position, double dt, double stageW, double stageH, bool holdAtEnd)
        {
            // Subtle continuous cinematic zoom drift so held phrases still feel alive
            double zoomCreep = 1.0 + Math.Clamp(_lineElapsed * 0.018, 0.0, 0.055);
            _whipXSpring.Target = 0.0;
            _whipScaleSpring.Target = zoomCreep;
            _whipRotSpring.Target = Math.Sin(_ambientTime * 0.85) * 0.6;
            _whipXSpring.Update(dt);
            _whipScaleSpring.Update(dt);
            _whipRotSpring.Update(dt);

            _cameraTranslateTransform.X = _whipXSpring.Value + Math.Cos(_ambientTime * 0.7) * 1.8;
            _cameraTranslateTransform.Y = Math.Sin(_ambientTime * 0.95) * 2.2;
            _cameraScaleTransform.ScaleX = _whipScaleSpring.Value;
            _cameraScaleTransform.ScaleY = _whipScaleSpring.Value;
            _cameraRotateTransform.Angle = _whipRotSpring.Value;

            // Directional horizontal motion-blur smear during whip velocity (0 at rest for sharp text)
            if (_directionalBlurEffect != null)
            {
                double uvStreak = Math.Clamp(
                    Math.Abs(_whipXSpring.Velocity) * 0.000042 + Math.Abs(_whipScaleSpring.Velocity) * 0.012,
                    0.0,
                    0.068);
                _directionalBlurEffect.BlurAmount = uvStreak < 0.0012 ? 0.0 : uvStreak;
                _directionalBlurEffect.Angle = 0.0;
            }

            for (int i = 0; i < _phraseWordAnims.Count; i++)
            {
                var pw = _phraseWordAnims[i];
                bool isReached;
                if (holdAtEnd || pw.WordIndex == 0)
                {
                    isReached = true;
                }
                else if (_currentSceneWordSynced)
                {
                    isReached = (position - pw.StartTime).TotalSeconds >= -0.05;
                }
                else
                {
                    isReached = _lineElapsed >= pw.WordIndex * 0.11;
                }

                if (isReached)
                {
                    pw.PopSpring.Target = 1.0;
                    pw.PopSpring.Update(dt);

                    double sc = Math.Clamp(pw.PopSpring.Value, 0.55, 1.22);
                    pw.ScaleTransform.ScaleX = sc;
                    pw.ScaleTransform.ScaleY = sc;
                    pw.TranslateTransform.Y = Lerp(pw.TranslateTransform.Y, pw.BaseArcY, Math.Clamp(dt * 20.0, 0.20, 1.0));
                    pw.Element.Opacity = Lerp(pw.Element.Opacity, 1.0, Math.Clamp(dt * 24.0, 0.25, 1.0));
                }
                else
                {
                    pw.Element.Opacity = 0.0;
                    pw.ScaleTransform.ScaleX = 0.62;
                    pw.ScaleTransform.ScaleY = 0.62;
                    pw.TranslateTransform.Y = 14.0 + pw.BaseArcY;
                }
            }
        }

        private static string CleanPhraseWordText(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return "";
            return text.Trim().Trim('"', '“', '”');
        }

        private static List<PhraseRole> ClassifyPhraseRoles(List<LyricWord> words, uint seed)
        {
            var roles = new List<PhraseRole>(words.Count);
            for (int i = 0; i < words.Count; i++) roles.Add(PhraseRole.Ink);

            if (words.Count == 0) return roles;
            if (words.Count == 1)
            {
                roles[0] = PhraseRole.Hero;
                return roles;
            }

            // Pick 1 clear Hero anchor word (longest content word or punctuated end word)
            int heroIdx = -1;
            double bestHeroScore = -1.0;
            for (int i = 0; i < words.Count; i++)
            {
                string raw = words[i].Text;
                string core = raw.Trim(',', '.', '!', '?', ';', ':', '\'', '(', ')').ToLowerInvariant();
                if (string.IsNullOrEmpty(core)) continue;

                double score = core.Length;
                if (IsCommonFillerWord(core)) score *= 0.35;
                if (raw.EndsWith("?") || raw.EndsWith("!")) score += 4.5;
                else if (raw.EndsWith(",")) score += 2.2;
                if (i == words.Count - 1) score += 2.2;

                if (score > bestHeroScore)
                {
                    bestHeroScore = score;
                    heroIdx = i;
                }
            }

            if (heroIdx < 0) heroIdx = words.Count - 1;
            roles[heroIdx] = PhraseRole.Hero;

            // Pick 1 secondary Callout word on 3+ word scenes
            if (words.Count >= 3)
            {
                int calloutIdx = -1;
                double bestCallout = -1.0;
                for (int i = 0; i < words.Count; i++)
                {
                    if (i == heroIdx) continue;
                    string core = words[i].Text.Trim(',', '.', '!', '?', ';', ':', '(', ')').ToLowerInvariant();
                    double score = core.Length;
                    if (core is "can't" or "cant" or "don't" or "dont" or "won't" or "wont" or "who" or "what" or "why" or "when" or "all" or "never" or "always" or "his" or "her" or "this" or "not" or "no" or "loved" or "love" or "feel")
                    {
                        score += 5.0;
                    }
                    else if (IsCommonFillerWord(core))
                    {
                        score *= 0.3;
                    }

                    if (score > bestCallout)
                    {
                        bestCallout = score;
                        calloutIdx = i;
                    }
                }

                if (calloutIdx >= 0 && bestCallout >= 2.2)
                {
                    roles[calloutIdx] = PhraseRole.Callout;
                }
            }

            return roles;
        }

        private static bool IsCommonFillerWord(string lowerCore)
        {
            return lowerCore is "a" or "an" or "the" or "to" or "of" or "in" or "on" or "at" or "by" or "for"
                or "from" or "with" or "into" or "and" or "or" or "but" or "so" or "as" or "if" or "is"
                or "am" or "are" or "was" or "be" or "been" or "i" or "i'm" or "it" or "it's" or "me"
                or "my" or "we" or "you" or "your" or "you're" or "that" or "this" or "just" or "up"
                or "out" or "oh" or "ooh" or "ah" or "yeah";
        }

        private static string FormatExpressiveWordText(string text, PhraseRole role, int wordIdx, uint seed)
        {
            if (string.IsNullOrWhiteSpace(text)) return text;

            bool allAscii = true;
            int alphaCount = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c > 127) { allAscii = false; break; }
                if (char.IsLetter(c)) alphaCount++;
            }

            if (!allAscii || alphaCount < 3)
            {
                return role == PhraseRole.Hero ? text.ToUpperInvariant() : text;
            }

            if (role == PhraseRole.Hero)
            {
                bool endsWithPunch = text.EndsWith("?") || text.EndsWith("!") || text.EndsWith(",");
                bool useMixedCase = !endsWithPunch && alphaCount >= 5 && ((seed + (uint)wordIdx) % 2 == 1);
                return useMixedCase ? ApplyAlternatingCase(text) : text.ToUpperInvariant();
            }

            if (role == PhraseRole.Callout)
            {
                string lower = text.ToLowerInvariant();
                if (lower is "who" or "all" or "now" or "why") return text.ToUpperInvariant();
                return text;
            }

            return text;
        }

        private static string ApplyAlternatingCase(string text)
        {
            char[] chars = text.ToCharArray();
            bool upper = true;
            for (int i = 0; i < chars.Length; i++)
            {
                if (char.IsLetter(chars[i]))
                {
                    chars[i] = upper ? char.ToUpperInvariant(chars[i]) : char.ToLowerInvariant(chars[i]);
                    upper = !upper;
                }
            }
            return new string(chars);
        }

        private static List<List<int>> GroupPhraseRows(List<LyricWord> words, List<PhraseRole> roles)
        {
            var rows = new List<List<int>>();
            if (words.Count == 0) return rows;

            var current = new List<int>();
            int curChars = 0;

            for (int i = 0; i < words.Count; i++)
            {
                int wLen = words[i].Text.Length;
                bool isHero = roles[i] == PhraseRole.Hero;

                bool shouldBreak = current.Count > 0 && (
                    current.Count >= 3 ||
                    curChars + 1 + wLen > 12 ||
                    (isHero && current.Count >= 1 && curChars >= 4) ||
                    (i > 0 && roles[i - 1] == PhraseRole.Hero));

                if (shouldBreak)
                {
                    rows.Add(current);
                    current = new List<int>();
                    curChars = 0;
                }

                current.Add(i);
                curChars += (curChars > 0 ? 1 : 0) + wLen;
            }

            if (current.Count > 0) rows.Add(current);
            return rows;
        }

        #endregion

        #region Helpers & Internal Types

        private enum PhraseRole
        {
            Ink = 0,
            Callout = 1,
            Hero = 2
        }

        private sealed class PhraseScene
        {
            public TimeSpan StartTime { get; set; }
            public TimeSpan EndTime { get; set; }
            public List<LyricWord> Words { get; set; } = new List<LyricWord>();
            public bool HasWordSync { get; set; }
            public int SourceLineIndex { get; set; }
        }

        private sealed class PhraseWordAnim
        {
            public FrameworkElement Element { get; set; } = null!;
            public SolidColorBrush TextBrush { get; set; } = null!;
            public SolidColorBrush? BadgeBrush { get; set; }
            public PhraseRole Role { get; set; }
            public bool IsBadge { get; set; }
            public int WordIndex { get; set; }
            public double BaseArcY { get; set; }
            public TimeSpan StartTime { get; set; }
            public ScaleTransform ScaleTransform { get; set; } = null!;
            public TranslateTransform TranslateTransform { get; set; } = null!;
            public KineticSpring PopSpring;
        }

        private sealed class KineticWordElement
        {
            public FrameworkElement Container { get; set; } = null!;
            public Border BadgeBorder { get; set; } = null!;
            public TextBlock TextBlock { get; set; } = null!;
            public SolidColorBrush TextBrush { get; set; } = null!;
            public SolidColorBrush BoxBrush { get; set; } = null!;
            public SolidColorBrush? IconBrush { get; set; }
            public FrameworkElement? IconElement { get; set; }

            public double MeasuredWidth { get; set; }
            public double MeasuredHeight { get; set; }
            public double WidthFitRatio { get; set; } = 1.0;
            public double BaseTiltDeg { get; set; } = 0.0;

            public ScaleTransform ScaleTransform { get; set; } = null!;
            public TranslateTransform TranslateTransform { get; set; } = null!;
            public SkewTransform SkewTransform { get; set; } = null!;
            public RotateTransform RotateTransform { get; set; } = null!;
        }

        private List<LyricWord> CreateFallbackWords(string text, TimeSpan lineStart, TimeSpan lineEnd)
        {
            var list = new List<LyricWord>();
            if (string.IsNullOrWhiteSpace(text)) return list;
            var parts = text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            double span = Math.Max(0.1, (lineEnd - lineStart).TotalSeconds);
            for (int i = 0; i < parts.Length; i++)
            {
                list.Add(new LyricWord
                {
                    Index = i,
                    Text = parts[i],
                    StartTime = lineStart + TimeSpan.FromSeconds(span * i / parts.Length),
                    EndTime = lineStart + TimeSpan.FromSeconds(span * (i + 1) / parts.Length)
                });
            }
            return list;
        }

        private static double Lerp(double a, double b, double t)
        {
            return a + (b - a) * Math.Clamp(t, 0.0, 1.0);
        }

        private static Color LerpColor(Color a, Color b, double t)
        {
            t = Math.Clamp(t, 0.0, 1.0);
            return Color.FromArgb(
                (byte)Math.Round(a.A + (b.A - a.A) * t),
                (byte)Math.Round(a.R + (b.R - a.R) * t),
                (byte)Math.Round(a.G + (b.G - a.G) * t),
                (byte)Math.Round(a.B + (b.B - a.B) * t));
        }

        private static double SmoothStep(double edge0, double edge1, double x)
        {
            if (edge0 > edge1)
            {
                double tDesc = Math.Clamp((edge0 - x) / Math.Max(1e-4, edge0 - edge1), 0.0, 1.0);
                return tDesc * tDesc * (3.0 - 2.0 * tDesc);
            }
            double t = Math.Clamp((x - edge0) / Math.Max(1e-4, edge1 - edge0), 0.0, 1.0);
            return t * t * (3.0 - 2.0 * t);
        }

        #endregion
    }
}
