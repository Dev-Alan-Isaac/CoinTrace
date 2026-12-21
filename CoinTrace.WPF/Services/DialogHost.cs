using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CoinTrace.WPF.Services;

/// <summary>
/// A dialog is a view model shown as a card over the main window (MainWindow binds to
/// <see cref="DialogHost.Current"/>; App.xaml maps each dialog type to its view).
/// <see cref="DialogHost.ShowAsync"/> completes when the dialog closes: true = saved / confirmed.
/// </summary>
public abstract partial class DialogViewModel : ObservableObject
{
    private TaskCompletionSource<bool>? _done;

    [ObservableProperty] private string _title = "";

    /// <summary>Why the last Save was refused, in the current language (empty = none).</summary>
    [ObservableProperty] private string _error = "";

    internal Task<bool> Start()
    {
        _done = new TaskCompletionSource<bool>();
        return _done.Task;
    }

    protected void Close(bool result) => _done?.TrySetResult(result);

    [RelayCommand]
    private void Cancel() => Close(false);
}

/// <summary>A yes/no question.</summary>
public sealed partial class ConfirmDialogViewModel : DialogViewModel
{
    public ConfirmDialogViewModel(string title, string message, string confirmText, bool danger)
    {
        Title = title;
        Message = message;
        ConfirmText = confirmText;
        IsDanger = danger;
    }

    public string Message { get; }
    public string ConfirmText { get; }
    public bool IsDanger { get; }

    [RelayCommand]
    private void Confirm() => Close(true);
}

/// <summary>A message with one button (why something cannot be done).</summary>
public sealed partial class MessageDialogViewModel : DialogViewModel
{
    public MessageDialogViewModel(string title, string message)
    {
        Title = title;
        Message = message;
    }

    public string Message { get; }
}

public sealed partial class DialogHost : ObservableObject
{
    /// <summary>The dialog on screen, or null. One at a time.</summary>
    [ObservableProperty] private DialogViewModel? _current;

    public async Task<bool> ShowAsync(DialogViewModel dialog)
    {
        var task = dialog.Start();
        Current = dialog;
        try { return await task; }
        finally { if (ReferenceEquals(Current, dialog)) Current = null; }
    }

    public Task<bool> ConfirmAsync(string title, string message, string confirmText, bool danger = true)
        => ShowAsync(new ConfirmDialogViewModel(title, message, confirmText, danger));

    public Task TellAsync(string title, string message) => ShowAsync(new MessageDialogViewModel(title, message));
}
