using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using PcmSuite.Tuner.UI.ViewModels;

namespace PcmSuite.Tuner.UI.Services;

/// <summary>Draws 2D line, 3D surface, and compare charts for a table document onto a canvas.</summary>
public static class ChartRenderer
{
    private static readonly IBrush[] SeriesPalette =
    {
        new SolidColorBrush(Color.FromRgb(53, 214, 232)),
        new SolidColorBrush(Color.FromRgb(255, 122, 41)),
        new SolidColorBrush(Color.FromRgb(70, 211, 154)),
        new SolidColorBrush(Color.FromRgb(245, 185, 66)),
        new SolidColorBrush(Color.FromRgb(180, 140, 255)),
        new SolidColorBrush(Color.FromRgb(255, 93, 115)),
        new SolidColorBrush(Color.FromRgb(126, 200, 255)),
        new SolidColorBrush(Color.FromRgb(214, 217, 224)),
    };
    private static readonly IBrush GridBrush = new SolidColorBrush(Color.FromRgb(30, 41, 59));
    private static readonly IBrush TextBrush = new SolidColorBrush(Color.FromRgb(148, 163, 184));
    private static readonly IBrush CurrentBrush = new SolidColorBrush(Color.FromRgb(53, 214, 232));
    private static readonly IBrush CompareBrush = new SolidColorBrush(Color.FromRgb(255, 122, 41));
    private static readonly IBrush SurfaceStroke = new SolidColorBrush(Color.FromArgb(90, 13, 18, 26));

    /// <summary>Renders the chart matching the document's selected view at its current size.</summary>
    public static void Render(Avalonia.Controls.Canvas canvas, TableDocumentViewModel doc)
    {
        canvas.Children.Clear();
        var width = canvas.Bounds.Width;
        var height = canvas.Bounds.Height;
        if (width < 60 || height < 60) return;
        Render(canvas, doc, width, height);
    }

    /// <summary>Renders at an explicit size (used by tests and layout fallbacks).</summary>
    public static void Render(Avalonia.Controls.Canvas canvas, TableDocumentViewModel doc, double width, double height)
    {
        canvas.Children.Clear();
        switch (doc.SelectedView)
        {
            case "2D Chart":
                RenderLineChart(canvas, doc, width, height, includeCompare: false);
                break;
            case "3D Surface":
                RenderSurface(canvas, doc, width, height);
                break;
            case "Compare":
                RenderLineChart(canvas, doc, width, height, includeCompare: true);
                break;
            default:
                return;
        }
    }

