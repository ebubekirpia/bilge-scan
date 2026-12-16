using Avalonia.Controls;
using Avalonia.Threading;
using BilgeScan.App.ViewModels;

namespace BilgeScan.App.Services;

internal static class StartupShellImport
{
    internal static void Queue(Window window, MainWindowViewModel vm, IReadOnlyList<string> files)
    {
        if (files.Count == 0)
            return;

        // Only exists while a startup request is pending. Do not race recovery/onboarding.
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        var checking = false;
        EventHandler? closed = null;
        void Stop()
        {
            timer.Stop();
            window.Closed -= closed;
        }
        closed = (_, _) => Stop();
        window.Closed += closed;
        timer.Tick += async (_, _) =>
        {
            if (checking)
                return;
            checking = true;
            try
            {
                if (await vm.TryAcceptShellImportAsync(files).ConfigureAwait(true))
                    Stop();
            }
            finally
            {
                checking = false;
            }
        };
        timer.Start();
    }
}
