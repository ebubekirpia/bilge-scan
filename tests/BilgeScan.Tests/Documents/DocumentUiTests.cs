using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using BilgeScan.Core.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Documents;

/// <summary>P004 belge işlemleri gerçek pencerede (SİMÜLASYON hizmetleri) / document actions in a window.</summary>
public class DocumentUiTests
{
    [AvaloniaFact]
    public async Task Save_banner_print_card_and_image_menu_are_reachable_in_the_window()
    {
        TestHelpers.ResetGlobals();
        var fake = new FakeDocumentServices();
        var (vm, _) = TestHelpers.CreateViewModel(documents: fake.Services);
        vm.LoadDemoPages(TestHelpers.CreateDemoPages(3), [3]);
        var window = TestHelpers.ShowWindow(vm);

        var save = TestHelpers.Find<Button>(window, "SavePdfButton");
        Assert.True(save.IsEffectivelyEnabled);
        Assert.Null(ToolTip.GetTip(save) as string is { } tip && tip.Contains("aşamasında", StringComparison.Ordinal) ? tip : null);
        Assert.True(TestHelpers.Find<SplitButton>(window, "SaveImageButton").IsEffectivelyEnabled);
        Assert.True(TestHelpers.Find<Button>(window, "PrintButton").IsEffectivelyEnabled);

        fake.Dialogs.SaveAnswers.Enqueue(Path.Combine(FakeDocumentServices.NewDir(), "belge.pdf"));
        TestHelpers.Click(save);
        for (var i = 0; i < 200 && fake.Exporter.PdfCalls.Count == 0 || vm.IsBusy; i++)
        {
            await Task.Delay(5);
            TestHelpers.Pump();
        }

        TestHelpers.Pump();
        Assert.True(TestHelpers.Find<Button>(window, "OpenOutputButton").IsEffectivelyVisible);
        Assert.True(TestHelpers.Find<Button>(window, "ShowOutputButton").IsEffectivelyVisible);
        Assert.Contains("PDF kaydedildi (3 sayfa)", TestHelpers.VisibleTexts(window));
        Assert.Contains("Kaydedildi", string.Join("|", TestHelpers.VisibleTexts(window)), StringComparison.Ordinal);

        TestHelpers.Click(TestHelpers.Find<Button>(window, "PrintButton"));
        TestHelpers.Pump();
        Assert.True(TestHelpers.Find<Border>(window, "PrintCard").IsEffectivelyVisible);
        Assert.Equal("Microsoft Print to PDF", TestHelpers.Find<ComboBox>(window, "PrinterBox").SelectedItem);
        Assert.Contains("Tüm sayfalar · 3 sayfa", TestHelpers.VisibleTexts(window));
        TestHelpers.Click(TestHelpers.Find<Button>(window, "PrintCancelButton"));
        TestHelpers.Pump();
        Assert.False(vm.IsPrintDialogOpen);
        Assert.Empty(fake.Printer.Jobs);

        window.Close();
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Ctrl_s_saves_as_pdf_like_f8_when_another_program_grabs_f8()
    {
        TestHelpers.ResetGlobals();
        var fake = new FakeDocumentServices();
        var (vm, _) = TestHelpers.CreateViewModel(documents: fake.Services);
        vm.LoadDemoPages(TestHelpers.CreateDemoPages(2), [2]);
        var window = TestHelpers.ShowWindow(vm);
        fake.Dialogs.SaveAnswers.Enqueue(Path.Combine(FakeDocumentServices.NewDir(), "kisayol.pdf"));

        window.KeyPressQwerty(Avalonia.Input.PhysicalKey.S, Avalonia.Input.RawInputModifiers.Control);
        window.KeyReleaseQwerty(Avalonia.Input.PhysicalKey.S, Avalonia.Input.RawInputModifiers.Control);
        for (var i = 0; i < 200 && (fake.Exporter.PdfCalls.Count == 0 || vm.IsBusy); i++)
        {
            await Task.Delay(5);
            TestHelpers.Pump();
        }

        Assert.Single(fake.Exporter.PdfCalls);
        Assert.Equal("kisayol", vm.DocumentTitle);
        window.Close();
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Welcome_drop_zone_describes_supported_files()
    {
        TestHelpers.ResetGlobals();
        var fake = new FakeDocumentServices();
        var (vm, _) = TestHelpers.CreateViewModel(AppSettings.Default with { HasCompletedOnboarding = true },
            showWelcome: true, documents: fake.Services);
        var window = TestHelpers.ShowWindow(vm);
        Assert.Contains("PDF, JPEG, PNG, TIFF, WebP, HEIC", TestHelpers.VisibleTexts(window));
        var pending = TestHelpers.Find<TextBlock>(window, "DropPendingText");
        Assert.Equal("PDF, JPEG, PNG veya TIFF — kaynak dosyalara dokunulmaz.", ToolTip.GetTip(pending) as string);
        Assert.True(TestHelpers.Find<Button>(window, "ImportCard").IsEffectivelyEnabled);
        Assert.True(Avalonia.Input.DragDrop.GetAllowDrop(window));
        window.Close();
        vm.Dispose();
    }
}
