using BilgeScan.App.Localization;
using BilgeScan.App.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BilgeScan.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    public bool CanConfigureWindowsOpenWith => OperatingSystem.IsWindows()
        && Updates?.IsInstalled == true && Updates.IsPortable == false
        && WindowsOpenWithRegistration.InstalledExecutable() is not null;

    [ObservableProperty]
    private string? _windowsOpenWithStatus;

    [ObservableProperty]
    private string? _quickRegistrationStatus;

    internal void EnsureWindowsQuickRegistration()
    {
        if (!OperatingSystem.IsWindows() || !CanConfigureWindowsOpenWith) return;
        if (Settings.WindowsQuickActionsEnabled)
            ConfigureWindowsQuick("register");
        else
            QuickRegistrationStatus = Localizer.Instance["Quick_Removed"];
    }

    [RelayCommand]
    private void ConfigureWindowsQuick(string? action)
    {
        if (!OperatingSystem.IsWindows() || !CanConfigureWindowsOpenWith || action is not ("register" or "remove")) return;
        try
        {
            var enabled = action == "register";
            WindowsQuickRegistration.SetCurrentUser(enabled, Localizer.Instance["Quick_Title"]);
            if (Settings.WindowsQuickActionsEnabled != enabled)
                Persist(Settings with { WindowsQuickActionsEnabled = enabled });
            QuickRegistrationStatus = Localizer.Instance[action == "register" ? "Quick_Registered" : "Quick_Removed"];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or InvalidOperationException)
        {
            QuickRegistrationStatus = Localizer.Instance["OpenWith_Failed"];
        }
    }

    [RelayCommand]
    private void ConfigureWindowsOpenWith(string? action)
    {
        if (!OperatingSystem.IsWindows() || !CanConfigureWindowsOpenWith ||
            action is not ("register" or "remove"))
            return;

        try
        {
            WindowsOpenWithRegistration.SetCurrentUser(action == "register");
            WindowsOpenWithStatus = Localizer.Instance[action == "register"
                ? "OpenWith_Registered" : "OpenWith_Removed"];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or InvalidOperationException)
        {
            WindowsOpenWithStatus = Localizer.Instance["OpenWith_Failed"];
        }
    }
}
