using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using BilgeScan.App.Localization;
using BilgeScan.App.Views;
using BilgeScan.Core.Scanning;
using BilgeScan.Core.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Welcome;

/// <summary>Karşılama ve tanışma ekranlarının gerçek pencerede testleri / welcome and onboarding UI tests.</summary>
public class WelcomeUiTests
{
    private static readonly string[] PdfTileNames =
    [
        "MergeToolButton", "SplitToolButton", "CompressToolButton", "PagesToolButton", "ImagesToolButton", "OcrToolButton",
    ];

    [AvaloniaFact]
    public void Heavy_views_are_built_on_demand_not_in_the_first_window()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, _) = CreateReturningUser("Ebubekir", 9);
        var window = TestHelpers.ShowWindow(vm);
        Assert.Empty(window.GetVisualDescendants().OfType<WorkspaceView>());
        Assert.Empty(window.GetVisualDescendants().OfType<PageEditorView>());
        Assert.Empty(window.GetVisualDescendants().OfType<ConfirmDialogView>());

        var host = window.FindControl<BilgeScan.App.Controls.LazyViewHost>("WorkspaceHost")!;
        Assert.False(host.IsCreated);
        window.PrepareWorkspace(); // arka plan kurulumu / background preparation
        Assert.True(host.IsCreated);
        Assert.IsType<WorkspaceView>(host.Content);
        Assert.False(host.IsEffectivelyVisible);

        vm.OpenSettingsCommand.Execute(null); // eager kalan ayarlar penceresi
        Assert.Contains(window.GetVisualDescendants().OfType<SettingsDialogView>(), v => v.IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void Welcome_is_the_start_screen_with_one_owl_and_the_agreed_footer()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, _) = CreateReturningUser("Ebubekir", 9);
        var window = TestHelpers.ShowWindow(vm);
        var welcome = window.GetVisualDescendants().OfType<WelcomeView>().Single();

        Assert.True(welcome.IsEffectivelyVisible);
        // P007B-R2: çalışma alanı görünümü ilk pencerede kurulmaz (ihtiyaç anında/boşta); kurulduysa da görünmez
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<WorkspaceView>(), w => w.IsEffectivelyVisible);

        var texts = TestHelpers.VisibleTexts(window).ToList();
        Assert.Contains("Günaydın, Ebubekir", texts);
        // P009B-004: eski sloganlar artık görünümde kullanılmıyor (tek cümlelik alt yazı ile değiştirildi) / the old
        // slogans are no longer used in the view (replaced by the single-sentence subtitle).
        Assert.DoesNotContain("Kolayca tara.", texts);
        Assert.DoesNotContain("Özgürce paylaş.", texts);
        Assert.Contains("Belgelerinizi tarayın, düzenleyin ve paylaşın. Her şey bilgisayarınızda kalır.", texts);
        Assert.Contains("Ücretsiz ve açık kaynak", texts);
        Assert.Contains("F2", texts);
        Assert.Contains("F3", texts);
        Assert.Contains("F4", texts);
        Assert.Contains("Bu sistemde tarama kullanılamıyor", texts); // tarayıcı hizmeti verilmedi / no scanner service

        // Logonun yanında "PİA Teknoloji" yazısı tekrarlanmaz / no repeated company name next to the logo
        Assert.DoesNotContain(texts, t => t.Contains("PİA Teknoloji", StringComparison.Ordinal));

        // Tek baykuş: yalnızca başlıktaki; gerçek kağıt cihaz/panel görselleri (PaperDevice) de görünür olmalı
        // (P009B-003/004 süs yerine gerçek bit eşlemler) / a single owl, in the header; actual PaperDevice assets
        // must also be visible (real bitmaps replacing the earlier vector illustration).
        var images = welcome.GetVisualDescendants().OfType<Image>().Where(i => i.IsEffectivelyVisible).ToList();
        Assert.Single(images, i => i.Name == "HeaderOwl");
        Assert.True(images.Count > 1, "Gerçek cihaz/kağıt varlıkları görünür olmalı / actual PaperDevice assets should be visible");
        window.Close();
    }

    [AvaloniaFact]
    public void Frame_and_corner_marks_are_decorative_and_never_take_clicks()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, _) = CreateReturningUser(null, 9);
        var window = TestHelpers.ShowWindow(vm);
        var welcome = window.GetVisualDescendants().OfType<WelcomeView>().Single();

        var marks = welcome.GetVisualDescendants().OfType<Border>()
            .Where(b => b.Name == "Frame" || b.Classes.Contains("cornerMark")).ToList();
        Assert.Equal(5, marks.Count);
        Assert.All(marks, m => Assert.False(m.IsHitTestVisible));

        var hit = window.InputHitTest(new Point(20, 20)) as Visual;
        Assert.DoesNotContain(hit?.GetSelfAndVisualAncestors() ?? [], v => marks.Contains(v));
        window.Close();
    }

    [AvaloniaFact]
    public void F2_opens_the_workspace_but_not_while_a_dialog_is_open()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, _) = CreateReturningUser(null, 9);
        var window = TestHelpers.ShowWindow(vm);

        vm.OpenSettingsCommand.Execute(null);
        TestHelpers.Pump();
        window.KeyPressQwerty(PhysicalKey.F2, RawInputModifiers.None);
        TestHelpers.Pump();
        Assert.True(vm.IsWelcomeVisible);

        vm.CloseDialogCommand.Execute(null);
        TestHelpers.Pump();
        window.KeyPressQwerty(PhysicalKey.F2, RawInputModifiers.None);
        TestHelpers.Pump();
        Assert.False(vm.IsWelcomeVisible);
        Assert.True(window.GetVisualDescendants().OfType<WorkspaceView>().Single().IsEffectivelyVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void F3_and_F4_do_nothing_until_their_phases()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, _) = CreateReturningUser(null, 9);
        var window = TestHelpers.ShowWindow(vm);
        window.KeyPressQwerty(PhysicalKey.F3, RawInputModifiers.None);
        window.KeyPressQwerty(PhysicalKey.F4, RawInputModifiers.None);
        TestHelpers.Pump();
        Assert.True(vm.IsWelcomeVisible);

        var welcome = window.GetVisualDescendants().OfType<WelcomeView>().Single();
        Assert.False(Find<Button>(welcome, "ImportCard").IsEffectivelyEnabled);
        Assert.False(Find<Button>(welcome, "RefreshButton").IsEffectivelyEnabled);
        Assert.True(Find<Button>(welcome, "NewScanCard").IsEffectivelyEnabled);
        window.Close();
    }

    [AvaloniaFact]
    public void Onboarding_card_collects_an_optional_name_and_greets_with_it()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, saved) = TestHelpers.CreateViewModel(new AppSettings(), showWelcome: true, clock: new FakeClock(19));
        var window = TestHelpers.ShowWindow(vm);
        var welcome = window.GetVisualDescendants().OfType<WelcomeView>().Single();

        var texts = TestHelpers.VisibleTexts(window).ToList();
        Assert.Contains("Tanışalım mı?", texts);
        Assert.Contains("Size nasıl hitap etmemizi istersiniz?", texts);
        Assert.Contains("Başlayalım", texts);
        Assert.Contains("Şimdilik atla", texts);

        // F2 tanışma kartı açıkken çalışmaz / F2 is blocked while the card is open
        window.KeyPressQwerty(PhysicalKey.F2, RawInputModifiers.None);
        TestHelpers.Pump();
        Assert.True(vm.IsWelcomeVisible);

        Find<TextBox>(welcome, "OnboardingNameBox").Text = "Ebubekir";
        Click(Find<Button>(welcome, "OnboardingStart"));
        TestHelpers.Pump();

        Assert.False(vm.IsOnboardingVisible);
        Assert.Equal("Ebubekir", saved[^1].DisplayName);
        Assert.Contains("İyi akşamlar, Ebubekir", TestHelpers.VisibleTexts(window));
        window.Close();
    }

    [AvaloniaFact]
    public void Skip_closes_the_card_without_a_name()
    {
        TestHelpers.ResetGlobals(LanguagePreference.English);
        var (vm, saved) = TestHelpers.CreateViewModel(new AppSettings(), showWelcome: true, clock: new FakeClock(8));
        var window = TestHelpers.ShowWindow(vm);
        var welcome = window.GetVisualDescendants().OfType<WelcomeView>().Single();
        Assert.Contains("Shall we get acquainted?", TestHelpers.VisibleTexts(window));

        Click(Find<Button>(welcome, "OnboardingSkip"));
        TestHelpers.Pump();

        Assert.False(vm.IsOnboardingVisible);
        Assert.Null(saved[^1].DisplayName);
        Assert.Contains("Good morning", TestHelpers.VisibleTexts(window));
        window.Close();
        TestHelpers.ResetGlobals();
    }

    [AvaloniaFact]
    public void Name_can_be_changed_and_removed_in_the_settings_dialog()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, saved) = CreateReturningUser("Ebubekir", 13);
        var window = TestHelpers.ShowWindow(vm);
        vm.OpenSettingsCommand.Execute(null);
        TestHelpers.Pump();
        var settings = window.GetVisualDescendants().OfType<SettingsDialogView>().Single();

        var box = Find<TextBox>(settings, "DisplayNameBox");
        Assert.Equal("Ebubekir", box.Text);
        box.Text = "Bekir";
        Click(Find<Button>(settings, "SaveDisplayNameButton"));
        TestHelpers.Pump();
        Assert.Equal("Bekir", saved[^1].DisplayName);
        Assert.Equal("İyi günler, Bekir", vm.Welcome.GreetingText);

        Click(Find<Button>(settings, "RemoveDisplayNameButton"));
        TestHelpers.Pump();
        Assert.Null(saved[^1].DisplayName);
        Assert.True(string.IsNullOrEmpty(box.Text));
        Assert.Equal("İyi günler", vm.Welcome.GreetingText);
        window.Close();
    }

    [AvaloniaFact]
    public void Scan_beam_moves_only_during_a_real_scan()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, _) = CreateReturningUser(null, 9);
        var window = TestHelpers.ShowWindow(vm);
        var beam = Find<Border>(window.GetVisualDescendants().OfType<WelcomeView>().Single(), "ScanBeam");
        Assert.DoesNotContain("scanning", beam.Classes);

        vm.Welcome.SetScannerState(new ScannerState(ScannerStatus.Scanning, "Test", 1, 0.1));
        TestHelpers.Pump();
        Assert.Contains("scanning", beam.Classes);

        vm.Welcome.SetScannerState(new ScannerState(ScannerStatus.Ready, "Test"));
        TestHelpers.Pump();
        Assert.DoesNotContain("scanning", beam.Classes);
        window.Close();
    }

    [AvaloniaFact]
    public void Language_switch_updates_the_welcome_screen_live()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, _) = CreateReturningUser("Ebubekir", 21);
        var window = TestHelpers.ShowWindow(vm);
        Assert.Contains("İyi akşamlar, Ebubekir", TestHelpers.VisibleTexts(window));

        Localizer.Instance.Apply(LanguagePreference.English);
        TestHelpers.Pump();
        var english = TestHelpers.VisibleTexts(window).ToList();
        Assert.Contains("Good evening, Ebubekir", english);
        // P009B-004: eski İngilizce sloganlar da görünümde değil / the old English slogans are not in the view either.
        Assert.DoesNotContain("Scan simply.", english);
        Assert.DoesNotContain("Share freely.", english);
        Assert.Contains("Free and open source", english);
        Assert.Contains("Scanning is not available on this system", english);
        window.Close();
        TestHelpers.ResetGlobals();
    }

    /// <summary>
    /// P009B-006: "Metin tanıma" karşılama aracı dosyayı içe aktarır ve çalışma alanının mevcut OCR menüsünü
    /// (profil düğmesi) açar; OCR motoru çalışmaz. The welcome OCR tool opens the existing workspace OCR menu
    /// after a successful import; the OCR engine itself never runs.
    /// </summary>
    [AvaloniaFact]
    public async Task Ocr_tool_button_opens_the_existing_ocr_menu_in_the_workspace()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var fake = new FakeDocumentServices();
        var source = Path.Combine(FakeDocumentServices.NewDir(), "Belge.pdf");
        File.WriteAllBytes(source, [0]);
        fake.Dialogs.OpenAnswer = [source];
        var (vm, _) = TestHelpers.CreateViewModel(new AppSettings { HasCompletedOnboarding = true },
            showWelcome: true, documents: fake.Services);
        var window = TestHelpers.ShowWindow(vm);
        try
        {
            await vm.OpenOcrToolCommand.ExecuteAsync(null);

            // Çalışma alanı tembel kurulur (LazyViewHost) ve menü açılışı ızgara/düzen geçişine bağlıdır; tek
            // bir Pump() yarış durumuna yol açabilir (P009B-007). Sınırlı sayıda deneme kesin ve asılı kalmaz.
            // Lazy workspace creation and the flyout layout pass can race a single Pump(); a bounded retry is
            // deterministic and never hangs, unlike an unbounded wait.
            WorkspaceView? workspace = null;
            Button? profileButton = null;
            for (var i = 0; i < 20 && profileButton?.Flyout is not { IsOpen: true }; i++)
            {
                TestHelpers.Pump();
                workspace = window.GetVisualDescendants().OfType<WorkspaceView>().SingleOrDefault();
                profileButton = workspace is null ? null : Find<Button>(workspace, "ProfileButton");
            }

            Assert.NotNull(workspace);
            Assert.True(workspace!.IsEffectivelyVisible);
            Assert.NotNull(profileButton);
            Assert.True(profileButton!.Flyout is { IsOpen: true });
        }
        finally
        {
            // Açık kalan bir kaçar menü/pencere sonraki testlerde kalıntı durum bırakabilir; her zaman kapatılır.
            // An open flyout/window left behind could leak state into later tests; always close it.
            var leftoverWorkspace = window.GetVisualDescendants().OfType<WorkspaceView>().SingleOrDefault();
            if (leftoverWorkspace is not null)
            {
                leftoverWorkspace.GetVisualDescendants().OfType<Button>()
                    .FirstOrDefault(b => b.Name == "ProfileButton")?.Flyout?.Hide();
            }

            window.Close();
            vm.Dispose();
        }
    }

    /// <summary>
    /// P009C-013: tasarım tuvali Golden Master içerik oranına (1672x905) hizalandığı için beklenen ölçekler
    /// yeniden hesaplandı; pencere boyutları aynı kaldı, yalnızca s = min(G/1672, Y/905) formülüne göre
    /// güncellendi (eski 1440x900 tuvaline göreydi). Expected scales recomputed because the design canvas is
    /// now aligned to the Golden Master content aspect (1672x905); the window sizes are unchanged, only the
    /// expected values were updated per s = min(W/1672, H/905) (the old values were against the 1440x900
    /// canvas).
    /// </summary>
    [AvaloniaTheory]
    [InlineData(1672, 905, 1.0)]
    [InlineData(1440, 900, 0.8612)]
    [InlineData(800, 480, 0.4785)]
    [InlineData(1920, 1080, 1.1483)]
    [InlineData(1366, 768, 0.8170)]
    [InlineData(960, 600, 0.5742)]
    [InlineData(4000, 3000, 1.5)]
    public void Welcome_scales_with_the_window(double width, double height, double expected) =>
        Assert.Equal(expected, WelcomeView.ScaleFor(new Size(width, height)), 3);

    /// <summary>P009B-007: gövde (tarayıcı sütunu) selamlamayla aynı dikey eksende ortalanır; önceki 350/366
    /// sütun asimetrisi gövdeyi selamlamanın solunda bırakıyordu.
    /// The body (scanner column) stays on the same vertical axis as the greeting; the earlier 350/366 column
    /// split used to leave it shifted left of the greeting.</summary>
    [AvaloniaTheory]
    [InlineData(1366, 697)]
    [InlineData(1920, 1017)]
    [InlineData(800, 480)]
    public void Body_stays_centred_under_the_greeting(double width, double height)
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, _) = CreateReturningUser("Ebubekir", 9);
        var window = TestHelpers.ShowWindow(vm, width, height);
        var welcome = window.GetVisualDescendants().OfType<WelcomeView>().Single();

        var greetingCenter = CenterX(Find<Control>(welcome, "GreetingText"), welcome);
        var scanCenter = CenterX(Find<Control>(welcome, "NewScanCard"), welcome);
        // Independently rounded layout bounds may differ by up to two display units.
        Assert.True(Math.Abs(greetingCenter - scanCenter) <= 2.0,
            $"gövde selamlamadan {Math.Abs(greetingCenter - scanCenter):0.0}px kaymış / body is {Math.Abs(greetingCenter - scanCenter):0.0}px off-centre " +
            $"({greetingCenter:0.0} vs {scanCenter:0.0})");
        window.Close();
    }

    private static double CenterX(Control control, Visual relativeTo) =>
        control.TranslatePoint(new Point(control.Bounds.Width / 2, 0), relativeTo)!.Value.X;

    [AvaloniaTheory]
    [InlineData(1366, 697)]
    [InlineData(960, 560)]
    [InlineData(1920, 1017)]
    public void Welcome_content_stays_inside_the_frame(double width, double height)
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, _) = CreateReturningUser("Ebubekir", 9);
        var window = TestHelpers.ShowWindow(vm, width, height);
        var welcome = window.GetVisualDescendants().OfType<WelcomeView>().Single();
        Assert.Equal(WelcomeView.ScaleFor(welcome.Bounds.Size), welcome.CurrentScale, 3);

        foreach (var name in new[] { "NewScanCard", "ImportCard", "Stage", "PiaLogoButton", "SettingsButton", "FooterVersion" })
        {
            var control = Find<Control>(welcome, name);
            var topLeft = control.TranslatePoint(new Point(0, 0), welcome)!.Value;
            var bottomRight = control.TranslatePoint(new Point(control.Bounds.Width, control.Bounds.Height), welcome)!.Value;
            Assert.True(topLeft.X >= 0 && topLeft.Y >= 0, $"{name} sol/üst taşma / overflow at {topLeft}");
            Assert.True(bottomRight.X <= welcome.Bounds.Width + 0.5 && bottomRight.Y <= welcome.Bounds.Height + 0.5,
                $"{name} sağ/alt taşma / overflow at {bottomRight} in {welcome.Bounds.Size}");
        }

        // P009C-008R1: owner-approved centered footer; keep containment and SVG aspect checks.
        var versionControl = Find<Control>(welcome, "FooterVersion");
        var logoControl = Find<Control>(welcome, "PiaLogoButton");
        var infoRow = Assert.IsType<StackPanel>(versionControl.Parent);
        var logoBottom = logoControl.TranslatePoint(new Point(0, logoControl.Bounds.Height), welcome)!.Value.Y;
        var infoTop = infoRow.TranslatePoint(new Point(0, 0), welcome)!.Value.Y;
        Assert.True(Math.Abs(CenterX(logoControl, welcome) - welcome.Bounds.Width / 2) <= 2.0, "Logo must be centered");
        Assert.True(Math.Abs(CenterX(infoRow, welcome) - welcome.Bounds.Width / 2) <= 2.0, "Footer text row must be centered");
        Assert.True(logoBottom <= infoTop + 0.5, "Footer text must be below logo without overlap");
        var tools = Find<Control>(welcome, "ToolGrid");
        var toolsBottom = tools.TranslatePoint(new Point(0, tools.Bounds.Height), welcome)!.Value.Y;
        Assert.True(toolsBottom <= logoControl.TranslatePoint(new Point(0, 0), welcome)!.Value.Y + 0.5, "PDF tools must not overlap footer");
        // P009C-014: logo 102 -> 160 (Golden Master layout-spec.json pia_logo hedefi); SVG viewBox oranı korunur.
        Assert.Equal(160 * 261.49 / 739.05, Find<Control>(welcome, "PiaLogo").Bounds.Height, 0.5);

        window.Close();
    }

    /// <summary>
    /// P009C-018: PİA grubu artık (başlık/gövde satırlarının gerçek Auto yükseklikleri ne olursa olsun) bir
    /// yıldız ayracıyla alta sabitlenir, böylece sürüm satırı Çerçeve'nin alt çizgisine yakın kalır — ne
    /// çizgiyi aşar ne de eskisi gibi ortada belirsizce yüzer. PDF karoları ile çakışmaz (mevcut
    /// Welcome_content_stays_inside_the_frame testi bunu zaten kapsıyor).
    /// The PIA group now bottom-anchors via a star spacer regardless of the header/greeting/tools rows'
    /// actual Auto heights, so the version line stays close to the Frame's lower edge — never past it, never
    /// floating indefinitely like before. It still never overlaps the PDF tiles (already covered by
    /// Welcome_content_stays_inside_the_frame).
    /// </summary>
    [AvaloniaTheory]
    [InlineData(WelcomeView.DesignWidth, WelcomeView.DesignHeight)] // master
    [InlineData(1440, 860)] // normal
    [InlineData(960, 560)]
    [InlineData(800, 480)] // minimum
    public void Footer_group_bottom_anchors_near_the_frames_lower_line(double width, double height)
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, _) = CreateReturningUser("Ebubekir", 9);
        var window = TestHelpers.ShowWindow(vm, width, height);
        var welcome = window.GetVisualDescendants().OfType<WelcomeView>().Single();

        var frame = Find<Border>(welcome, "Frame");
        var versionRow = Assert.IsType<StackPanel>(Find<Control>(welcome, "FooterVersion").Parent);
        var frameBottom = frame.TranslatePoint(new Point(0, frame.Bounds.Height), welcome)!.Value.Y;
        var versionBottom = versionRow.TranslatePoint(new Point(0, versionRow.Bounds.Height), welcome)!.Value.Y;
        var scale = welcome.CurrentScale;

        Assert.True(versionBottom <= frameBottom + 0.5,
            $"sürüm satırı çerçeve çizgisini aşmamalı / version line must not cross the frame line " +
            $"(versionBottom {versionBottom:0.0} vs frameBottom {frameBottom:0.0})");
        var tools = Find<Control>(welcome, "ToolGrid");
        var logo = Find<Control>(welcome, "PiaLogoButton");
        var toolsBottom = tools.TranslatePoint(new Point(0, tools.Bounds.Height), welcome)!.Value.Y;
        var logoTop = logo.TranslatePoint(new Point(0, 0), welcome)!.Value.Y;
        Assert.True(toolsBottom <= logoTop + 0.5, $"Footer overlaps tools: {toolsBottom:0.0} > {logoTop:0.0}");
        var gapInDesignUnits = (frameBottom - versionBottom) / scale;
        Assert.True(gapInDesignUnits is >= 0 and <= 30,
            $"sürüm satırı çizgiye yakın kalmalı, eskisi gibi ortada yüzmemeli / version line must stay close " +
            $"to the frame line, not float indefinitely (gap {gapInDesignUnits:0.0} logical px)");

        window.Close();
    }

    /// <summary>P009B-013: tarama sonucu/hata bandı, altındaki banttan ayrılmış sabit bir yuvada görünür; yuva
    /// bant gizliyken de yerini korur, bu yüzden hazır/sonuç sahneleri aynı konumda kalır ve kağıt panelleri ne
    /// kırpılır ne de PDF Araçları başlığıyla çakışır.
    /// The scan result/error banner lives in a fixed-size slot that keeps its place even while hidden, so the
    /// ready and result scenes stay at the same position and the paper panels neither clip nor overlap the PDF
    /// Tools heading.</summary>
    [AvaloniaFact]
    public void Scan_result_banner_does_not_shift_the_scene_or_overlap_the_pdf_tools()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, _) = CreateReturningUser("Ebubekir", 9);
        var window = TestHelpers.ShowWindow(vm);
        var welcome = window.GetVisualDescendants().OfType<WelcomeView>().Single();

        var scanCard = Find<Control>(welcome, "NewScanCard");
        var scanLabel = Find<Control>(welcome, "DeviceScanLabelText");
        var stage = Find<Control>(welcome, "Stage");
        var toolsHeading = Find<Control>(welcome, "PdfToolsHeading");

        double TopY(Control c) => c.TranslatePoint(new Point(0, 0), welcome)!.Value.Y;
        double BottomY(Control c) => c.TranslatePoint(new Point(0, c.Bounds.Height), welcome)!.Value.Y;

        Assert.False(vm.HasWelcomeMessage); // hazır durum: bant henüz yok / ready state: no banner yet
        var readyScanCardY = TopY(scanCard);
        var readyStageY = TopY(stage);
        Assert.True(BottomY(scanLabel) <= TopY(toolsHeading) + 0.5,
            $"hazır durumda tarama etiketi başlıkla çakışıyor / ready state overlaps the heading");

        vm.ScanMessageTitle = "Tarama tamamlandı (3 sayfa)";
        vm.ScanMessageBody = null;
        TestHelpers.Pump();
        Assert.True(vm.HasWelcomeMessage);

        Assert.Equal(readyScanCardY, TopY(scanCard), 1);
        Assert.Equal(readyStageY, TopY(stage), 1);
        Assert.True(BottomY(scanLabel) <= TopY(toolsHeading) + 0.5,
            $"sonuç durumunda tarama etiketi başlıkla çakışıyor / result state overlaps the heading");

        var messageBanner = Find<Border>(welcome, "WelcomeScanMessage");
        Assert.True(messageBanner.IsEffectivelyVisible);

        vm.DismissScanMessageCommand.Execute(null);
        TestHelpers.Pump();
        Assert.False(vm.HasWelcomeMessage);
        Assert.Equal(readyScanCardY, TopY(scanCard), 1);
        Assert.Equal(readyStageY, TopY(stage), 1);

        window.Close();
    }

    /// <summary>
    /// P009C-018: bant artık üst çubuğun kendi (Auto,*,Auto) sütun yapısından bağımsız, selamlama/tarayıcıyla
    /// aynı tam genişlikli hücrede ortalanır; marka ve ayarlar/destek sütunlarının genişlikleri birbirinden
    /// farklı olsa da bandın merkezi kaymaz. Ana/normal/en küçük pencere boyutlarında ve iptal/uzun
    /// başarı/uzun hata mesajlarıyla doğrulanır.
    /// The banner now centers on the same full-width cell as the greeting/scanner, independent of the header's
    /// own (Auto,*,Auto) column layout; its centre must not drift even though the brand and settings/support
    /// columns differ in width. Checked at the master/normal/minimum viewport sizes, with a cancellation
    /// message and long success/error messages.
    /// </summary>
    [AvaloniaTheory]
    [InlineData(WelcomeView.DesignWidth, WelcomeView.DesignHeight)] // master
    [InlineData(1440, 860)] // normal
    [InlineData(960, 560)] // minimum
    public void Scan_result_banner_is_truly_centered_on_the_welcome_view(double width, double height)
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, _) = CreateReturningUser("Ebubekir", 9);
        var window = TestHelpers.ShowWindow(vm, width, height);
        var welcome = window.GetVisualDescendants().OfType<WelcomeView>().Single();

        void AssertBannerCentered(string because)
        {
            TestHelpers.Pump();
            Assert.True(vm.HasWelcomeMessage, because);
            var banner = Find<Border>(welcome, "WelcomeScanMessage");
            Assert.True(banner.IsEffectivelyVisible, because);
            var bannerCenter = CenterX(banner, welcome);
            var greetingCenter = CenterX(Find<Control>(welcome, "GreetingText"), welcome);
            Assert.True(Math.Abs(bannerCenter - greetingCenter) <= 2.0,
                $"{because}: bant {Math.Abs(bannerCenter - greetingCenter):0.0}px kaymış / banner is " +
                $"{Math.Abs(bannerCenter - greetingCenter):0.0}px off-centre ({bannerCenter:0.0} vs {greetingCenter:0.0})");
        }

        vm.ScanMessageTitle = "Tarama iptal edildi";
        vm.ScanMessageBody = null;
        vm.IsScanMessageError = false;
        AssertBannerCentered("iptal / cancellation");

        vm.ScanMessageTitle = "Tarama tamamlandı — belge PDF olarak dışa aktarıldı ve kaydedildi";
        vm.ScanMessageBody = "Toplam 24 sayfa işlendi, çıktı belgeler klasörüne yazıldı ve önizleme için açılmaya hazır.";
        vm.IsScanMessageError = false;
        AssertBannerCentered("uzun başarı / long success");

        vm.ScanMessageTitle = "Tarama başarısız oldu — cihazla bağlantı tarama sırasında kesildi";
        vm.ScanMessageBody = "Lütfen USB bağlantısını denetleyip cihazı yeniden açtıktan sonra taramayı tekrar deneyin.";
        vm.IsScanMessageError = true;
        AssertBannerCentered("uzun hata / long error");

        window.Close();
    }

    /// <summary>P009B-013: sonuç bandı görünürken de içerik çerçeve içinde kalır, küçük pencerede bile / the
    /// content still stays inside the frame while the result banner is visible, even on a small window.</summary>
    [AvaloniaTheory]
    [InlineData(1366, 697)]
    [InlineData(960, 560)]
    public void Welcome_content_stays_inside_the_frame_with_the_result_banner_visible(double width, double height)
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, _) = CreateReturningUser("Ebubekir", 9);
        var window = TestHelpers.ShowWindow(vm, width, height);
        var welcome = window.GetVisualDescendants().OfType<WelcomeView>().Single();

        vm.ScanMessageTitle = "Tarama iptal edildi";
        vm.ScanMessageBody = null;
        TestHelpers.Pump();
        Assert.True(vm.HasWelcomeMessage);

        foreach (var name in new[] { "NewScanCard", "ImportCard", "Stage", "PiaLogoButton", "SettingsButton", "FooterVersion", "WelcomeScanMessage" })
        {
            var control = Find<Control>(welcome, name);
            var topLeft = control.TranslatePoint(new Point(0, 0), welcome)!.Value;
            var bottomRight = control.TranslatePoint(new Point(control.Bounds.Width, control.Bounds.Height), welcome)!.Value;
            Assert.True(topLeft.X >= 0 && topLeft.Y >= 0, $"{name} sol/üst taşma / overflow at {topLeft}");
            Assert.True(bottomRight.X <= welcome.Bounds.Width + 0.5 && bottomRight.Y <= welcome.Bounds.Height + 0.5,
                $"{name} sağ/alt taşma / overflow at {bottomRight} in {welcome.Bounds.Size}");
        }

        window.Close();
    }

    /// <summary>
    /// P009C-013: Golden Master içerik oranıyla birebir eşleşen (1672x905) pencerede tasarım tuvali tam ölçekte
    /// (s=1.0) uygulanır; böylece baykuş boyu ve sol/sağ panel simetrisi referanstaki normalize bölgelerle
    /// doğrudan karşılaştırılabilir (yaklaşık, piksel-kusursuz değil). A window matching the Golden Master
    /// content aspect exactly (1672x905) applies the design canvas at 1:1 scale, so the owl's size and the
    /// left/right panel symmetry can be checked directly against the reference's normalized regions
    /// (approximate, not pixel-perfect).
    /// </summary>
    [AvaloniaFact]
    public void Brand_owl_and_panel_symmetry_match_the_golden_master_targets()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, _) = CreateReturningUser("Ebubekir", 9);
        var window = TestHelpers.ShowWindow(vm, WelcomeView.DesignWidth, WelcomeView.DesignHeight);
        var welcome = window.GetVisualDescendants().OfType<WelcomeView>().Single();
        // Pencere kromu/kenarlığı tam tasarım boyutundan sapabileceğinden, gerçek sınırlardan hesaplanan
        // ölçekle karşılaştırılır (donanımsız pencerede genelde 1.0'a çok yakın) / window chrome/borders may
        // shift the client area slightly off the exact design size, so this compares against the scale
        // computed from the real bounds (typically very close to 1.0 in the headless window).
        Assert.Equal(WelcomeView.ScaleFor(welcome.Bounds.Size), welcome.CurrentScale, 3);
        Assert.True(welcome.CurrentScale > 0.97, $"beklenmedik ölçek / unexpected scale {welcome.CurrentScale}");

        var owl = Find<Control>(welcome, "HeaderOwl");
        Assert.InRange(owl.Bounds.Height, 108, 120); // Golden Master hedefi ~110-118px / target ~110-118px

        var greeting = Find<TextBlock>(welcome, "GreetingText");
        Assert.Equal(54, greeting.FontSize); // Golden Master hedefi ~52-56px / target ~52-56px

        var statusPill = Find<Control>(welcome, "StatusPill");
        var importCard = Find<Control>(welcome, "ImportCard");
        var leftInset = statusPill.TranslatePoint(new Point(0, 0), welcome)!.Value.X;
        var rightInset = welcome.Bounds.Width - importCard.TranslatePoint(new Point(importCard.Bounds.Width, 0), welcome)!.Value.X;
        Assert.True(Math.Abs(leftInset - rightInset) <= 4.0,
            $"paneller simetrik değil / panels are not symmetric (left {leftInset:0.0} vs right {rightInset:0.0})");

        window.Close();
    }

    /// <summary>
    /// P009C-014: alt çizgi (footer-rule.svg'ye sadık) logo ile sürüm/lisans satırı arasında, ortalanmış ve
    /// çerçeve içinde kalır; sıralama ve kapsama doğrulanır (tıklama almadığından ayrıca kontrol edilmez, bkz.
    /// cornerMark testi). The footer rule (faithful to footer-rule.svg) sits between the logo and the
    /// version/licence line, centered and inside the frame; order and containment are checked (it is never
    /// hit-tested, like the cornerMark test already covers for similar decorations).
    /// </summary>
    [AvaloniaTheory]
    [InlineData(1440, 860)]
    [InlineData(1672, 905)]
    [InlineData(800, 480)]
    public void Footer_rule_sits_between_the_logo_and_the_version_line(double width, double height)
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, _) = CreateReturningUser("Ebubekir", 9);
        var window = TestHelpers.ShowWindow(vm, width, height);
        var welcome = window.GetVisualDescendants().OfType<WelcomeView>().Single();

        var logo = Find<Control>(welcome, "PiaLogoButton");
        var rule = Find<Control>(welcome, "FooterRule");
        var versionRow = Assert.IsType<StackPanel>(Find<Control>(welcome, "FooterVersion").Parent);

        double TopY(Control c) => c.TranslatePoint(new Point(0, 0), welcome)!.Value.Y;
        double BottomY(Control c) => c.TranslatePoint(new Point(0, c.Bounds.Height), welcome)!.Value.Y;

        Assert.True(BottomY(logo) <= TopY(rule) + 0.5, "çizgi logonun altında olmalı / rule must be below the logo");
        Assert.True(BottomY(rule) <= TopY(versionRow) + 0.5,
            "çizgi sürüm satırının üstünde olmalı / rule must be above the version line");
        Assert.True(Math.Abs(CenterX(rule, welcome) - welcome.Bounds.Width / 2) <= 2.0, "Çizgi ortalanmalı / rule must be centered");
        Assert.True(TopY(rule) >= 0 && BottomY(rule) <= welcome.Bounds.Height + 0.5, "Çizgi çerçeve içinde kalmalı / rule must stay inside the frame");
        Assert.True(BottomY(versionRow) <= welcome.Bounds.Height + 0.5, "Footer text must remain inside viewport");
        Assert.False(rule.IsHitTestVisible);
        window.Close();
    }

    /// <summary>
    /// P009C-014: altı PDF aracı eşit boyutlu, araç ızgarasının içinde kalır ve birbiriyle çakışmaz / the six
    /// PDF tools are equally sized, stay inside the tool grid and never overlap each other.
    /// </summary>
    [AvaloniaFact]
    public void Pdf_tiles_are_six_equal_tiles_within_the_tool_grid()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, _) = CreateReturningUser("Ebubekir", 9);
        var window = TestHelpers.ShowWindow(vm);
        var welcome = window.GetVisualDescendants().OfType<WelcomeView>().Single();

        var grid = Find<Control>(welcome, "ToolGrid");
        var gridTopLeft = grid.TranslatePoint(new Point(0, 0), welcome)!.Value;
        var gridBottomRight = grid.TranslatePoint(new Point(grid.Bounds.Width, grid.Bounds.Height), welcome)!.Value;

        var tiles = PdfTileNames.Select(name => Find<Control>(welcome, name)).ToList();

        Assert.Equal(6, tiles.Count);
        var widths = tiles.Select(t => t.Bounds.Width).ToList();
        var heights = tiles.Select(t => t.Bounds.Height).ToList();
        Assert.All(widths, w => Assert.Equal(widths[0], w, 1));
        Assert.All(heights, h => Assert.Equal(heights[0], h, 1));

        foreach (var tile in tiles)
        {
            var topLeft = tile.TranslatePoint(new Point(0, 0), welcome)!.Value;
            var bottomRight = tile.TranslatePoint(new Point(tile.Bounds.Width, tile.Bounds.Height), welcome)!.Value;
            Assert.True(topLeft.X >= gridTopLeft.X - 0.5 && topLeft.Y >= gridTopLeft.Y - 0.5,
                $"{tile.Name} ızgara dışına taşıyor / overflows the grid at {topLeft}");
            Assert.True(bottomRight.X <= gridBottomRight.X + 0.5 && bottomRight.Y <= gridBottomRight.Y + 0.5,
                $"{tile.Name} ızgara dışına taşıyor / overflows the grid at {bottomRight}");
        }

        for (var i = 0; i < tiles.Count; i++)
        {
            for (var j = i + 1; j < tiles.Count; j++)
            {
                var a = tiles[i].TranslatePoint(new Point(0, 0), welcome)!.Value;
                var b = tiles[j].TranslatePoint(new Point(0, 0), welcome)!.Value;
                var end = tiles[i].TranslatePoint(new Point(tiles[i].Bounds.Width, tiles[i].Bounds.Height), welcome)!.Value;
                Assert.True(Math.Abs(a.X - b.X) >= end.X - a.X - 0.5 || Math.Abs(a.Y - b.Y) >= end.Y - a.Y - 0.5,
                    $"{tiles[i].Name} ve {tiles[j].Name} çakışıyor / {tiles[i].Name} and {tiles[j].Name} overlap");
            }
        }

        window.Close();
    }

    private static (App.ViewModels.MainWindowViewModel Vm, List<AppSettings> Saved) CreateReturningUser(string? name, int hour) =>
        TestHelpers.CreateViewModel(new AppSettings { HasCompletedOnboarding = true, DisplayName = name },
            showWelcome: true, clock: new FakeClock(hour));

    private static T Find<T>(Visual root, string name)
        where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    /// <summary>Gerçek fare tıklaması (komut da çalışır) / real mouse click (also runs the command).</summary>
    private static void Click(Button button)
    {
        var window = (Window)TopLevel.GetTopLevel(button)!;
        var center = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
        window.MouseMove(center);
        window.MouseDown(center, MouseButton.Left);
        window.MouseUp(center, MouseButton.Left);
    }
}
