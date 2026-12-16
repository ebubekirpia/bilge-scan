using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export;
using BilgeScan.Infrastructure.Naps2;
using BilgeScan.Infrastructure.Ocr;
using BilgeScan.Infrastructure.Storage;

namespace BilgeScan.App.Services;

// Both quick surfaces use exactly the same processor and session lifecycle.
internal static class QuickOperationRunner
{
    internal static Task<IReadOnlyList<string>> RunAsync(QuickOperation operation, IReadOnlyList<string> files,
        bool horizontal, CancellationToken token) => Task.Run(async () =>
    {
        var context = ImageContextFactory.CreateForCurrentPlatform() ?? throw new NotSupportedException();
        using var store = new SessionPageStore(Path.Combine(Path.GetTempPath(), "BilgeScanQuick"));
        var recognizer = TesseractLocator.TryCreate(context, Path.Combine(store.TempDirectory, "ocr"));
        var processor = new QuickFileProcessor(new Naps2DocumentImporter(context, store, WebpDecoder.ConvertToPng),
            new Naps2DocumentExporter(context, store.TempDirectory, recognizer), recognizer);
        return await processor.RunAsync(operation, files, horizontal, token);
    });
}