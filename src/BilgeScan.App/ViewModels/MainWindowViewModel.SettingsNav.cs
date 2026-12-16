using BilgeScan.App.Localization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BilgeScan.App.ViewModels;

/// <summary>
/// P017A: Ayarlar iletişim kutusundaki kategori gezinmesi (uzun dikey listenin yerine). Kategoriler yalnızca
/// mevcut denetimler için açılır; yeni ayar icat edilmez.
/// P017A: category navigation for the Settings dialog, replacing the long vertical list. Categories only cover
/// existing controls; no new settings are invented.
/// </summary>
public partial class MainWindowViewModel
{
    public IReadOnlyList<OptionItem> SettingsCategoryOptions { get; private set; } = [];

    [ObservableProperty]
    private OptionItem _selectedSettingsCategoryOption = null!;

    private void InitializeSettingsNav()
    {
        var loc = Localizer.Instance;
        SettingsCategoryOptions =
        [
            new OptionItem(SettingsCategory.General, () => loc["Settings_Category_General"]),
            new OptionItem(SettingsCategory.ScanProfiles, () => loc["Settings_Category_ScanProfiles"]),
            new OptionItem(SettingsCategory.Ocr, () => loc["Settings_Category_Ocr"]),
            new OptionItem(SettingsCategory.Appearance, () => loc["Settings_Category_Appearance"]),
            new OptionItem(SettingsCategory.Shortcuts, () => loc["Settings_Category_Shortcuts"]),
            new OptionItem(SettingsCategory.SecurityUpdate, () => loc["Settings_Category_SecurityUpdate"]),
            new OptionItem(SettingsCategory.About, () => loc["Settings_Category_About"]),
        ];
#pragma warning disable MVVMTK0034
        _selectedSettingsCategoryOption = SettingsCategoryOptions[0];
#pragma warning restore MVVMTK0034
    }

    public bool IsGeneralCategorySelected => SelectedSettingsCategoryOption.Value is SettingsCategory.General;

    public bool IsScanProfilesCategorySelected => SelectedSettingsCategoryOption.Value is SettingsCategory.ScanProfiles;

    public bool IsOcrCategorySelected => SelectedSettingsCategoryOption.Value is SettingsCategory.Ocr;

    public bool IsAppearanceCategorySelected => SelectedSettingsCategoryOption.Value is SettingsCategory.Appearance;

    public bool IsShortcutsCategorySelected => SelectedSettingsCategoryOption.Value is SettingsCategory.Shortcuts;

    public bool IsSecurityUpdateCategorySelected => SelectedSettingsCategoryOption.Value is SettingsCategory.SecurityUpdate;

    public bool IsAboutCategorySelected => SelectedSettingsCategoryOption.Value is SettingsCategory.About;

    partial void OnSelectedSettingsCategoryOptionChanged(OptionItem value)
    {
        OnPropertyChanged(nameof(IsGeneralCategorySelected));
        OnPropertyChanged(nameof(IsScanProfilesCategorySelected));
        OnPropertyChanged(nameof(IsOcrCategorySelected));
        OnPropertyChanged(nameof(IsAppearanceCategorySelected));
        OnPropertyChanged(nameof(IsShortcutsCategorySelected));
        OnPropertyChanged(nameof(IsSecurityUpdateCategorySelected));
        OnPropertyChanged(nameof(IsAboutCategorySelected));
    }
}

/// <summary>Ayarlar kategorisi anahtarı / settings category key.</summary>
public enum SettingsCategory
{
    General,
    ScanProfiles,
    Appearance,
    Shortcuts,
    SecurityUpdate,
    About,
    Ocr,
}
