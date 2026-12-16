using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using BilgeScan.App.ViewModels;
using BilgeScan.Core.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Documents;

public class ClipboardImportTests
{
    private static (MainWindowViewModel Vm, FakeDocumentServices Fake) Create()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var fake = new FakeDocumentServices();
        var (vm, _) = TestHelpers.CreateViewModel(AppSettings.Default with { HasCompletedOnboarding = true },
            showWelcome: true, deletePageFile: fake.Deleted.Add, documents: fake.Services);
        return (vm, fake);
    }

    [AvaloniaFact]
    public async Task Empty_clipboard_does_not_change_document()
    {
        var (vm, fake) = Create();
        using (vm)
        {
            Assert.False(await vm.ImportClipboardImageAsync(null));
            Assert.Empty(fake.Importer.Calls);
            Assert.Empty(vm.Pages);
            Assert.True(vm.IsWelcomeVisible);
            Assert.Equal("Panoda g\u00f6r\u00fcnt\u00fc yok", vm.ScanMessageTitle);
        }
    }

    [AvaloniaFact]
    public async Task Bitmap_import_opens_workspace_and_removes_scratch_source()
    {
        var (vm, fake) = Create();
        using (vm)
        using (var bitmap = new Bitmap(TestHelpers.CreateDemoPages(1)[0]))
        {
            Assert.True(await vm.ImportClipboardImageAsync(bitmap));
            Assert.Single(vm.Pages);
            Assert.False(vm.IsWelcomeVisible);
            var path = Assert.Single(fake.Importer.Calls);
            Assert.Equal("Pano.png", Path.GetFileName(path));
            Assert.False(File.Exists(path));
            Assert.False(Directory.Exists(Path.GetDirectoryName(path)));
        }
    }

    [AvaloniaFact]
    public async Task Paste_from_home_appends_without_replacing_unsaved_pages()
    {
        var (vm, fake) = Create();
        using (vm)
        using (var bitmap = new Bitmap(TestHelpers.CreateDemoPages(1)[0]))
        {
            Assert.True(await vm.ImportClipboardImageAsync(bitmap));
            var original = Assert.Single(vm.Pages);
            vm.GoHomeCommand.Execute(null);
            Assert.True(vm.IsWelcomeVisible);
            Assert.True(await vm.ImportClipboardImageAsync(bitmap));
            Assert.Equal(2, vm.Pages.Count);
            Assert.Same(original, vm.Pages[0]);
            Assert.False(vm.IsWelcomeVisible);
            Assert.False(vm.IsNewDocumentConfirmOpen);
            Assert.All(fake.Importer.Calls, path => Assert.False(File.Exists(path)));
        }
    }
}
