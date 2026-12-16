using Avalonia.Headless.XUnit;
using BilgeScan.App.ViewModels;
using BilgeScan.Core.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Documents;

public sealed class StartupShellImportTests
{
    [AvaloniaFact]
    public async Task Pending_shell_import_is_not_discarded_during_recovery()
    {
        var fake = new FakeDocumentServices();
        var (vm, _) = TestHelpers.CreateViewModel(new AppSettings { HasCompletedOnboarding = true },
            showWelcome: true, documents: fake.Services);
        try
        {
            vm.IsRecoveryOpen = true;
            Assert.False(await vm.TryAcceptShellImportAsync(["test.pdf"]));
            Assert.Empty(fake.Importer.Calls);
            vm.IsRecoveryOpen = false;
            Assert.True(await vm.TryAcceptShellImportAsync(["test.pdf"]));
            Assert.Single(fake.Importer.Calls);
        }
        finally { vm.Dispose(); }
    }
}
