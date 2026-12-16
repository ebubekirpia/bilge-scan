using System.Collections.ObjectModel;
using BilgeScan.App.Localization;
using BilgeScan.App.Services;
using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BilgeScan.App.ViewModels;

/// <summary>
/// P019C: ham taramalar için yerel, düzenlenebilir tablo tanıma (XLSX/CSV). <see cref="PageItemViewModel"/>
/// üzerindeki aynı OCR önbelleğini kullanır (bkz. MainWindowViewModel.TextOcr.cs); OCR tekrarlanmaz, hiçbir
/// PDF üretilmez. Yinelenen bir sütun düzeni bulunamazsa veya yerleşim belirsizse (çok satırlı/birleşik hücreler),
/// sınırlama açıkça bildirilir ve kullanıcı küçük, boş bir ızgarayla elle düzeltebilir — hiçbir satır/sütun
/// uydurulmaz. Birden fazla sayfa: her sayfa kendi düzenlenebilir ızgarasıyla ayrı seçilir; XLSX tüm sayfaları
/// ayrı çalışma sayfalarına yazar, CSV yalnızca görüntülenen sayfayı yazar (biçimin doğal sınırlaması).
/// Local, editable table recognition (XLSX/CSV) for raw scans. Shares the same OCR cache on
/// <see cref="PageItemViewModel"/> used by text recognition; OCR never re-runs and no PDF is produced. When no
/// recurring column layout is found, or the layout is ambiguous (multiline/merged cells), the limitation is
/// reported explicitly and the user can build the table by hand from a small, empty grid — nothing is fabricated.
/// Multiple pages: each page gets its own editable grid, picked explicitly; XLSX writes every page as a separate
/// worksheet, CSV writes only the currently displayed page (an inherent limitation of the format).
/// </summary>
public sealed partial class MainWindowViewModel
{
    private static readonly FileTypeChoice _xlsxType = new("Excel (XLSX)", ["*.xlsx"]);
    private static readonly FileTypeChoice _csvType = new("CSV", ["*.csv"]);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnyDialogOpen), nameof(IsConfirmOpen))]
    private bool _isTableOpen;

    [ObservableProperty]
    private string? _tableStatusText;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddTableRowCommand)), NotifyCanExecuteChangedFor(nameof(RemoveTableRowCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddTableColumnCommand)), NotifyCanExecuteChangedFor(nameof(RemoveTableColumnCommand))]
    private TablePageViewModel? _selectedTablePage;

    public ObservableCollection<TablePageViewModel> TablePages { get; } = [];

    /// <summary>Gelişmiş menüsü: "Tablo / Excel…" / Advanced menu: "Table / Excel…".</summary>
    [RelayCommand(CanExecute = nameof(CanOpenTable))]
    private async Task OpenTable()
    {
        var pages = PagesFor(SaveScope);
        if (!CanOpenTable || pages.Count == 0)
        {
            return;
        }

        var loc = Localizer.Instance;
        var language = Settings.PdfOcrLanguage;
        var options = new OcrOptions(language);
        var built = new List<TablePageViewModel>();
        var recognized = 0;
        var limited = 0;
        var blank = 0;
        var failed = 0;
        var skippedVector = 0;
        var error = await RunBusyAsync(loc["Busy_RecognizingText"], async (progress, ct) =>
        {
            for (var i = 0; i < pages.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var page = pages[i];
                if (page.VectorPdfPath is not null)
                {
                    skippedVector++;
                    progress.Report(new TransferProgress(i + 1, pages.Count));
                    continue;
                }

                OcrPageResult? result;
                if (page.TryGetCachedOcr(language, out var cached))
                {
                    result = cached;
                }
                else
                {
                    try
                    {
                        result = await _documents!.Recognizer!.RecognizeAsync(page.ImagePath, page.Rotation, options, ct)
                            .ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        result = null; // yalnızca bu sayfa tanınamadı / only this page failed
                    }

                    if (result is not null)
                    {
                        page.SetCachedOcr(language, result);
                    }
                }

                if (result is null)
                {
                    failed++;
                }
                else if (result.Words.Count == 0)
                {
                    blank++;
                }
                else
                {
                    var tablePage = BuildTablePage(page.Label, TableRecognizer.Recognize(result), loc);
                    if (tablePage.Status == TableRecognitionStatus.Recognized)
                    {
                        recognized++;
                    }
                    else
                    {
                        limited++;
                    }

                    built.Add(tablePage);
                }

                progress.Report(new TransferProgress(i + 1, pages.Count));
            }
        }).ConfigureAwait(true);

        if (error == ExportErrorKind.Cancelled)
        {
            SetScanMessage(loc["RecognizeText_Cancelled"], null, isError: false);
            return;
        }

        if (error is not null)
        {
            SetScanMessage(loc["RecognizeText_Failed"], loc["Export_Err_" + error.Value], isError: true);
            return;
        }

        if (built.Count == 0)
        {
            SetScanMessage(loc["Table_NoPages_Title"], loc["RecognizeText_NoText"], isError: false);
            return;
        }

        TablePages.Clear();
        foreach (var page in built)
        {
            TablePages.Add(page);
        }

        SelectedTablePage = TablePages[0];
        TableStatusText = BuildTableStatus(loc, recognized, limited, blank, failed, skippedVector);
        IsTableOpen = true;
    }

    private static TablePageViewModel BuildTablePage(string pageLabel, RecognizedTableResult result, Localizer loc)
    {
        var page = new TablePageViewModel { PageLabel = pageLabel, Status = result.Status };
        if (result.Status == TableRecognitionStatus.Recognized && result.Rows is { } rows)
        {
            foreach (var row in rows)
            {
                page.Rows.Add(new ObservableCollection<TableCellViewModel>(row.Select(c => new TableCellViewModel { Value = c })));
            }
        }
        else
        {
            page.LimitationText = loc[result.Status switch
            {
                TableRecognitionStatus.Ambiguous => "Table_Limitation_Ambiguous",
                _ => "Table_Limitation_NoColumns",
            }];
            // Otomatik bulgu yok: sahte bir yerleşim yerine küçük, boş ve elle doldurulabilir bir ızgara / start empty, not fabricated
            page.Rows.Add([new TableCellViewModel()]);
        }

        return page;
    }

    private static string BuildTableStatus(Localizer loc, int recognized, int limited, int blank, int failed, int skippedVector)
    {
        var parts = new List<string>();
        if (recognized > 0)
        {
            parts.Add(loc.Format("Table_Status_Recognized_Format", recognized));
        }

        if (limited > 0)
        {
            parts.Add(loc.Format("Table_Status_Limited_Format", limited));
        }

        if (blank > 0)
        {
            parts.Add(loc.Format("RecognizeText_Status_Blank_Format", blank));
        }

        if (failed > 0)
        {
            parts.Add(loc.Format("RecognizeText_Status_Failed_Format", failed));
        }

        if (skippedVector > 0)
        {
            parts.Add(loc.Format("RecognizeText_Status_SkippedVector_Format", skippedVector));
        }

        return parts.Count == 0 ? loc["RecognizeText_NoText"] : string.Join(" · ", parts);
    }

    private bool CanOpenTable => _documents is { Recognizer: not null, Dialogs: not null } && CanTransfer
                                 && TextOcrSupported(Settings.PdfOcrLanguage) && PagesFor(SaveScope).Count > 0;

    [RelayCommand]
    private void CloseTable()
    {
        IsTableOpen = false;
        TablePages.Clear();
        SelectedTablePage = null;
        TableStatusText = null;
    }

    [RelayCommand(CanExecute = nameof(HasSelectedTablePage))]
    private void AddTableRow()
    {
        if (SelectedTablePage is not { } page)
        {
            return;
        }

        var columnCount = Math.Max(1, page.ColumnCount);
        page.Rows.Add(new ObservableCollection<TableCellViewModel>(Enumerable.Range(0, columnCount).Select(_ => new TableCellViewModel())));
        RemoveTableRowCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanRemoveTableRow))]
    private void RemoveTableRow()
    {
        if (SelectedTablePage is { Rows.Count: > 1 } page)
        {
            page.Rows.RemoveAt(page.Rows.Count - 1);
            RemoveTableRowCommand.NotifyCanExecuteChanged();
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelectedTablePage))]
    private void AddTableColumn()
    {
        if (SelectedTablePage is not { } page)
        {
            return;
        }

        if (page.Rows.Count == 0)
        {
            page.Rows.Add([new TableCellViewModel()]);
            return;
        }

        foreach (var row in page.Rows)
        {
            row.Add(new TableCellViewModel());
        }

        RemoveTableColumnCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanRemoveTableColumn))]
    private void RemoveTableColumn()
    {
        if (SelectedTablePage is not { } page)
        {
            return;
        }

        foreach (var row in page.Rows)
        {
            if (row.Count > 1)
            {
                row.RemoveAt(row.Count - 1);
            }
        }

        RemoveTableColumnCommand.NotifyCanExecuteChanged();
    }

    private bool HasSelectedTablePage => SelectedTablePage is not null;

    private bool CanRemoveTableRow => SelectedTablePage is { Rows.Count: > 1 };

    private bool CanRemoveTableColumn => SelectedTablePage is { } page && page.ColumnCount > 1;

    /// <summary>Düzenlenebilir Excel: TÜM sayfalar ayrı çalışma sayfası olarak (açık sayfa kimliği) / all pages as separate worksheets.</summary>
    [RelayCommand(CanExecute = nameof(CanSaveTable))]
    private async Task SaveTableXlsx()
    {
        var loc = Localizer.Instance;
        var path = await _documents!.Dialogs!.PickSaveFileAsync(loc["Save_XlsxTitle"], DefaultDocumentName + ".xlsx",
            Settings.LastSaveFolder, [_xlsxType]).ConfigureAwait(true);
        if (path is null || !IsTableOpen)
        {
            return;
        }

        var sheets = new List<(string SheetName, IReadOnlyList<IReadOnlyList<string>> Rows)>();
        foreach (var tablePage in TablePages)
        {
            sheets.Add((tablePage.PageLabel, RowsAsText(tablePage)));
        }

        try
        {
            await XlsxTableWriter.SaveAsync(path, sheets, CancellationToken.None).ConfigureAwait(true);
        }
        catch (ExportFailedException ex)
        {
            TableStatusText = loc["Export_Err_" + ex.Kind];
            return;
        }

        RememberSaveFolder(path);
        TableStatusText = loc.Format("RecognizeText_Saved_Format", Path.GetFileName(path));
    }

    /// <summary>CSV: yalnızca görüntülenen sayfanın tablosu (biçimin doğal sınırlaması) / CSV: only the displayed page's table.</summary>
    [RelayCommand(CanExecute = nameof(CanSaveTable))]
    private async Task SaveTableCsv()
    {
        if (SelectedTablePage is not { } page)
        {
            return;
        }

        var loc = Localizer.Instance;
        var path = await _documents!.Dialogs!.PickSaveFileAsync(loc["Save_CsvTitle"], DefaultDocumentName + ".csv",
            Settings.LastSaveFolder, [_csvType]).ConfigureAwait(true);
        if (path is null || !IsTableOpen)
        {
            return;
        }

        try
        {
            await CsvTableWriter.SaveAsync(path, RowsAsText(page), CsvTableWriter.DefaultSeparator, CancellationToken.None).ConfigureAwait(true);
        }
        catch (ExportFailedException ex)
        {
            TableStatusText = loc["Export_Err_" + ex.Kind];
            return;
        }

        RememberSaveFolder(path);
        TableStatusText = loc.Format("RecognizeText_Saved_Format", Path.GetFileName(path));
    }

    private bool CanSaveTable => IsTableOpen && _documents?.Dialogs is not null && TablePages.Count > 0;

    private static List<IReadOnlyList<string>> RowsAsText(TablePageViewModel page)
    {
        var rows = new List<IReadOnlyList<string>>();
        foreach (var row in page.Rows)
        {
            var cells = new List<string>();
            foreach (var cell in row)
            {
                cells.Add(cell.Value);
            }

            rows.Add(cells);
        }

        return rows;
    }
}
