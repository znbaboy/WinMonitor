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

        /// <summary>Drawn over Mica Alt: no panel fill, Windows 11 card surfaces and colours.</summary>
        public bool OnMica { get; set; }
        private MicaPalette? _mica;

        // safe bars use the Windows accent colour on Mica; warning and critical keep the theme's yellow and red
        private SolidColorBrush BarBrush(int state, Theme t) =>
            _mica != null && state == MetricUtils.STATE_SAFE ? _mica.Accent : Brush(UIUtils.GetStateColor(state, t, false));

        /// <summary>Windows 11 Fluent colours for content on Mica (card fill and stroke, text, dividers, bar track, accent).</summary>
        private sealed class MicaPalette
        {
            public SolidColorBrush Card = null!, CardStroke = null!, Divider = null!, BarTrack = null!, Accent = null!;
            public Color TextPrimary, TextSecondary;
            private static MicaPalette? _dark, _light;

            public static MicaPalette For(bool dark)
            {
                var cached = dark ? _dark : _light;
                var accent = AccentColor(dark);
                if (cached != null && cached.Accent.Color == accent) return cached;
                var p = dark
                    ? new MicaPalette
                    {
                        Card = new SolidColorBrush(Color.FromArgb(0x0D, 255, 255, 255)),
                        CardStroke = new SolidColorBrush(Color.FromArgb(0x19, 0, 0, 0)),
                        Divider = new SolidColorBrush(Color.FromArgb(0x15, 255, 255, 255)),
                        BarTrack = new SolidColorBrush(Color.FromArgb(0x29, 255, 255, 255)),
                        TextPrimary = Color.FromArgb(0xFF, 255, 255, 255),
                        TextSecondary = Color.FromArgb(0xC8, 255, 255, 255),
                    }
                    : new MicaPalette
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
            _background.Background = OnMica ? new SolidColorBrush(Microsoft.UI.Colors.Transparent) : Brush(T.Color.Background);   // Mica shows through
            Root.Width = _canvas.Width = w;
            Root.Height = _canvas.Height = h;
        }

        // ------------------------------------------------------------------ vertical panel
        /// <summary>Lays out and draws the panel. Returns its size in DIPs.</summary>
        public Size BuildVertical(List<GroupLayoutInfo> groups, bool showTitle, string title)
        {
            var t = T;
            var L = t.Layout;
            float s = L.LayoutScale <= 0 ? 1f : L.LayoutScale;

            int innerPad = Math.Max((int)(12 * s), L.GroupPadding), innerPadTotal = innerPad * 2;
            int barMinH = (int)(4 * s);
            int x = L.Padding - 1;   // LiteMonitor's visual compensation
            int y = L.Padding;
            int w = L.Width - L.Padding * 2;
            int rowH = L.RowHeight;
            // clean layout: the category name inside its card, then rows of text with a thin bar right under
            int textH = (int)(rowH * 0.50);                         // a row's text line
            int barH = Math.Max((int)(3 * s), (int)(rowH * 0.11));  // thin bar under the text
            int barGap = Math.Max(2, (int)(3 * s));
            int rowGap = Math.Max(4, (int)(rowH * 0.24));           // the same gap after every row
            int groupLineH = LineH(t.Font.Group);
            int headerGap = (int)(7 * s);                           // space above and below the divider
            int headerH = groupLineH + headerGap * 2 + 1;           // category name, divider, then the rows
            int cardGap = (int)(Math.Clamp(Settings.Load().CategorySpacing, 0, 200) * s) + L.GroupBottom;   // Settings > Panel
            bool hasTitle = showTitle && !string.IsNullOrEmpty(title);

            if (hasTitle) y += rowH + L.Padding;

            // pass 1: layout
            var groupRects = new List<Rect>();
            var itemRects = new Dictionary<MetricItem, (Rect label, Rect value, Rect bar, Rect bounds)>();
            for (int idx = 0; idx < groups.Count; idx++)
            {
                var g = groups[idx];
                bool twoCol = g.GroupName is "NET" or "DISK" or "DATA";
                int gp = L.GroupPadding;
                int itemY = y + gp + headerH;
                if (twoCol) itemY += L.ItemGap / 2;
                int startY = itemY;
                var buffer = new List<MetricItem>();
                int lastGap = 0;

                void Flush()
                {
                    if (buffer.Count == 0) return;
                    int colW = w / 2;
                    for (int i = 0; i < buffer.Count; i++)
                    {
                        var it = buffer[i];
                        it.Style = MetricRenderStyle.TwoColumn;
                        int ix = i == 0 ? x : x + colW;
                        int half = rowH / 2;
                        itemRects[it] = (new Rect(ix, itemY, colW, half), new Rect(ix, itemY + half, colW, rowH - half), Rect.Empty, new Rect(ix, itemY, colW, rowH));
                    }
                    itemY += rowH + L.ItemGap;
                    buffer.Clear();
                }

                foreach (var it in g.Items)
                {
                    if (twoCol)
                    {
                        buffer.Add(it);
                        if (buffer.Count >= 2) Flush();
                    }
                    else
                    {
                        // text line, then the bar hugging it; every row is followed by the same gap,
                        // so rows with and without a bar space out evenly
                        Flush();
                        it.Style = MetricRenderStyle.StandardBar;
                        bool withBar = it.BoundConfig == null || (it.BoundConfig.ShowBar && it.BoundConfig.HasBar);
                        int h = withBar ? textH + barGap + barH : textH;
                        var top = new Rect(x + innerPad, itemY, w - innerPadTotal, textH);
                        var bar = withBar ? new Rect(top.X, itemY + textH + barGap, top.Width, barH) : Rect.Empty;
                        itemRects[it] = (top, top, bar, new Rect(x, itemY, w, h));
                        itemY += h + rowGap;
                        lastGap = rowGap;
                    }
                }
                Flush();

                int content = itemY - startY;
                if (!twoCol && content > 0) content -= lastGap;
                int groupH = gp * 2 + headerH + content;
                groupRects.Add(new Rect(x, y, w, groupH));
                y += idx < groups.Count - 1 ? groupH + cardGap : groupH;
            }
            int height = y + L.Padding;

            // pass 2: draw
            Reset(L.Width, height);
            if (hasTitle)
            {
                var tr = new Rect(L.Padding, L.Padding, L.Width - L.Padding * 2, LineH(t.Font.Title) + (int)(4 * s));
                Place(Text(title, t.Font.Title, false, ThemeManager.ParseColor(t.Color.TextTitle)), tr, HorizontalAlignment.Left, VerticalAlignment.Center);
            }

            var gb = ThemeManager.ParseColor(t.Color.GroupBackground);
            bool darkTheme = (gb.R + gb.G + gb.B) / 3 < 128;
            _mica = OnMica ? MicaPalette.For(darkTheme) : null;
            var groupBg = _mica?.Card ?? Brush(t.Color.GroupBackground);
            var primary = _mica?.TextPrimary ?? ThemeManager.ParseColor(t.Color.TextPrimary);
            var labelColor = _mica?.TextSecondary ?? Color.FromArgb(0xCC, primary.R, primary.G, primary.B);   // names a step quieter than values
            var barBg = _mica?.BarTrack ?? Brush(t.Color.BarBackground);
            bool narrow = L.Width < 240 * s;
            for (int gi = 0; gi < groups.Count; gi++)
            {
                var g = groups[gi];
                var gr = groupRects[gi];
                var card = Box(gr, L.GroupRadius, groupBg);
                if (_mica != null) { card.BorderBrush = _mica.CardStroke; card.BorderThickness = new Thickness(1); }

                int gp = L.GroupPadding;
                var rt = new Rect(gr.X + innerPad, gr.Y + gp, Math.Max(0, gr.Width - innerPadTotal), groupLineH);
                var div = ThemeManager.ParseColor(t.Color.BarBackground);   // hairline under the category name
                Box(new Rect(rt.X, rt.Y + groupLineH + headerGap, rt.Width, 1), 0, _mica?.Divider ?? Brush(Color.FromArgb(160, div.R, div.G, div.B)));
                Place(Text(string.IsNullOrEmpty(g.Label) ? g.GroupName : g.Label, t.Font.Group, false, _mica?.TextSecondary ?? ThemeManager.ParseColor(t.Color.TextGroup)),
                      rt, HorizontalAlignment.Left, VerticalAlignment.Center);

                for (int i = 0; i < g.Items.Count; i++)
                {
                    var it = g.Items[i];
                    if (!itemRects.TryGetValue(it, out var r)) continue;
                    var v = new ItemVisual { Style = it.Style };
                    string label = string.IsNullOrEmpty(it.Label) ? it.Key : it.Label;
                    var stateColor = it.GetTextColor(t);

                    switch (it.Style)
                    {
                        case MetricRenderStyle.TwoColumn:
                            v.Label = Text(label, t.Font.Item, false, labelColor);
                            v.Value = Text(it.GetFormattedText(narrow), t.Font.Value, true, stateColor);
                            Place(v.Label, r.label, HorizontalAlignment.Center, VerticalAlignment.Top);
                            Place(v.Value, r.value, HorizontalAlignment.Center, VerticalAlignment.Bottom);
                            break;

                        case MetricRenderStyle.TextOnly:
                            v.Label = Text(label, t.Font.Item, false, primary);
                            v.Value = Text(it.GetFormattedText(false), t.Font.Item, false, stateColor);
                            Place(v.Label, r.label, HorizontalAlignment.Left, VerticalAlignment.Center);
                            Place(v.Value, r.value, HorizontalAlignment.Right, VerticalAlignment.Center);
                            if (i < g.Items.Count - 1)   // divider line, except under the last row
                            {
                                var bb = ThemeManager.ParseColor(t.Color.BarBackground);
                                Box(new Rect(r.bounds.X + 5, r.bounds.Y + r.bounds.Height - 1, Math.Max(0, r.bounds.Width - 10), 1), 0,
                                    Brush(Color.FromArgb(100, bb.R, bb.G, bb.B)));
                            }
                            break;

                        default:
                            v.Label = Text(label, t.Font.Item, false, labelColor);
                            v.Value = Text(it.GetFormattedText(false), t.Font.Value, true, stateColor);
                            Place(v.Label, r.label, HorizontalAlignment.Left, VerticalAlignment.Center);
                            Place(v.Value, r.value, HorizontalAlignment.Right, VerticalAlignment.Center);
                            if (!r.bar.IsEmpty && r.bar.Width > 0 && r.bar.Height > 0)
                            {
                                Box(r.bar, r.bar.Height / 2, barBg);
                                v.BarWidth = r.bar.Width;
                                v.BarFill = Box(new Rect(r.bar.X, r.bar.Y, 0, r.bar.Height), r.bar.Height / 2, BarBrush(it.CachedColorState, t));
                            }
                            break;
                    }
                    _visuals[it] = v;
                }
            }
            Update();
            return new Size(L.Width, height);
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