    private static void RenderLineChart(Avalonia.Controls.Canvas canvas, TableDocumentViewModel doc,
        double width, double height, bool includeCompare)
    {
        const double left = 62, top = 22, right = 24, bottom = 46;
        var plotWidth = width - left - right;
        var plotHeight = height - top - bottom;
        if (plotWidth < 24 || plotHeight < 24) return;

        var values = doc.Table.Values;
        var rows = doc.Table.RowCount;
        var columns = doc.Table.ColumnCount;
        var compare = includeCompare ? doc.CompareValues : null;

        var min = double.MaxValue;
        var max = double.MinValue;
        for (var r = 0; r < rows; r++)
        for (var c = 0; c < columns; c++)
        {
            min = Math.Min(min, values[r, c]);
            max = Math.Max(max, values[r, c]);
            if (compare != null)
            {
                min = Math.Min(min, compare[r, c]);
                max = Math.Max(max, compare[r, c]);
            }
        }
        if (max - min < 0.000001) { min -= 1; max += 1; }
        var span = max - min;

        double X(int c) => columns <= 1 ? left + plotWidth / 2 : left + plotWidth * c / (columns - 1);
        double Y(double v) => top + plotHeight - (v - min) / span * plotHeight;

        for (var i = 0; i <= 4; i++)
        {
            var v = min + span * i / 4;
            var y = Y(v);
            AddLine(canvas, left, y, left + plotWidth, y, GridBrush, 1);
            var label = v.ToString("0.##");
            AddLabel(canvas, left - 14 - label.Length * 5.4, y - 6, label);
        }
        AddLine(canvas, left, top + plotHeight, left + plotWidth, top + plotHeight, GridBrush, 1);

        var tickCount = Math.Min(columns, 8);
        for (var t = 0; t < tickCount; t++)
        {
            var c = tickCount == 1 ? 0 : (int)Math.Round((columns - 1) * t / (double)(tickCount - 1));
            var label = c < doc.XAxisLabels.Count ? doc.XAxisLabels[c] : c.ToString();
            AddLabel(canvas, X(c) - label.Length * 2.7, top + plotHeight + 9, label);
        }

        AddLabel(canvas, 8, top - 16,
            string.IsNullOrWhiteSpace(doc.Units) ? "VALUE" : doc.Units!.ToUpperInvariant());

        if (includeCompare && compare == null)
        {
            var hint = new TextBlock
            {
                Text = "No compare data loaded — use Tools ▸ Compare Tune Files to load a comparison calibration.",
                FontSize = 13,
                Foreground = TextBrush,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                Width = Math.Min(560, width - 60)
            };
            Avalonia.Controls.Canvas.SetLeft(hint, (width - hint.Width) / 2);
            Avalonia.Controls.Canvas.SetTop(hint, height / 2 - 10);
            canvas.Children.Add(hint);
            return;
        }

        var thickness = rows > 24 ? 1.1 : 1.7;
        if (includeCompare)
        {
            for (var r = 0; r < rows; r++)
            {
                var currentPoints = new List<Point>();
                var comparePoints = new List<Point>();
                for (var c = 0; c < columns; c++)
                {
                    currentPoints.Add(new Point(X(c), Y(values[r, c])));
                    comparePoints.Add(new Point(X(c), Y(compare![r, c])));
                }
                canvas.Children.Add(new Polyline
                {
                    Points = comparePoints,
                    Stroke = CompareBrush,
                    StrokeThickness = 1.2,
                    StrokeDashArray = new Avalonia.Collections.AvaloniaList<double> { 3, 3 },
                    Opacity = 0.8
                });
                canvas.Children.Add(new Polyline
                {
                    Points = currentPoints,
                    Stroke = CurrentBrush,
                    StrokeThickness = thickness,
                    Opacity = 0.85
                });
            }

            AddLine(canvas, width - right - 150, top + 4, width - right - 132, top + 4, CurrentBrush, 2);
            AddLabel(canvas, width - right - 128, top - 3, "current");
            AddLine(canvas, width - right - 78, top + 4, width - right - 60, top + 4, CompareBrush, 2);
            AddLabel(canvas, width - right - 56, top - 3, "compare");
            return;
        }

        for (var r = 0; r < rows; r++)
        {
            var brush = SeriesPalette[r % SeriesPalette.Length];
            var points = new List<Point>();
            for (var c = 0; c < columns; c++)
                points.Add(new Point(X(c), Y(values[r, c])));

            canvas.Children.Add(new Polyline { Points = points, Stroke = brush, StrokeThickness = thickness });

            if (rows <= 3 && columns <= 40)
                foreach (var point in points)
                    canvas.Children.Add(new Ellipse
                    {
                        Width = 4,
                        Height = 4,
                        Fill = brush,
                        [Avalonia.Controls.Canvas.LeftProperty] = point.X - 2,
                        [Avalonia.Controls.Canvas.TopProperty] = point.Y - 2
                    });
        }

        if (rows <= 8)
        {
            var legendY = top + plotHeight + 22;
            for (var r = 0; r < rows && r < 6; r++)
            {
                var label = r < doc.YAxisLabels.Count ? doc.YAxisLabels[r] : r.ToString();
                var lx = left + r * 110;
                AddLine(canvas, lx, legendY + 4, lx + 18, legendY + 4,
                    SeriesPalette[r % SeriesPalette.Length], 2);
                AddLabel(canvas, lx + 24, legendY, label);
            }
        }
    }

