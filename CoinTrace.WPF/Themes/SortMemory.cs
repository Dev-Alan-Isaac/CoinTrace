using System;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using CoinTrace.WPF.Services;

namespace CoinTrace.WPF.View
{
    /// <summary>
    /// Remembers the column sort of every named DataGrid: click a header and the order is still there the next time the page
    /// is opened (also after a restart). Switched on for all grids by the implicit DataGrid style; a grid without an x:Name
    /// is skipped. The key is "page.grid" (e.g. "LoansView.DataGridLoans"), the value "Member|Asc" or "Member|Desc" in settings.json.
    /// Filters are deliberately NOT remembered (a forgotten filter could hide records); a sort cannot hide anything.
    /// The page's own default sort stays underneath as the tie-breaker.
    /// </summary>
    public static class SortMemory
    {
        public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
            "Enabled", typeof(bool), typeof(SortMemory), new PropertyMetadata(false, OnEnabledChanged));

        public static bool GetEnabled(DependencyObject d) => (bool)d.GetValue(EnabledProperty);
        public static void SetEnabled(DependencyObject d, bool value) => d.SetValue(EnabledProperty, value);

        private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not DataGrid grid) return;
            grid.Loaded -= Grid_Loaded;
            grid.Sorting -= Grid_Sorting;
            if (!(bool)e.NewValue) return;
            grid.Loaded += Grid_Loaded;
            grid.Sorting += Grid_Sorting;
        }

        private static string KeyOf(DataGrid grid)
        {
            if (string.IsNullOrEmpty(grid.Name)) return null;
            for (DependencyObject d = grid; d != null; d = VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d))
                if (d is UserControl page) return page.GetType().Name + "." + grid.Name;
            return null;
        }

        private static void Grid_Loaded(object sender, RoutedEventArgs e)
        {
            var grid = (DataGrid)sender;
            try
            {
                string key = KeyOf(grid);
                string saved = key == null ? null : AppSettingsStore.GetGridSort(key);
                if (string.IsNullOrEmpty(saved)) return;

                var parts = saved.Split('|');
                if (parts.Length != 2) return;
                var direction = parts[1] == "Desc" ? ListSortDirection.Descending : ListSortDirection.Ascending;
                var column = grid.Columns.FirstOrDefault(c => c.CanUserSort && string.Equals(c.SortMemberPath, parts[0], StringComparison.Ordinal));
                if (column == null) return;   // the page changed its columns: ignore

                var descriptions = grid.Items.SortDescriptions;
                for (int i = descriptions.Count - 1; i >= 0; i--)
                    if (descriptions[i].PropertyName == parts[0]) descriptions.RemoveAt(i);
                descriptions.Insert(0, new SortDescription(parts[0], direction));
                foreach (var other in grid.Columns) if (!ReferenceEquals(other, column)) other.SortDirection = null;
                column.SortDirection = direction;
            }
            catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
            {
                // A view that can't be sorted keeps its own order.
            }
        }

        private static void Grid_Sorting(object sender, DataGridSortingEventArgs e)
        {
            var grid = (DataGrid)sender;
            // The grid applies the sort after this event; read the result once it has.
            grid.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                string key = KeyOf(grid);
                if (key == null) return;
                var sorted = grid.Columns.FirstOrDefault(c => c.SortDirection.HasValue);
                AppSettingsStore.SetGridSort(key, sorted == null ? null : sorted.SortMemberPath + "|" + (sorted.SortDirection == ListSortDirection.Descending ? "Desc" : "Asc"));
                AppSettingsStore.Save();
            }));
        }
    }
}
