using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace BilgeScan.App.Views;

public sealed partial class SettingsDialogView : UserControl
{
    public SettingsDialogView()
    {
        InitializeComponent();
        // P007B-R2: açma süresi ölçümü (BILGESCAN_TRACE_STARTUP kapalıysa hiçbir şey yapmaz)
        PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && IsVisible)
            {
                StartupTrace.Mark("S2-ayarlar-gorunur");
                void OnLayout(object? s, EventArgs a)
                {
                    LayoutUpdated -= OnLayout;
                    StartupTrace.Mark("S3-ayarlar-yerlesim");
                    if (TopLevel.GetTopLevel(this) is { } top)
                    {
                        top.RequestAnimationFrame(_ => StartupTrace.Mark("S4-ayarlar-sonraki-kare"));
                    }
                }

                LayoutUpdated += OnLayout;
            }
        };
    }
}