    // Same oblique projection as PcmTuner's 3D view: columns run right, rows run back and left, values run up.
    private static void RenderSurface(Avalonia.Controls.Canvas canvas, TableDocumentViewModel doc,
        double width, double height)
    {
        var values = doc.Table.Values;
        var rows = doc.Table.RowCount;
        var cols = doc.Table.ColumnCount;
        if (rows < 2 || cols < 2)
        {
            AddLabel(canvas, 20, 20, "3D view needs a table with at least 2 rows and 2 columns");
            return;
        }

        var min = double.MaxValue;
        var max = double.MinValue;
        foreach (var v in values) { min = Math.Min(min, v); max = Math.Max(max, v); }
        double Norm(double v) => Math.Abs(max - min) < 1e-10 ? 0.5 : Math.Clamp((v - min) / (max - min), 0, 1);

        const double cx = 1.0, rx = -0.40, ry = -0.45, zh = 2.0, margin = 55;
        var availW = width - 2 * margin;
        var availH = height - 2 * margin;
        if (availW < 20 || availH < 20) return;

        var s = Math.Min(availW / (cols * cx + rows * Math.Abs(rx)), availH / (rows * Math.Abs(ry) + zh));
        var ox = margin + rows * Math.Abs(rx) * s;
        var oy = height - margin;
        var lastRow = rows - 1;
        var lastCol = cols - 1;

        Point Proj(double c, double r, double n) =>
            new(ox + c * cx * s + r * rx * s, oy + r * ry * s - n * zh * s);

        void Quad(Point a, Point b2, Point c2, Point d, IBrush fill, IBrush stroke, double thickness) =>
            canvas.Children.Add(new Polygon
            {
                Points = new List<Point> { a, b2, c2, d },
                Fill = fill,
                Stroke = stroke,
                StrokeThickness = thickness
            });

        Quad(Proj(0, 0, 0), Proj(lastCol, 0, 0), Proj(lastCol, lastRow, 0), Proj(0, lastRow, 0),
            new SolidColorBrush(Color.FromArgb(20, 255, 255, 255)),
            new SolidColorBrush(Color.FromArgb(50, 200, 200, 200)), 0.5);

        var edge = new SolidColorBrush(Color.FromArgb(55, 0, 0, 0));
        for (var r = lastRow - 1; r >= 0; r--)
        for (var c = 0; c < lastCol; c++)
        {
            var n00 = Norm(values[r, c]);
            var n10 = Norm(values[r, c + 1]);
            var n11 = Norm(values[r + 1, c + 1]);
            var n01 = Norm(values[r + 1, c]);
            Quad(Proj(c, r, n00), Proj(c + 1, r, n10), Proj(c + 1, r + 1, n11), Proj(c, r + 1, n01),
                new SolidColorBrush(SurfaceHeat((n00 + n10 + n11 + n01) / 4)), edge, 0.4);
        }

        var axis = new SolidColorBrush(Color.FromRgb(120, 120, 120));
        AddLine(canvas, Proj(0, 0, 0).X, Proj(0, 0, 0).Y, Proj(lastCol, 0, 0).X, Proj(lastCol, 0, 0).Y, axis, 1);
        AddLine(canvas, Proj(0, 0, 0).X, Proj(0, 0, 0).Y, Proj(0, lastRow, 0).X, Proj(0, lastRow, 0).Y, axis, 1);
        AddLine(canvas, Proj(0, 0, 0).X, Proj(0, 0, 0).Y, Proj(0, 0, 1).X, Proj(0, 0, 1).Y, axis, 1);

        var xSkip = Math.Max(1, lastCol / 8);
        for (var c = 0; c <= lastCol; c += xSkip)
        {
            var p = Proj(c, 0, 0);
            AddLabel(canvas, p.X - 12, p.Y + 6, c < doc.Table.ColumnAxis.Count ? doc.Table.ColumnAxis[c] : c.ToString());
        }
        var ySkip = Math.Max(1, lastRow / 8);
        for (var r = 0; r <= lastRow; r += ySkip)
        {
            var p = Proj(0, r, 0);
            AddLabel(canvas, p.X - 40, p.Y - 7, r < doc.Table.RowAxis.Count ? doc.Table.RowAxis[r] : r.ToString());
        }

        // Colour legend.
        const double lx = 16, lw = 12, lh = 100, ly = margin;
        const int steps = 40;
        for (var i = 0; i < steps; i++)
        {
            var rect = new Rectangle
            {
                Width = lw, Height = lh / steps + 1,
                Fill = new SolidColorBrush(SurfaceHeat(1.0 - (double)i / steps))
            };
            Avalonia.Controls.Canvas.SetLeft(rect, lx);
            Avalonia.Controls.Canvas.SetTop(rect, ly + i * lh / steps);
            canvas.Children.Add(rect);
        }
        AddLabel(canvas, lx + lw + 4, ly - 2, max.ToString("F1", CultureInfo.InvariantCulture));
        AddLabel(canvas, lx + lw + 4, ly + lh - 10, min.ToString("F1", CultureInfo.InvariantCulture));
        if (!string.IsNullOrWhiteSpace(doc.Units)) AddLabel(canvas, lx, ly - 20, doc.Units!);
    }

    // Blue, cyan, green, yellow, red.
    private static Color SurfaceHeat(double t)
    {
        t = Math.Clamp(t, 0, 1);
        static Color Mix(Color a, Color b, double k) =>
            Color.FromRgb((byte)(a.R + (b.R - a.R) * k), (byte)(a.G + (b.G - a.G) * k), (byte)(a.B + (b.B - a.B) * k));
        return t switch
        {
            < 0.25 => Mix(Color.FromRgb(30, 80, 220), Color.FromRgb(0, 210, 255), t * 4),
            < 0.50 => Mix(Color.FromRgb(0, 210, 255), Color.FromRgb(50, 220, 50), (t - 0.25) * 4),
            < 0.75 => Mix(Color.FromRgb(50, 220, 50), Color.FromRgb(255, 220, 0), (t - 0.50) * 4),
            _ => Mix(Color.FromRgb(255, 220, 0), Color.FromRgb(220, 30, 30), (t - 0.75) * 4),
        };
    }

    private static void AddLine(Avalonia.Controls.Canvas canvas, double x1, double y1, double x2, double y2,
        IBrush stroke, double thickness)
    {
        canvas.Children.Add(new Line
        {
            StartPoint = new Point(x1, y1),
            EndPoint = new Point(x2, y2),
            Stroke = stroke,
            StrokeThickness = thickness
        });
    }

    private static void AddLabel(Avalonia.Controls.Canvas canvas, double x, double y, string text)
    {
        var label = new TextBlock
        {
            Text = text,
            FontSize = 9,
            Foreground = TextBrush,
            FontFamily = new FontFamily("Consolas,Menlo,monospace")
        };
        Avalonia.Controls.Canvas.SetLeft(label, x);
        Avalonia.Controls.Canvas.SetTop(label, y);
        canvas.Children.Add(label);
    }
}
