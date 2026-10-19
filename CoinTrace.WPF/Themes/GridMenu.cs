using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MaterialDesignThemes.Wpf;

namespace CoinTrace.WPF.View
{
    /// <summary>
    /// Right-click row menu shared by every list page: the row under the pointer is
    /// selected first, and the menu is rebuilt on each open so enabled states are fresh.
    /// A view calls <see cref="Attach"/> once and returns the items for the clicked row.
    /// </summary>
    public static class GridMenu
    {
        /// <summary>build gets the selected row's item and returns MenuItems / Separators (empty = no menu).</summary>
        public static void Attach(DataGrid grid, Func<object, IEnumerable<Control>> build)
        {
            grid.PreviewMouseRightButtonDown += (s, e) =>
            {
                if (e.OriginalSource is DependencyObject source
                    && ItemsControl.ContainerFromElement(grid, source) is DataGridRow row)
                {
                    if (!row.IsSelected)
                    {
                        grid.UnselectAll();   // multi-select grids: act on the clicked row, not on top of the old selection
                        row.IsSelected = true;
                    }
                    row.Focus();
                }
            };

            grid.ContextMenuOpening += (s, e) =>
            {
                var items = grid.SelectedItem == null ? null : build(grid.SelectedItem)?.ToList();
                if (items == null || items.Count == 0)
                {
                    e.Handled = true;   // right-click on empty space: no menu
                    return;
                }

                var menu = new ContextMenu();
                foreach (var item in items) menu.Items.Add(item);
                grid.ContextMenu = menu;
            };
        }

        public static MenuItem Item(string header, string icon, Action action, string gesture = null, bool enabled = true)
        {
            var item = new MenuItem
            {
                Header = header,
                Icon = icon == null ? null : Icon(icon),
                InputGestureText = gesture,
                IsEnabled = enabled
            };
            item.Click += (s, e) => action();
            return item;
        }

        /// <summary>Entry that presses a header button: same action, same enabled rules as the toolbar.</summary>
        public static MenuItem FromButton(string header, string icon, System.Windows.Controls.Primitives.ButtonBase button, string gesture = null)
            => Item(header, icon, () => button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)),
                gesture, button.IsEnabled);

        public static Separator Divider() => new Separator();

        public static FrameworkElement Icon(string kind)
            => new PackIcon { Kind = (PackIconKind)Enum.Parse(typeof(PackIconKind), kind), Width = 16, Height = 16 };
    }
}
