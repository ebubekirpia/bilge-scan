using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BilgeScan.App.Services;
using BilgeScan.App.ViewModels;

namespace BilgeScan.App.Views;

/// <summary>
/// Ana pencere: karşılama, çalışma alanı ve iletişim kutusu katmanlarını barındırır; merkezi kısayolları bağlar
/// ve küçük ekranlarda pencereyi büyütür.
/// Main window: hosts the welcome, workspace and dialog layers, binds the central shortcuts and maximises on
/// small screens.
/// </summary>
public sealed partial class MainWindow : Window
{
    private MainWindowViewModel? _viewModel;
    private readonly List<KeyBinding> _shortcutBindings = [];
    private bool _exitConfirmed;
    private InputElement? _preDialogFocus;

    public MainWindow()
    {
        InitializeComponent();
        DialogBackdrop.PointerPressed += (_, _) => _viewModel?.CloseDialogCommand.Execute(null);
        Opened += (_, _) => MaximizeOnSmallScreens();

        // P004: dosyaları pencerenin her yerine bırakarak içe aktarma (karşılamada yeni belge, çalışma alanında ekleme)
        DragDrop.SetAllowDrop(this, true);
        DragDrop.AddDragOverHandler(this, OnDragOver);
        DragDrop.AddDropHandler(this, OnDrop);
        AddHandler(KeyDownEvent, OnPasteImageKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    private bool _pasteInProgress;

    private async void OnPasteImageKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || e.Key != Key.V || e.KeyModifiers != KeyModifiers.Control ||
            FocusManager?.GetFocusedElement() is TextBox ||
            _viewModel is not { CanPasteImage: true } vm || Clipboard is not { } clipboard)
        {
            return;
        }

        e.Handled = true;
        if (_pasteInProgress)
        {
            return;
        }

        _pasteInProgress = true;
        try
        {
            using var bitmap = await clipboard.TryGetBitmapAsync().ConfigureAwait(true);
            if (ReferenceEquals(vm, _viewModel))
            {
                await vm.ImportClipboardImageAsync(bitmap).ConfigureAwait(true);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            vm.ReportClipboardFailure();
        }
        finally
        {
            _pasteInProgress = false;
        }
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = _viewModel?.ImportFilesCommand.CanExecute(null) == true && e.DataTransfer.Contains(DataFormat.File)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        if (_viewModel is null || !_viewModel.ImportFilesCommand.CanExecute(null))
        {
            return;
        }

        var paths = (e.DataTransfer.TryGetFiles() ?? []).Select(f => f.TryGetLocalPath()).OfType<string>()
            .Where(File.Exists).ToList();
        e.Handled = true;
        if (paths.Count > 0)
        {
            await _viewModel.ImportPathsAsync(paths).ConfigureAwait(true);
        }
    }

    /// <summary>Küçük ekranlarda otomatik büyütme (doğrulama modunda kapalı) / auto-maximise on small screens.</summary>
    public bool AutoMaximize { get; set; } = true;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_viewModel is not null)
        {
            _viewModel.ExitConfirmed -= OnExitConfirmed;
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _viewModel = DataContext as MainWindowViewModel;
        if (_viewModel is not null)
        {
            _viewModel.ExitConfirmed += OnExitConfirmed;
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        }

        BindShortcuts();
        AppShortcuts.Live.Changed += OnShortcutsChanged;

        // Kısayol yakalama sırasında tuş, kısayol bağlamalarından önce (tünel aşamasında) işlenir (OI-17)
        // While capturing a new shortcut the key is taken in the tunnel phase, before any key binding
        AddHandler(KeyDownEvent, OnCaptureKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    /// <summary>
    /// İletişim kutusu açıldığında odak içine taşınır; kapanınca tetikleyen denetime geri döner (P017A).
    /// When a dialog opens, focus moves inside it; on close it returns to the control that opened it.
    /// </summary>
    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_viewModel is null || e.PropertyName != nameof(MainWindowViewModel.IsAnyDialogOpen))
        {
            return;
        }

        if (_viewModel.IsAnyDialogOpen)
        {
            _preDialogFocus = FocusManager?.GetFocusedElement() as InputElement;
            Dispatcher.UIThread.Post(FocusFirstDialogElement, DispatcherPriority.Background);
        }
        else
        {
            var target = _preDialogFocus;
            _preDialogFocus = null;
            if (target is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true })
            {
                Dispatcher.UIThread.Post(() => target.Focus(), DispatcherPriority.Background);
            }
        }
    }

    private void FocusFirstDialogElement()
    {
        var target = DialogOverlayPanel.GetVisualDescendants().OfType<InputElement>()
            .FirstOrDefault(c => c.Focusable && c.IsEffectivelyVisible && c.IsEffectivelyEnabled);
        target?.Focus();
    }

    private void OnExitConfirmed(object? sender, EventArgs e)
    {
        AppShortcuts.Live.Changed -= OnShortcutsChanged;
        _exitConfirmed = true;
        Close();
    }

    /// <summary>
    /// Kısayollar <see cref="AppShortcuts"/> tablosundan bağlanır. Komutların CanExecute koşulu, hazır olmayan
    /// işlemlerin ve bağlama uymayan kısayolların (iletişim kutusu, tanışma kartı, etkin tarama) çalışmasını
    /// engeller. Shortcuts come from the central table; CanExecute keeps unavailable ones inactive.
    /// </summary>
    private void OnShortcutsChanged(object? sender, EventArgs e) => BindShortcuts();

    private void OnCaptureKeyDown(object? sender, KeyEventArgs e)
    {
        if (_viewModel is { IsCapturingShortcut: true } && _viewModel.HandleShortcutKey(e.Key, e.KeyModifiers))
        {
            e.Handled = true;
        }
    }

    private void BindShortcuts()
    {
        foreach (var binding in _shortcutBindings)
        {
            KeyBindings.Remove(binding);
        }

        _shortcutBindings.Clear();
        if (_viewModel is null)
        {
            return;
        }

        foreach (var (action, gesture) in AppShortcuts.Gestures.Concat(AppShortcuts.AlternateGestures))
        {
            var command = _viewModel.CommandFor(action);
            if (AppShortcuts.TextSensitive.Contains(action))
            {
                // Metin kutusunda (ör. "Git", ad alanı) düzenleme kısayolları sayfalara uygulanmaz
                command = new TextFocusGuardCommand(command, () => FocusManager?.GetFocusedElement() is TextBox);
            }

            var binding = new KeyBinding { Gesture = gesture, Command = command };
            _shortcutBindings.Add(binding);
            KeyBindings.Add(binding);
        }

        // Profil kısayolları (P007B): her biri kendi profilinin taramasını doğrudan başlatır
        foreach (var (profileId, gesture) in AppShortcuts.Live.ProfileGestures)
        {
            var binding = new KeyBinding { Gesture = gesture, Command = _viewModel.ScanCommandForProfile(profileId) };
            _shortcutBindings.Add(binding);
            KeyBindings.Add(binding);
        }
    }

    /// <summary>
    /// Kaydedilmemiş gerçek sayfalar varken pencere hemen kapanmaz; önce onay istenir (sayfalar sessizce silinmez).
    /// With unsaved real pages the window asks first; pages are never removed silently.
    /// </summary>
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (!_exitConfirmed && _viewModel is not null && !_viewModel.RequestExit())
        {
            e.Cancel = true;
            return;
        }

        (WorkspaceHost.Content as WorkspaceView)?.PersistLayout();
        base.OnClosing(e);
    }

    /// <summary>
    /// Çalışma alanı görünümünü henüz kurulmadıysa kurar (ilk kare çizildikten sonra, boşta çağrılır; ilk pencere beklemez).
    /// Kullanıcı daha önce çalışma alanına geçerse görünüm o anda kurulur. / Builds the workspace view in the background.
    /// </summary>
    public void PrepareWorkspace() => WorkspaceHost.EnsureCreated();

    /// <summary>1366×768 gibi ekranlarda pencere çalışma alanına sığmazsa büyütülür.</summary>
    private void MaximizeOnSmallScreens()
    {
        var screen = Screens.ScreenFromWindow(this);
        if (screen is null || !AutoMaximize)
        {
            return;
        }

        var workingArea = screen.WorkingArea.Size.ToSize(screen.Scaling);
        if (workingArea.Width < Width + 40 || workingArea.Height < Height + 60)
        {
            WindowState = WindowState.Maximized;
        }
    }
}
