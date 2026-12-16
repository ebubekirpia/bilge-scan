using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using BilgeScan.App.ViewModels;
using BilgeScan.Core.Documents;
using BilgeScan.Core.Scanning;
using BilgeScan.Core.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Documents;

/// <summary>P005 PDF kalite profili: seçim, hatırlama, dışa aktarıcıya iletme, boyut bildirimi (SİMÜLASYON hizmetleri).</summary>
public class PdfProfileTests
{
    private static (MainWindowViewModel Vm, FakeDocumentServices Fake, List<AppSettings> Saved) Create(
        AppSettings? settings = null)
    {
        TestHelpers.ResetGlobals();
        var fake = new FakeDocumentServices();
        var (vm, saved) = TestHelpers.CreateViewModel(settings ?? AppSettings.Default with { HasCompletedOnboarding = true },
            showWelcome: false, deletePageFile: fake.Deleted.Add, documents: fake.Services);
        vm.LoadDemoPages(TestHelpers.CreateDemoPages(4), [4]);
        return (vm, fake, saved);
    }

    [AvaloniaFact]
    public async Task Default_profile_is_balanced_and_is_sent_to_the_exporter()
    {
        var (vm, fake, _) = Create();
        Assert.Equal("Dengeli", vm.PdfProfileText);
        Assert.True(vm.IsProfileBalanced);
        fake.Dialogs.SaveAnswers.Enqueue(Path.Combine(FakeDocumentServices.NewDir(), "a.pdf"));
        await vm.SavePdfCommand.ExecuteAsync(null);
        Assert.Equal(PdfQualityProfile.Balanced, Assert.Single(fake.Exporter.PdfOptions).Profile);
        Assert.Null(fake.Exporter.PdfOptions[0].Ocr); // OCR kendiliğinden çalışmaz / OCR is off by default
    }

    [AvaloniaFact]
    public async Task Picking_a_profile_is_remembered_without_any_dialog_and_used_for_every_save()
    {
        var (vm, fake, saved) = Create();
        vm.SetPdfProfileCommand.Execute(PdfQualityProfile.Small);

        Assert.Equal("Küçük dosya", vm.PdfProfileText);
        Assert.True(vm.IsProfileSmall);
        Assert.False(vm.IsProfileBalanced);
        Assert.Equal(PdfQualityProfile.Small, saved[^1].PdfProfile);
        Assert.False(vm.IsAnyDialogOpen); // ayar penceresi yok / no settings dialog

        var dir = FakeDocumentServices.NewDir();
        fake.Dialogs.SaveAnswers.Enqueue(Path.Combine(dir, "a.pdf"));
        fake.Dialogs.SaveAnswers.Enqueue(Path.Combine(dir, "b.pdf"));
        await vm.SavePdfCommand.ExecuteAsync(null);
        await vm.SavePdfCommand.ExecuteAsync(null);
        Assert.Equal([PdfQualityProfile.Small, PdfQualityProfile.Small], fake.Exporter.PdfOptions.Select(o => o.Profile));
    }

    [AvaloniaFact]
    public void The_remembered_profile_survives_a_restart_and_bad_values_fall_back_to_balanced()
    {
        var (vm, _, _) = Create(AppSettings.Default with { HasCompletedOnboarding = true, PdfProfile = PdfQualityProfile.High });
        Assert.Equal("Yüksek kalite", vm.PdfProfileText);

        var broken = (AppSettings.Default with { PdfProfile = (PdfQualityProfile)99 }).Normalize(PlatformKind.Windows);
        Assert.Equal(PdfQualityProfile.Balanced, broken.PdfProfile);
        Assert.Equal(PdfQualityProfile.Balanced, AppSettings.Default.PdfProfile);
    }

    [AvaloniaFact]
    public async Task Saved_message_shows_size_before_and_after()
    {
        var (vm, fake, _) = Create();
        fake.Dialogs.SaveAnswers.Enqueue(Path.Combine(FakeDocumentServices.NewDir(), "Fatura.pdf"));
        await vm.SavePdfCommand.ExecuteAsync(null);

        Assert.Equal("PDF kaydedildi (4 sayfa)", vm.ScanMessageTitle);
        Assert.Contains("3,9 KB → 1,6 KB", vm.ScanMessageBody, StringComparison.Ordinal);
        Assert.Contains("%60 küçüldü", vm.ScanMessageBody, StringComparison.Ordinal);
        Assert.Contains("Fatura.pdf", vm.ScanMessageBody, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void Profile_menu_is_in_the_quick_bar_with_three_radio_choices_and_the_ocr_options()
    {
        TestHelpers.ResetGlobals();
        var fake = new FakeDocumentServices();
        var (vm, _) = TestHelpers.CreateViewModel(documents: fake.Services);
        vm.LoadDemoPages(TestHelpers.CreateDemoPages(3), [3]);
        var window = TestHelpers.ShowWindow(vm);

        var button = TestHelpers.Find<Button>(window, "ProfileButton");
        Assert.True(button.IsEffectivelyVisible);
        var flyout = Assert.IsType<MenuFlyout>(button.Flyout);
        // 3 quality profiles, OCR toggle and languages, current language, optional packs, two separators.
        Assert.Equal(11, flyout.Items.Count);
        Assert.Equal(2, flyout.Items.OfType<Separator>().Count());
        flyout.ShowAt(button);
        TestHelpers.Pump();
        var languageManager = Assert.Single(flyout.Items.OfType<MenuItem>(), i => ReferenceEquals(i.Command, vm.OpenOcrLanguagesCommand));
        Assert.False(languageManager.Command!.CanExecute(null)); // no real language installer in this fake environment
        flyout.Hide();
        TestHelpers.Pump();
        Assert.Equal(3, flyout.Items.OfType<MenuItem>().Count(i => i.Name?.StartsWith("Profile", StringComparison.Ordinal) == true));
        Assert.Contains(flyout.Items.OfType<MenuItem>(), i => i.Name == "OcrToggleItem");
        Assert.False(vm.IsOcrAvailable); // bileşen yok → seçenek dürüstçe devre dışı (açılışta bağlanır)
        Assert.Equal("Dengeli", TestHelpers.Find<TextBlock>(window, "ProfileText").Text);
        vm.SetPdfProfileCommand.Execute(PdfQualityProfile.High);
        TestHelpers.Pump();
        Assert.Equal("Yüksek kalite", TestHelpers.Find<TextBlock>(window, "ProfileText").Text);

        window.Close();
        vm.Dispose();
    }
}
