using System;
using System.Collections.Generic;
using Microsoft.UI.Text;
using Windows.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WinMonitor.Core;
using Windows.Foundation;
using Color = Windows.UI.Color;

namespace WinMonitor.UI
{
    /// <summary>A group of rows on the panel (CPU, GPU, ...).</summary>
    public sealed class GroupLayoutInfo
    {
        public string GroupName { get; }
        public string Label { get; set; } = "";
        public List<MetricItem> Items { get; }
        public GroupLayoutInfo(string name, List<MetricItem> items) { GroupName = name; Items = items; }
    }

    /// <summary>
    /// Draws the panel with WinUI elements. Layout maths ported from LiteMonitor's UILayout / UIRenderer
    /// (sizes in device-independent pixels; the theme's font sizes are points).
    /// </summary>
    internal sealed class PanelView
    {

        public Grid Root { get; } = new();
        private readonly Border _background = new();
        private readonly Canvas _canvas = new();
        private readonly Dictionary<MetricItem, ItemVisual> _visuals = new();
        private readonly Dictionary<uint, SolidColorBrush> _brushes = new();

        private sealed class ItemVisual
        {
            public TextBlock Label = null!;
            public TextBlock Value = null!;
            public Border? BarFill;
            public double BarWidth;
            public MetricRenderStyle Style;
        }

        public PanelView()
        {
            Root.Children.Add(_background);
            Root.Children.Add(_canvas);
            Root.HorizontalAlignment = HorizontalAlignment.Left;
            Root.VerticalAlignment = VerticalAlignment.Top;
        }

        private static Theme T => ThemeManager.Current;

        // ------------------------------------------------------------------ fonts & brushes
        private static double Pt(double pt) => Math.Max(1, pt * 96.0 / 72.0 * T.UserScale);
        private static int LineH(double pt) => (int)Math.Ceiling(Pt(pt) * 1.33);
        // GDI-style names that carry a weight ("Segoe UI Semibold") are split into family + weight for WinUI
        private static readonly (string Suffix, FontWeight Weight)[] WeightSuffixes =
        {
            (" Semibold", FontWeights.SemiBold), (" SemiBold", FontWeights.SemiBold), (" Semilight", FontWeights.SemiLight),
            (" Bold", FontWeights.Bold), (" Light", FontWeights.Light), (" Black", FontWeights.Black), (" Medium", FontWeights.Medium),
        };
        private readonly Dictionary<string, FontFamily> _families = new();

        private (FontFamily Family, FontWeight Weight) Font(bool value)
        {
            var f = (value && !string.IsNullOrWhiteSpace(T.Font.ValueFamily) ? T.Font.ValueFamily : T.Font.Family)?.Trim() ?? "";
            var w = T.Font.Bold ? FontWeights.Bold : FontWeights.Normal;
            foreach (var (suffix, weight) in WeightSuffixes)
            {
                if (!f.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) continue;
                f = f[..^suffix.Length];
                if (!T.Font.Bold || weight.Weight > w.Weight) w = weight;
                break;
            }
            string key = string.IsNullOrEmpty(f) ? "Segoe UI" : f + ", Segoe UI, Segoe UI Emoji";
            if (!_families.TryGetValue(key, out var fam)) _families[key] = fam = new FontFamily(key);
            return (fam, w);
        }

        private SolidColorBrush Brush(Color c)
        {
            uint k = ((uint)c.A << 24) | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;
            if (!_brushes.TryGetValue(k, out var b)) _brushes[k] = b = new SolidColorBrush(c);
            return b;
        }
        private SolidColorBrush Brush(string hex) => Brush(ThemeManager.ParseColor(hex));

        private TextBlock Text(string text, double pt, bool valueFont, Color color)
        {
            return new TextBlock
            {
                Text = text,
                FontFamily = Font(valueFont).Family,
                FontSize = Pt(pt),
                FontWeight = Font(valueFont).Weight,
                Foreground = Brush(color),
                TextWrapping = TextWrapping.NoWrap,
                IsColorFontEnabled = !Settings.Load().MonochromeEmoji,
                TextTrimming = TextTrimming.None,
                IsHitTestVisible = false,
            };
        }

        /// <summary>Places a text inside a rectangle with the given alignment (like TextRenderer's flags).</summary>
        private void Place(TextBlock tb, Rect r, HorizontalAlignment h, VerticalAlignment v)
        {
            var cell = new Grid { Width = Math.Max(0, r.Width), Height = Math.Max(0, r.Height), IsHitTestVisible = false };
            tb.HorizontalAlignment = h;
            tb.VerticalAlignment = v;
            cell.Children.Add(tb);
            Canvas.SetLeft(cell, r.X);
            Canvas.SetTop(cell, r.Y);
            _canvas.Children.Add(cell);
        }

