using System.Windows.Input;

namespace BilgeScan.App.Services;

/// <summary>
/// Metin girişinde odak varken çalışmayan kısayol komutu: Delete, Ctrl+A, Ctrl+Z gibi tuşlar metin kutusunda metni
/// düzenler, belgeye uygulanmaz. Shortcut command that stays inactive while a text box has focus.
/// </summary>
public sealed class TextFocusGuardCommand(ICommand inner, Func<bool> isTextFocused) : ICommand
{
    public event EventHandler? CanExecuteChanged
    {
        add => inner.CanExecuteChanged += value;
        remove => inner.CanExecuteChanged -= value;
    }

    public bool CanExecute(object? parameter) => !isTextFocused() && inner.CanExecute(parameter);

    public void Execute(object? parameter)
    {
        if (CanExecute(parameter))
        {
            inner.Execute(parameter);
        }
    }
}
