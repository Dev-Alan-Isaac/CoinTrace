using CoinTrace.Core.Lending;
using CoinTrace.WPF.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MaterialDesignThemes.Wpf;

namespace CoinTrace.WPF.ViewModels;

/// <summary>A page of the app. <see cref="Load"/> reads fresh data every time the page is shown or the data changes.</summary>
public abstract class PageViewModel : ObservableObject
{
    public abstract void Load();
}

/// <summary>One entry of the left navigation rail.</summary>
public sealed partial class NavItem : ObservableObject
{
    public NavItem(string key, PackIconKind icon, PageViewModel page)
    {
        Key = key;
        Icon = icon;
        Page = page;
    }

    public string Key { get; }
    public PackIconKind Icon { get; }
    public PageViewModel Page { get; }

    /// <summary>Str_Nav_&lt;Key&gt; is the name, Str_Nav_&lt;Key&gt;_Hint the line under the page title.</summary>
    public string TitleKey => "Str_Nav_" + Key;
    public string Title => Loc.T(TitleKey);

    [ObservableProperty] private bool _isSelected;

    /// <summary>After a language change: read the name again.</summary>
    public void Refresh() => OnPropertyChanged(nameof(Title));
}

public sealed partial class ShellViewModel : ObservableObject
{
    public ShellViewModel(
        DialogHost dialogs,
        LendingService lending,
        AppSettings settings,
        HomeViewModel home,
        BorrowersViewModel borrowers,
        LoansViewModel loans,
        PaymentsViewModel payments,
        SettingsViewModel settingsPage,
        MemorialViewModel memorial)
    {
        Dialogs = dialogs;
        MainItems = new[]
        {
            new NavItem("Home", PackIconKind.ViewDashboardOutline, home),
            new NavItem("Borrowers", PackIconKind.AccountMultipleOutline, borrowers),
            new NavItem("Loans", PackIconKind.HandCoinOutline, loans),
            new NavItem("Payments", PackIconKind.CashCheck, payments),
        };
        BottomItems = new[]
        {
            new NavItem("Settings", PackIconKind.CogOutline, settingsPage),
            new NavItem("Memorial", PackIconKind.FlowerOutline, memorial),
        };

        home.OpenPage = key => Navigate(MainItems.Concat(BottomItems).First(i => i.Key == key));

        // A change anywhere, or a new language / currency, redraws the page on screen.
        lending.Changed += (_, _) => Current?.Page.Load();
        settings.LanguageChanged += (_, _) =>
        {
            foreach (var item in MainItems.Concat(BottomItems)) item.Refresh();
            Current?.Page.Load();
        };

        Navigate(MainItems[0]);
    }

    public DialogHost Dialogs { get; }
    public IReadOnlyList<NavItem> MainItems { get; }
    public IReadOnlyList<NavItem> BottomItems { get; }

    [ObservableProperty] private NavItem? _current;

    [RelayCommand]
    private void Navigate(NavItem item)
    {
        if (Current != null) Current.IsSelected = false;
        item.IsSelected = true;
        item.Page.Load();
        Current = item;
    }
}

/// <summary>The kept Memorial view needs no data; this only gives it a place in the navigation.</summary>
public sealed class MemorialViewModel : PageViewModel
{
    public override void Load() { }
}
