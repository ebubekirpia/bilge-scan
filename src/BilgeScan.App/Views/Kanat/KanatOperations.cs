using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using BilgeScan.App.Localization;
using BilgeScan.App.Services;
using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export;

namespace BilgeScan.App.Views.Kanat;

// UI coordination only. Original files and output naming remain the responsibility of QuickFileProcessor.
internal sealed class KanatOperations
{
    private readonly Window _window;
    private readonly ObservableCollection<string> _files = [];
    private readonly ListBox _list = new() { Name = "KanatFiles", Height = 86, FontSize = 21 };
    private readonly StackPanel _management = new() { Spacing = 4 };
    private readonly TextBlock _status = new() { Name = "KanatStatus", FontSize = 19, TextWrapping = TextWrapping.Wrap, MaxHeight = 55 };
    private readonly CheckBox _horizontal = new() { FontSize = 18, MinHeight = 31 };
    private readonly List<(Button Button, QuickOperation Operation)> _operations = [];
    private Button? _edit;
    private readonly Button _show;
    private readonly Button _cancel;
    private CancellationTokenSource? _cts;
    private bool _picking;
    private string? _output;
    private static string L(string key) => Localizer.Instance["Quick_" + key];
    private static bool Tr => Localizer.Instance.Culture.TwoLetterISOLanguageName == "tr";

    internal KanatOperations(Window window, Canvas canvas, IEnumerable<string> paths)
    {
        _window = window;
        foreach (var p in paths) Add(p);
        FeatherPreviewLayout.Add(canvas, Connect);
        _list.ItemsSource = _files;
        _list.Classes.Add("quickFiles");
        _list.ItemTemplate = new FuncDataTemplate<string>((p, _) =>
        {
            var text = new TextBlock { Text = Path.GetFileName(p), TextTrimming = TextTrimming.CharacterEllipsis };
            ToolTip.SetTip(text, p);
            return text;
        });
        _management.Children.Add(_list);
        var row = new WrapPanel { ItemSpacing = 4, LineSpacing = 4 };
        row.Children.Add(Make("KanatAdd", L("Add"), async () => await Pick()));
        row.Children.Add(Make("KanatRemove", L("Remove"), () =>
        {
            if (_list.SelectedItem is string p) _files.Remove(p);
            Refresh();
        }));
        row.Children.Add(Make("KanatUp", "↑", () => Move(-1), L("Up")));
        row.Children.Add(Make("KanatDown", "↓", () => Move(1), L("Down")));
        _management.Children.Add(row);
        _horizontal.Content = Tr ? "Yan yana" : "Side by side";
        ToolTip.SetTip(_horizontal, L("Horizontal"));
        var combine = Make("KanatCombinePdf", Tr ? "Tek PDF sayfası" : "One PDF page", async () => await Run(QuickOperation.CombinePdf), L("CombinePdf"));
        _operations.Add((combine, QuickOperation.CombinePdf));
        var extra = new WrapPanel { ItemSpacing = 5, LineSpacing = 4 };
        extra.Children.Add(_horizontal);
        extra.Children.Add(combine);
        _management.Children.Add(extra);
        var card = new StackPanel { Width = 278, Spacing = 7 };
        card.Children.Add(_management);
        card.Children.Add(_status);
        var actions = new WrapPanel { ItemSpacing = 5, LineSpacing = 4 };
        _show = Make("KanatOutput", L("ShowOutput"), ShowOutput);
        _cancel = Make("KanatCancel", L("Close"), () => { if (_cts is { } cts) cts.Cancel(); else _window.Close(); });
        actions.Children.Add(_show);
        actions.Children.Add(_cancel);
        card.Children.Add(actions);
        var scope = new ThemeVariantScope { RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light, Child = card };
        Canvas.SetLeft(scope, 585); Canvas.SetTop(scope, 430); canvas.Children.Add(scope);
        _window.Closing += (_, e) =>
        {
            if (_cts is { } cts) { e.Cancel = true; cts.Cancel(); }
            else if (_picking) e.Cancel = true;
        };
        _status.Text = _files.Count == 0 ? L("Add") : "";
        Refresh();
    }

    private static Button Make(string name, string text, Action action, string? tip = null)
    {
        var b = new Button { Name = name, Content = text, FontSize = 20, MinHeight = 38,
            Padding = new Thickness(9, 5), CornerRadius = new CornerRadius(6) };
        b.Classes.Add("quickAction");
        Avalonia.Automation.AutomationProperties.SetName(b, tip ?? text);
        if (tip is not null) ToolTip.SetTip(b, tip);
        b.Click += (_, _) => action();
        return b;
    }

    private void Connect(string key, FeatherHitButton button)
    {
        if (key == "OpenEditor")
        {
            _edit = button;
            button.Click += (_, _) => OpenEditor();
            return;
        }
        var op = key switch
        {
            "PDF" => QuickOperation.Pdf, "JPEG" => QuickOperation.Jpeg, "PNG" => QuickOperation.Png,
            "TIFF" => QuickOperation.Tiff, "CombineImage" => QuickOperation.CombineImage,
            "Merge" => QuickOperation.MergePdf, "Ocr" => QuickOperation.Ocr, "Compress" => QuickOperation.Compress,
            "Split" => QuickOperation.SplitPdf, "Left" => QuickOperation.RotateLeft, "Right" => QuickOperation.RotateRight,
            _ => throw new InvalidOperationException("Unknown feather")
        };
        _operations.Add((button, op));
        button.Click += async (_, _) =>
        {
            if (op is QuickOperation.RotateLeft or QuickOperation.RotateRight)
                await PreviewRotation(op);
            else await Run(op);
        };
    }

