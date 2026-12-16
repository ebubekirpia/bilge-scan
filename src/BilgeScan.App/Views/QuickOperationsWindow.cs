using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using BilgeScan.App.Localization;
using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export;
using BilgeScan.Infrastructure.Naps2;
using BilgeScan.Infrastructure.Ocr;
using BilgeScan.Infrastructure.Storage;

namespace BilgeScan.App.Views;

internal sealed class QuickOperationsWindow : Window
{
    private readonly ObservableCollection<string> _files = [];
    private readonly ListBox _list = new() { MinHeight = 76, MaxHeight = 112 };
    private readonly StackPanel _controls = new() { Spacing = 7 };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, FontSize = 13 };
    private readonly CheckBox _horizontal = new();
    private readonly List<(Button Button, QuickOperation Operation)> _operations = [];
    private CancellationTokenSource? _cts;
    private readonly Button _cancel;
    private readonly Button _edit;
    private readonly Button _show;
    private string? _output;
    private static string L(string key) => Localizer.Instance["Quick_" + key];

    public QuickOperationsWindow(IEnumerable<string> paths)
    {
        Title = L("Title");
        Width = 540; Height = 630; MinWidth = 410; MinHeight = 430;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (Application.Current?.TryFindResource("Bs.MenuSurface", ActualThemeVariant, out var bg) == true) Background = bg as IBrush;
        if (Application.Current?.TryFindResource("Bs.MenuInk", ActualThemeVariant, out var fg) == true) Foreground = fg as IBrush;
        _list.ItemsSource = _files;
        foreach (var path in paths) Add(path);
        _horizontal.Content = L("Horizontal");
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("48,*"), ColumnSpacing = 10 };
        var title = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        title.Children.Add(new TextBlock { Text = L("Title"), FontSize = 21, FontWeight = FontWeight.SemiBold });
        title.Children.Add(new TextBlock { Text = L("Hint"), TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = .82 });
        Grid.SetColumn(title, 1);
        header.Children.Add(title);
        using (var stream = AssetLoader.Open(new Uri("avares://BilgeScan/Assets/PaperDevice/bilge-owl-3d-cutout.png")))
        {
            var owl = new Bitmap(stream);
            header.Children.Add(new Image { Source = owl, Width = 44, Height = 48, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center });
            Closed += (_, _) => owl.Dispose();
        }
        _controls.Children.Add(header);
        _list.Classes.Add("quickFiles");
        _controls.Children.Add(_list);
        var tools = new WrapPanel { ItemSpacing = 6, LineSpacing = 5 };
        tools.Children.Add(ActionButton("Add", async () => await Pick()));
        tools.Children.Add(ActionButton("Remove", () => { if (_list.SelectedItem is string p) _files.Remove(p); Refresh(); }));
        tools.Children.Add(ActionButton("Up", () => Move(-1)));
        tools.Children.Add(ActionButton("Down", () => Move(1)));
        _controls.Children.Add(tools);
        Group("Convert", ("PDF", QuickOperation.Pdf), ("JPEG", QuickOperation.Jpeg), ("PNG", QuickOperation.Png), ("TIFF", QuickOperation.Tiff));
        Group("Edit", ("Left", QuickOperation.RotateLeft), ("Right", QuickOperation.RotateRight), ("Compress", QuickOperation.Compress));
        Group("Documents", ("Merge", QuickOperation.MergePdf), ("Split", QuickOperation.SplitPdf),
            ("CombineImage", QuickOperation.CombineImage), ("CombinePdf", QuickOperation.CombinePdf), ("Ocr", QuickOperation.Ocr));
        _controls.Children.Add(_horizontal);
        _edit = ActionButton("OpenEditor", OpenEditor);
        _edit.Classes.Add("quickPrimary");
        var root = new DockPanel { Margin = new Thickness(18), LastChildFill = true };
        var bottom = new StackPanel { Spacing = 7, Margin = new Thickness(0, 10, 0, 0) };
        bottom.Children.Add(new Separator { Classes = { "quickRule" } });
        bottom.Children.Add(_status);
        var actions = new WrapPanel { ItemSpacing = 7, LineSpacing = 5, HorizontalAlignment = HorizontalAlignment.Right };
        _show = ActionButton("ShowOutput", ShowOutput);
        actions.Children.Add(_show);
        _cancel = ActionButton("Close", () => { if (_cts is { } cts) cts.Cancel(); else Close(); });
        actions.Children.Add(_cancel);
        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        _edit.HorizontalAlignment = HorizontalAlignment.Left;
        _edit.VerticalAlignment = VerticalAlignment.Center;
        footer.Children.Add(_edit);
        Grid.SetColumn(actions, 1);
        footer.Children.Add(actions);
        bottom.Children.Add(footer);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);
        root.Children.Add(new ScrollViewer { Content = _controls, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto });
        Content = root;
        Closing += (_, e) => { if (_cts is { } cts) { e.Cancel = true; cts.Cancel(); } };
        Refresh();
    }

    private static Button ActionButton(string key, Action handler)
    {
        var b = new Button { Content = key is "PDF" or "JPEG" or "PNG" or "TIFF" ? key : L(key),
            Padding = new Thickness(11, 6), CornerRadius = new CornerRadius(6), MinHeight = 32 };
        b.Classes.Add("quickAction");
        b.Click += (_, _) => handler();
        return b;
    }

    private void Group(string title, params (string Key, QuickOperation Op)[] operations)
    {
        var section = new StackPanel { Spacing = 6, Margin = new Thickness(0, 2, 0, 1) };
        section.Children.Add(new Separator { Classes = { "quickRule" } });
        section.Children.Add(new TextBlock { Text = L(title), FontWeight = FontWeight.SemiBold, FontSize = 12, Opacity = .84 });
        var row = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        foreach (var (key, op) in operations)
        {
            var b = ActionButton(key, async () => await Run(op));
            row.Children.Add(b);
            _operations.Add((b, op));
        }
        section.Children.Add(row);
        _controls.Children.Add(section);
    }

    private void Add(string path)
    {
        if (File.Exists(path) && QuickFileProcessor.Supported(path))
        {
            var full = Path.GetFullPath(path);
            if (!_files.Contains(full, StringComparer.OrdinalIgnoreCase)) _files.Add(full);
        }
    }

    private async Task Pick()
    {
        try
        {
            var chosen = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = L("Add"), AllowMultiple = true,
                FileTypeFilter = [new FilePickerFileType("PDF / JPEG / JFIF / PNG / TIFF / WebP") { Patterns = QuickFileProcessor.Extensions.Select(x => "*" + x).ToArray() }]
            });
            foreach (var file in chosen)
                if (file.TryGetLocalPath() is { } path) Add(path);
            Refresh();
        }
        catch { _status.Text = L("Failed"); }
    }

    private void Move(int by)
    {
        var i = _list.SelectedIndex;
        if (i < 0 || i + by < 0 || i + by >= _files.Count) return;
        _files.Move(i, i + by);
        _list.SelectedIndex = i + by;
    }

    private void Refresh()
    {
        foreach (var (button, op) in _operations)
            button.IsEnabled = _cts is null && QuickFileProcessor.CanRun(op, _files.ToArray());
        _edit.IsEnabled = _cts is null && _files.Count > 0;
        _horizontal.IsEnabled = _cts is null && _files.Count == 2 && _files.All(p => !p.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase));
        _show.IsEnabled = _cts is null && _output is not null;
    }

    private async Task Run(QuickOperation operation)
    {
        if (_cts is not null) return;
        var snapshot = _files.ToArray();
        if (!QuickFileProcessor.CanRun(operation, snapshot)) return;
        using var cts = new CancellationTokenSource();
        _cts = cts; _controls.IsEnabled = false; _cancel.Content = L("Cancel");
        _status.Text = L("Working"); _output = null; Refresh();
        var horizontal = _horizontal.IsChecked == true;
        try
        {
            var result = await BilgeScan.App.Services.QuickOperationRunner.RunAsync(operation, snapshot, horizontal, cts.Token);
            _output = result.Count > 0 ? result[0] : null;
            _status.Text = operation == QuickOperation.Compress && result.Count == 0
                ? L("NoReduction")
                : L(operation == QuickOperation.Compress ? "Compressed" : "Done") + " " + result.Count + " · " + string.Join(", ", result.Take(3).Select(Path.GetFileName));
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
            _cts = null; _controls.IsEnabled = true; _cancel.Content = L("Close"); Refresh();
        }
    }

    private void ShowOutput()
    {
        if (_output is null || !File.Exists(_output) || !OperatingSystem.IsWindows()) return;
        try
        {
            var info = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
            info.ArgumentList.Add("/select," + _output);
            Process.Start(info)?.Dispose();
        }
        catch { _status.Text = L("Failed"); }
    }

    private void OpenEditor()
    {
        if (_cts is not null || Environment.ProcessPath is not { } exe) return;
        try
        {
            var info = new ProcessStartInfo(exe) { UseShellExecute = false };
            foreach (var file in _files) info.ArgumentList.Add(file);
            Process.Start(info)?.Dispose();
            Close();
        }
        catch { _status.Text = L("Failed"); }
    }
}
