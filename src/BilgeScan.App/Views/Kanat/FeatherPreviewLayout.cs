using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Rendering;
using System.Text.Json;
using Avalonia.Platform;
using BilgeScan.App.Localization;

namespace BilgeScan.App.Views.Kanat;

// The PNG remains a single unmodified image. Only the supplied polygon regions
// receive input and live text; hover changes text color only.
internal sealed class FeatherHitButton : Button, ICustomHitTest
{
    private readonly Geometry _shape;
    private TextBlock? _label;
    private static readonly IBrush Ink = new SolidColorBrush(Color.Parse("#422A18"));
    private static readonly IBrush Amber = new SolidColorBrush(Color.Parse("#9B4C0C"));

    public FeatherHitButton(Geometry shape, string label, double textX, double textY, double textWidth)
    {
        _shape = shape;
        Clip = shape;
        Content = label;
        AutomationProperties.SetName(this, label);
        Cursor = new Cursor(StandardCursorType.Hand);
        Template = new FuncControlTemplate<Button>((_, _) =>
        {
            var face = new Canvas { Background = Brushes.Transparent, Clip = shape, IsHitTestVisible = false };


            var text = new TextBlock
            {
                Text = label, Foreground = Ink, FontSize = 26, FontWeight = FontWeight.SemiBold,
                TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
                Width = textWidth, VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            _label = text;
            var textHost = new Border { Child = text, Width = textWidth, Height = 70, IsHitTestVisible = false };
            Canvas.SetLeft(textHost, textX - textWidth / 2);
            Canvas.SetTop(textHost, textY - 35);
            face.Children.Add(textHost);
            UpdateLabelColor();
            return face;
        });
        PointerEntered += (_, _) => UpdateLabelColor();
        PointerExited += (_, _) => UpdateLabelColor();
        GotFocus += (_, _) => UpdateLabelColor();
        LostFocus += (_, _) => UpdateLabelColor();
    }

    private void UpdateLabelColor()
    {
        if (_label is not null)
            _label.Foreground = IsEffectivelyEnabled && (IsPointerOver || IsFocused) ? Amber : Ink;
    }

    public bool HitTest(Point point) => _shape.FillContains(point);
    public IntersectionResult HitTest(Geometry geometry) => _shape.GetFillIntersectionResult(geometry) ?? default;
}

internal static class FeatherPreviewLayout
{
    private static readonly (string Key, double X, double Y, double Width)[] Labels =
    [
        ("PDF", 285, 306, 220), ("JPEG", 275, 401, 230), ("PNG", 282, 492, 230),
        ("TIFF", 310, 580, 230), ("CombineImage", 300, 680, 170), ("Merge", 390, 745, 205),
        ("Ocr", 1167, 306, 240), ("Compress", 1167, 402, 240), ("Split", 1153, 492, 250),
        ("Left", 1138, 580, 240), ("Right", 1114, 660, 235), ("OpenEditor", 1100, 748, 200)
    ];

    private static string ShortLabel(string key, bool tr) => key switch
    {
        "Ocr" => "OCR",
        "Compress" => tr ? "Küçült" : "Compress",
        "Split" => tr ? "Böl" : "Split",
        "CombineImage" => tr ? "Birleştir" : "Combine",
        "Merge" => tr ? "Tek PDF" : "Merge PDF",
        "OpenEditor" => tr ? "Bilge'de aç" : "Open in Bilge",
        "Left" => tr ? "Sola döndür" : "Rotate left",
        "Right" => tr ? "Sağa döndür" : "Rotate right",
        _ => key
    };

    internal static void Add(Canvas canvas, Action<string, FeatherHitButton>? connect = null)
    {
        var tr = Localizer.Instance.Culture.TwoLetterISOLanguageName == "tr";
        var previewTitle = tr ? "Yerleşim önizlemesi" : "Layout preview";
        var heading = new TextBlock { Text = "BİLGE Scan · Kanat", Width = 405, TextAlignment = TextAlignment.Center, FontSize = 29, FontWeight = FontWeight.SemiBold, Foreground = new SolidColorBrush(Color.Parse("#422A18")), IsHitTestVisible = false };
        Canvas.SetLeft(heading, 520); Canvas.SetTop(heading, 76); canvas.Children.Add(heading);
        var status = new TextBlock
        {
            Text = previewTitle + "\n" + (tr ? "Tüyleri deneyin" : "Try the feathers"), Width = 270, Height = 200,
            FontSize = 27, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
            Foreground = new SolidColorBrush(Color.Parse("#422A18")), IsHitTestVisible = false
        };
        Canvas.SetLeft(status, 589); Canvas.SetTop(status, 490);
        if (connect is null) canvas.Children.Add(status);

        using var stream = AssetLoader.Open(new Uri("avares://BilgeScan/Assets/KanatFreeform/yerlesim.json"));
        using var doc = JsonDocument.Parse(stream);
        var index = 0;
        foreach (var layer in doc.RootElement.GetProperty("layers").EnumerateArray())
        {
            if (!layer.TryGetProperty("hit_polygon_px", out var polygon)) continue;
            var x = layer.GetProperty("x").GetInt32();
            var y = layer.GetProperty("y").GetInt32();
            var points = polygon.EnumerateArray().Select(p => new Point(p[0].GetDouble() - x, p[1].GetDouble() - y)).ToArray();
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(points[0], true);
                foreach (var point in points.Skip(1)) ctx.LineTo(point);
                ctx.EndFigure(true);
            }
            var (key, tx, ty, tw) = Labels[index++];
            var label = key is "PDF" or "JPEG" or "PNG" or "TIFF" ? key : Localizer.Instance["Quick_" + key];
            var button = new FeatherHitButton(geo, ShortLabel(key, tr), tx - x, ty - y, tw)
            {
                Name = "Feather" + index, Width = layer.GetProperty("width").GetInt32(),
                Height = layer.GetProperty("height").GetInt32(), Padding = new Thickness(0)
            };
            AutomationProperties.SetName(button, label);
            ToolTip.SetTip(button, label);
            if (connect is null) button.Click += (_, _) => status.Text = previewTitle + "\n" + label;
            else connect(key, button);
            Canvas.SetLeft(button, x); Canvas.SetTop(button, y);
            canvas.Children.Add(button);
        }
        if (index != Labels.Length) throw new InvalidOperationException("Kanat region count changed");
        var brand = new TextBlock { Text = Localizer.Instance["Quick_Title"], FontSize = 27, FontWeight = FontWeight.SemiBold,
            Foreground = Brushes.White, Width = 360, TextAlignment = TextAlignment.Center, IsHitTestVisible = false };
        Canvas.SetLeft(brand, 544); Canvas.SetTop(brand, 824);
        canvas.Children.Add(brand);
    }
}