    private void Add(string path)
    {
        if (!File.Exists(path) || !QuickFileProcessor.Supported(path)) return;
        var full = Path.GetFullPath(path);
        if (!_files.Contains(full, StringComparer.OrdinalIgnoreCase)) _files.Add(full);
    }

    private async Task Pick()
    {
        if (_picking || _cts is not null) return;
        _picking = true; Refresh();
        try
        {
            var chosen = await _window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = L("Add"), AllowMultiple = true,
                FileTypeFilter = [new FilePickerFileType("PDF / JPEG / JFIF / PNG / TIFF / WebP")
                    { Patterns = QuickFileProcessor.Extensions.Select(x => "*" + x).ToArray() }]
            });
            foreach (var file in chosen)
                if (file.TryGetLocalPath() is { } p) Add(p);
        }
        catch { _status.Text = L("Failed"); }
        finally { _picking = false; Refresh(); }
    }

    private void Move(int by)
    {
        var i = _list.SelectedIndex;
        if (i < 0 || i + by < 0 || i + by >= _files.Count) return;
        _files.Move(i, i + by); _list.SelectedIndex = i + by;
    }

    private void Refresh()
    {
        var ready = _cts is null && !_picking;
        _management.IsEnabled = ready;
        foreach (var (button, op) in _operations)
        {
            button.IsEnabled = ready && QuickFileProcessor.CanRun(op, _files.ToArray());
            if (button is FeatherHitButton) button.Opacity = button.IsEnabled ? 1 : .45;
        }
        if (_edit is not null) { _edit.IsEnabled = ready && _files.Count > 0; _edit.Opacity = _edit.IsEnabled ? 1 : .45; }
        _horizontal.IsEnabled = ready && QuickFileProcessor.CanRun(QuickOperation.CombineImage, _files.ToArray());
        _show.IsEnabled = ready && _output is not null;
        _cancel.IsEnabled = !_picking;
    }

    private async Task PreviewRotation(QuickOperation operation)
    {
        if (_picking || _cts is not null || !QuickFileProcessor.CanRun(operation, _files.ToArray())) return;
        var snapshot = _files.ToArray();
        QuickOperation? confirmed = null;
        _picking = true;
        Refresh();
        try
        {
            await using var source = new RotationPreviewSource(snapshot);
            var preview = new RotationPreviewWindow(source, operation, snapshot.Length);
            confirmed = await preview.ShowDialog<QuickOperation?>(_window);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { _status.Text = L("Failed"); }
        finally { _picking = false; Refresh(); }
        if (confirmed is { } rotation) await Run(rotation);
    }

    private async Task Run(QuickOperation operation)
    {
        if (_cts is not null || _picking) return;
        var snapshot = _files.ToArray();
        if (!QuickFileProcessor.CanRun(operation, snapshot)) return;
        using var cts = new CancellationTokenSource();
        _cts = cts; _cancel.Content = L("Cancel"); _output = null; _status.Text = L("Working"); Refresh();
        try
        {
            var result = await QuickOperationRunner.RunAsync(operation, snapshot, _horizontal.IsChecked == true, cts.Token);
            _output = result.Count > 0 ? result[0] : null;
            _status.Text = operation == QuickOperation.Compress && result.Count == 0 ? L("NoReduction") :
                L(operation == QuickOperation.Compress ? "Compressed" : "Done") + " " + result.Count + " · " +
                string.Join(", ", result.Take(3).Select(Path.GetFileName));
        }
        catch (Exception ex)
        {
            _status.Text = cts.IsCancellationRequested ? L("Cancelled") :
                ex.Message == "PDF_FEATURES" ? L("PdfFeatures") : ex.Message == "TWO_IMAGES" ? L("TwoImages") :
                L("Failed") + " " + (ex is ImportFailedException i
                    ? Localizer.Instance["Import_Err_" + (i.Kind == ImportErrorKind.Cancelled ? "Unknown" : i.Kind.ToString())]
                    : ex is ExportFailedException e
                        ? Localizer.Instance["Export_Err_" + (e.Kind == ExportErrorKind.Cancelled ? "Unknown" : e.Kind.ToString())]
                        : Localizer.Instance["Export_Err_Unknown"]);
        }
        finally
        {
            ToolTip.SetTip(_status, _status.Text);
            _cts = null; _cancel.Content = L("Close"); Refresh();
        }
    }

    private void ShowOutput()
    {
        if (_output is null || !File.Exists(_output) || !OperatingSystem.IsWindows()) return;
        try
        {
            var info = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
            info.ArgumentList.Add("/select," + _output); Process.Start(info)?.Dispose();
        }
        catch { _status.Text = L("Failed"); }
    }

    private void OpenEditor()
    {
        if (_cts is not null || _picking || Environment.ProcessPath is not { } exe) return;
        try
        {
            var info = new ProcessStartInfo(exe) { UseShellExecute = false };
            foreach (var p in _files) info.ArgumentList.Add(p);
            Process.Start(info)?.Dispose(); _window.Close();
        }
        catch { _status.Text = L("Failed"); }
    }
}