        /// <summary>Drawn over Acrylic or Mica Alt: no panel fill, Windows 11 card surfaces and colours.</summary>
        public bool OnBackdrop { get; set; }
        private FluentPalette? _fluent;

        // normal bars use the Windows accent colour on Acrylic / Mica; warning and critical keep the theme's yellow and red
        private SolidColorBrush BarBrush(int state, Theme t) =>
            _fluent != null && state == MetricUtils.STATE_SAFE ? _fluent.Accent : Brush(UIUtils.GetStateColor(state, t, false));

        /// <summary>Windows 11 Fluent colours for content on Acrylic / Mica (card fill and stroke, text, dividers, bar track, accent).</summary>
        private sealed class FluentPalette
        {
            public SolidColorBrush Card = null!, CardStroke = null!, Divider = null!, BarTrack = null!, Accent = null!;
            public Color TextPrimary, TextSecondary;
            private static FluentPalette? _dark, _light;

            public static FluentPalette For(bool dark)
            {
                var cached = dark ? _dark : _light;
                var accent = AccentColor(dark);
                if (cached != null && cached.Accent.Color == accent) return cached;
                var p = dark
                    ? new FluentPalette
                    {
                        Card = new SolidColorBrush(Color.FromArgb(0x0D, 255, 255, 255)),
                        CardStroke = new SolidColorBrush(Color.FromArgb(0x19, 0, 0, 0)),
                        Divider = new SolidColorBrush(Color.FromArgb(0x15, 255, 255, 255)),
                        BarTrack = new SolidColorBrush(Color.FromArgb(0x29, 255, 255, 255)),
                        TextPrimary = Color.FromArgb(0xFF, 255, 255, 255),
                        TextSecondary = Color.FromArgb(0xC8, 255, 255, 255),
                    }
                    : new FluentPalette
                    {
                        Card = new SolidColorBrush(Color.FromArgb(0xB3, 255, 255, 255)),
                        CardStroke = new SolidColorBrush(Color.FromArgb(0x0F, 0, 0, 0)),
                        Divider = new SolidColorBrush(Color.FromArgb(0x0F, 0, 0, 0)),
                        BarTrack = new SolidColorBrush(Color.FromArgb(0x24, 0, 0, 0)),
                        TextPrimary = Color.FromArgb(0xE4, 0, 0, 0),
                        TextSecondary = Color.FromArgb(0x9E, 0, 0, 0),
                    };
                p.Accent = new SolidColorBrush(accent);
                if (dark) _dark = p; else _light = p;
                return p;
            }

            // the accent shade Windows uses for filled controls: lighter on dark, darker on light
            private static Color AccentColor(bool dark)
            {
                try
                {
                    var ui = new Windows.UI.ViewManagement.UISettings();
                    return ui.GetColorValue(dark ? Windows.UI.ViewManagement.UIColorType.AccentLight2 : Windows.UI.ViewManagement.UIColorType.AccentDark1);
                }
                catch { return dark ? Color.FromArgb(255, 0x60, 0xCD, 0xFF) : Color.FromArgb(255, 0x00, 0x5F, 0xB8); }
            }
        }

