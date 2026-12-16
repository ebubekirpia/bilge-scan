using Avalonia.Media.Imaging;
using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export;
using BilgeScan.Infrastructure.Naps2;
using BilgeScan.Infrastructure.Storage;

namespace BilgeScan.App.Services;

/// <summary>On-demand thumbnails; only visited pages are decoded, full-size scratch copies are removed.</summary>
internal sealed class RotationPreviewSource : IAsyncDisposable
{
    internal sealed record Page(string Thumbnail, string FileName, int PageNumber);
    private readonly SessionPageStore _store = new(Path.Combine(Path.GetTempPath(), "BilgeScanQuickPreview"));
    private readonly IReadOnlyList<string> _paths;
    private readonly List<Page> _pages = [];
    private IAsyncEnumerator<(ImportedPage Page, string Name, int Number)>? _enumerator;
    private bool _end;

    internal RotationPreviewSource(IReadOnlyList<string> paths) => _paths = paths.ToArray();
    internal bool IsEnd => _end;

    internal Task<Page?> GetAsync(int index, CancellationToken token) => Task.Run(async () =>
    {
        if (index < 0 || index > _pages.Count) throw new ArgumentOutOfRangeException(nameof(index));
        if (index < _pages.Count) return _pages[index];
        if (_end) return null;
        _enumerator ??= Enumerate(token).GetAsyncEnumerator(token);
        if (!await _enumerator.MoveNextAsync().ConfigureAwait(false))
        {
            _end = true;
            return null;
        }
        var (page, name, number) = _enumerator.Current;
        try
        {
            token.ThrowIfCancellationRequested();
            var target = Path.Combine(_store.TempDirectory, $"preview-{index:D5}.png");
            var width = Math.Max(1, Math.Min(page.PixelWidth, (int)(560.0 * page.PixelWidth / Math.Max(page.PixelWidth, page.PixelHeight))));
            using (var stream = File.OpenRead(page.ImagePath))
            using (var bitmap = Bitmap.DecodeToWidth(stream, width))
                bitmap.Save(target, PngBitmapEncoderOptions.Default);
            var entry = new Page(target, name, number);
            _pages.Add(entry);
            return entry;
        }
        finally
        {
            SessionPageStore.TryDelete(page.ImagePath);
            if (page.VectorPdfPath is { } vector) SessionPageStore.TryDelete(vector);
        }
    }, token);

    private async IAsyncEnumerable<(ImportedPage, string, int)> Enumerate(
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token)
    {
        var context = ImageContextFactory.CreateForCurrentPlatform() ?? throw new NotSupportedException();
        _store.EnsureCreated();
        var importer = new Naps2DocumentImporter(context, _store, WebpDecoder.ConvertToPng);
        foreach (var path in _paths)
        {
            var number = 0;
            await foreach (var page in importer.ImportAsync(path, null, token).ConfigureAwait(false))
                yield return (page, Path.GetFileName(path), ++number);
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_enumerator is not null) await _enumerator.DisposeAsync().ConfigureAwait(false);
        }
        finally { _store.Dispose(); }
    }
}