        private Border Box(Rect r, double radius, SolidColorBrush fill)
        {
            var b = new Border
            {
                Width = Math.Max(0, r.Width),
                Height = Math.Max(0, r.Height),
                CornerRadius = new CornerRadius(Math.Max(0, Math.Min(radius, Math.Min(r.Width, r.Height) / 2))),
                Background = fill,
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(b, r.X);
            Canvas.SetTop(b, r.Y);
            _canvas.Children.Add(b);
            return b;
        }

        private void Reset(double w, double h)
        {
            _canvas.Children.Clear();
            _visuals.Clear();
            _background.Width = w;
            _background.Height = h;
            _background.CornerRadius = new CornerRadius(Math.Max(0, T.Layout.CornerRadius));
            _background.Background = OnBackdrop ? new SolidColorBrush(Microsoft.UI.Colors.Transparent) : Brush(T.Color.Background);   // the backdrop shows through
            Root.Width = _canvas.Width = w;
            Root.Height = _canvas.Height = h;
        }

        // ------------------------------------------------------------------ vertical panel
        /// <summary>
        /// Lays out and draws the panel in the Windows 11 Quick Settings style: one surface, a section per
        /// category (bold name, full-width divider between sections), each row its own rounded card with the
        /// name on top and a slider-like bar with the value beside it. Returns the size in DIPs.
        /// </summary>
        public Size BuildVertical(List<GroupLayoutInfo> groups, bool showTitle, string title)
        {
            var t = T;
            var L = t.Layout;
            float s = L.LayoutScale <= 0 ? 1f : L.LayoutScale;
            double W = Settings.Load().PanelWidth * Settings.Load().UIScale;   // exact, decimals kept
            double pad = 8 * s;                 // cards inset from the panel edge
            double cardPad = 10 * s;            // text inset inside a card
            double cardGap = 3 * s;
            double radius = 5 * s;
            double headerH = 24 * s;
            double sectionTop = 8 * s;
            double sectionBottom = 8 * s;       // space under a category before the divider
            double vPad = Math.Clamp(Settings.Load().RowPadding, 0, 40) * s;   // space above and below a row's content (Settings > Panel)
            double barRowH = vPad * 2 + 28 * s, textRowH = vPad * 2 + 20 * s, twoRowH = vPad * 2 + 36 * s;
            double barH = Math.Max(3, 4 * s);
            double cardW = W - pad * 2;
            bool hasTitle = showTitle && !string.IsNullOrEmpty(title);

            double y = 4 * s;
            var titleRect = Rect.Empty;
            if (hasTitle)
            {
                titleRect = new Rect(pad + 4 * s, y + 8 * s, cardW, LineH(t.Font.Title) + 4 * s);
                y += titleRect.Height + 12 * s;
            }

            // pass 1: layout
            var dividers = new List<double>();
            var headers = new List<(Rect rect, GroupLayoutInfo g)>();
            var cards = new List<Rect>();
            var itemRects = new Dictionary<MetricItem, (Rect label, Rect value, Rect bar)>();
            for (int gi = 0; gi < groups.Count; gi++)
            {
                var g = groups[gi];
                if (gi > 0 || hasTitle) { dividers.Add(y); y += 1; }
                y += sectionTop;
                headers.Add((new Rect(pad + 4 * s, y, cardW, headerH), g));
                y += headerH;

                bool twoCol = g.GroupName is "NET" or "DISK" or "DATA";
                if (twoCol)
                {
                    for (int i = 0; i < g.Items.Count; i += 2)
                    {
                        int n = Math.Min(2, g.Items.Count - i);
                        cards.Add(new Rect(pad, y, cardW, twoRowH));
                        double colW = (double)cardW / n;
                        for (int c = 0; c < n; c++)
                        {
                            var it = g.Items[i + c];
                            it.Style = MetricRenderStyle.TwoColumn;
                            double cx = pad + colW * c;
                            itemRects[it] = (new Rect(cx, y + vPad, colW, 18 * s), new Rect(cx, y + vPad + 16 * s, colW, 20 * s), Rect.Empty);
                        }
                        y += twoRowH + cardGap;
                    }
                }
                else
                {
                    foreach (var it in g.Items)
                    {
                        it.Style = MetricRenderStyle.StandardBar;
                        bool withBar = it.BoundConfig == null || (it.BoundConfig.ShowBar && it.BoundConfig.HasBar);
                        double h = withBar ? barRowH : textRowH;
                        cards.Add(new Rect(pad, y, cardW, h));
                        if (withBar)
                        {
                            // name and value share the top line; the bar runs the full card width under them,
                            // so it stays long even on a narrow panel
                            var label = new Rect(pad + cardPad, y + vPad, cardW - cardPad * 2, 20 * s);
                            var value = label;
                            var bar = new Rect(pad + cardPad, y + vPad + 22 * s, Math.Max(0, cardW - cardPad * 2), barH);
                            itemRects[it] = (label, value, bar);
                        }
                        else
                        {
                            var line = new Rect(pad + cardPad, y, cardW - cardPad * 2, h);
                            itemRects[it] = (line, line, Rect.Empty);
                        }
                        y += h + cardGap;
                    }
                }
                y -= cardGap;
                y += Math.Max(4 * s, sectionBottom);
            }
            double height = Math.Ceiling(y + 4 * s);

            // colours: Windows 11 Fluent tokens on Mica / Acrylic, the theme's own colours on a solid panel
            var gb = ThemeManager.ParseColor(t.Color.GroupBackground);
            bool darkTheme = (gb.R + gb.G + gb.B) / 3 < 128;
            _fluent = OnBackdrop ? FluentPalette.For(darkTheme) : null;
            var cardFill = _fluent?.Card ?? Brush(t.Color.GroupBackground);
            var primary = _fluent?.TextPrimary ?? ThemeManager.ParseColor(t.Color.TextPrimary);
            var secondary = _fluent?.TextSecondary ?? Color.FromArgb(0xCC, primary.R, primary.G, primary.B);
            var bb = ThemeManager.ParseColor(t.Color.BarBackground);
            var divider = _fluent?.Divider ?? Brush(Color.FromArgb(160, bb.R, bb.G, bb.B));
            var track = _fluent?.BarTrack ?? Brush(t.Color.BarBackground);

            // pass 2: draw
            Reset(W, height);
            if (hasTitle)
                Place(Text(title, t.Font.Title, false, _fluent?.TextPrimary ?? ThemeManager.ParseColor(t.Color.TextTitle)), titleRect, HorizontalAlignment.Left, VerticalAlignment.Center);
            foreach (double dy in dividers) Box(new Rect(0, dy, W, 1), 0, divider);
            foreach (var (rect, g) in headers)
                Place(Text(string.IsNullOrEmpty(g.Label) ? g.GroupName : g.Label, t.Font.Group * 1.12, true, primary), rect, HorizontalAlignment.Left, VerticalAlignment.Center);
            foreach (var c in cards)
            {
                var card = Box(c, radius, cardFill);
                if (_fluent != null) { card.BorderBrush = _fluent.CardStroke; card.BorderThickness = new Thickness(1); }
            }
            bool narrow = W < 240 * s;
            foreach (var g in groups)
                foreach (var it in g.Items)
                {
                    if (!itemRects.TryGetValue(it, out var r)) continue;
                    var v = new ItemVisual { Style = it.Style };
                    string label = string.IsNullOrEmpty(it.Label) ? it.Key : it.Label;
                    var stateColor = it.GetTextColor(t);
                    if (it.Style == MetricRenderStyle.TwoColumn)
                    {
                        v.Label = Text(label, t.Font.Item, false, secondary);
                        v.Value = Text(it.GetFormattedText(narrow), t.Font.Value, true, stateColor);
                        Place(v.Label, r.label, HorizontalAlignment.Center, VerticalAlignment.Center);
                        Place(v.Value, r.value, HorizontalAlignment.Center, VerticalAlignment.Center);
                    }
                    else
                    {
                        v.Label = Text(label, t.Font.Item, false, primary);
                        v.Value = Text(it.GetFormattedText(false), t.Font.Value, true, stateColor);
                        Place(v.Label, r.label, HorizontalAlignment.Left, VerticalAlignment.Center);
                        Place(v.Value, r.value, HorizontalAlignment.Right, VerticalAlignment.Center);
                        if (!r.bar.IsEmpty && r.bar.Width > 0)
                        {
                            Box(r.bar, r.bar.Height / 2, track);
                            v.BarWidth = r.bar.Width;
                            v.BarFill = Box(new Rect(r.bar.X, r.bar.Y, 0, r.bar.Height), r.bar.Height / 2, BarBrush(it.CachedColorState, t));
                        }
                    }
                    _visuals[it] = v;
                }
            Update();
            return new Size(W, height);
        }

        // ------------------------------------------------------------------ per-tick update
        public void Update()
        {
            var t = T;
            bool narrow = t.Layout.Width < 240 * (t.Layout.LayoutScale <= 0 ? 1 : t.Layout.LayoutScale);
            foreach (var (it, v) in _visuals)
            {
                string text = it.Style == MetricRenderStyle.TwoColumn ? it.GetFormattedText(narrow) : it.GetFormattedText(false);
                if (v.Value.Text != text) v.Value.Text = text;
                var b = Brush(it.GetTextColor(t));
                if (!ReferenceEquals(v.Value.Foreground, b)) v.Value.Foreground = b;

                string label = string.IsNullOrEmpty(it.Label) ? it.Key : it.Label;
                if (v.Label.Text != label) v.Label.Text = label;

                if (v.BarFill != null)
                {
                    double pct = it.CachedPercent;
                    double w = v.BarWidth * pct;
                    if (w < 1 && pct > 0) w = 1;
                    v.BarFill.Width = Math.Max(0, w);
                    v.BarFill.CornerRadius = new CornerRadius(Math.Min(v.BarFill.Height / 2, w / 2));
                    var bb = BarBrush(it.CachedColorState, t);
                    if (!ReferenceEquals(v.BarFill.Background, bb)) v.BarFill.Background = bb;
                }
            }
        }
    }
}
