using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using CoinTrace.WPF.Services;
using Microsoft.Win32;

namespace CoinTrace.WPF.View
{
    /// <summary>
    /// The "Export" button every page shares. Clicking it drops down a small
    /// menu - "Spreadsheet (CSV)" / "Printable PDF" - then asks where to save,
    /// writes the file and offers to open it.
    ///
    /// Pages only supply a function that builds an <see cref="ExportDocument"/>
    /// from what's on screen right now (same filter, same sort order), so the
    /// export always matches what the user is looking at.
    ///
    /// Usage in a page:
    ///     private void BtnExport_Click(object sender, RoutedEventArgs e)
    ///         => ExportHelper.ShowMenu((Button)sender, BuildExport);
    /// </summary>
    public static class ExportHelper
    {
        // Remembered for this session so repeated exports land in the same folder.
        private static string _lastFolder;

        public static void ShowMenu(Button anchor, Func<ExportDocument> build)
        {
            var menu = new ContextMenu
            {
                PlacementTarget = anchor,
                Placement = PlacementMode.Bottom
            };
            menu.Items.Add(CreateItem(Loc.Get("Str_Export_SpreadsheetCsv"), Loc.Get("Str_Export_OpensInExcelGoogle"), "FileDelimitedOutline",
                () => Export(anchor, build, pdf: false)));
            menu.Items.Add(CreateItem(Loc.Get("Str_Export_PrintablePdf"), Loc.Get("Str_Export_FormattedPagesReadyTo"), "FilePdfBox",
                () => Export(anchor, build, pdf: true)));
            menu.IsOpen = true;
        }

        private static MenuItem CreateItem(string header, string tip, string icon, Action onClick)
        {
            var item = new MenuItem { Header = header, ToolTip = tip };
            // Parsed by name so an older MaterialDesign version without the icon just shows no icon.
            if (Enum.TryParse(icon, out MaterialDesignThemes.Wpf.PackIconKind kind))
                item.Icon = new MaterialDesignThemes.Wpf.PackIcon { Kind = kind, Width = 16, Height = 16 };
            item.Click += (s, e) => onClick();
            return item;
        }

        private static void Export(Button anchor, Func<ExportDocument> build, bool pdf)
        {
            var owner = Window.GetWindow(anchor);

            ExportDocument document;
            try
            {
                document = build();
            }
            catch (Exception ex)
            {
                MessageBox.Show(owner, Loc.Format("Str_Export_CouldnTPrepareThe", ex.Message), Loc.Get("Str_Export_Export"),
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var dialog = new SaveFileDialog
            {
                Title = pdf ? Loc.Get("Str_Export_SaveAsPdf") : Loc.Get("Str_Export_SaveAsSpreadsheetCsv"),
                FileName = document.FileBaseName,
                DefaultExt = pdf ? ".pdf" : ".csv",
                Filter = pdf ? Loc.Get("Str_Export_PdfDocumentPdfPdf") : Loc.Get("Str_Export_CsvSpreadsheetCsvCsv"),
                AddExtension = true,
                OverwritePrompt = true,
                InitialDirectory = _lastFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
            };
            if (dialog.ShowDialog(owner) != true) return;

            var path = dialog.FileName;
            try
            {
                if (pdf) PdfExporter.Save(document, path);
                else CsvExporter.Save(document, path);
                _lastFolder = Path.GetDirectoryName(path);
            }
            catch (IOException ex)
            {
                // Most often: the old copy is still open in Excel / a PDF viewer.
                MessageBox.Show(owner,
                    Loc.Format("Str_Export_CouldnTWriteThe", ex.Message),
                    Loc.Get("Str_Export_Export"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            catch (Exception ex)
            {
                MessageBox.Show(owner, Loc.Format("Str_Export_ExportFailed0", ex.Message), Loc.Get("Str_Export_Export"),
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            var open = MessageBox.Show(owner, Loc.Format("Str_Export_SavedTo0Open", path), Loc.Get("Str_Export_Export"),
                MessageBoxButton.YesNo, MessageBoxImage.Information);
            if (open == MessageBoxResult.Yes)
                OpenWithShell(path, owner);
        }

        /// <summary>
        /// Straight to a PDF (no CSV choice) - for statements and receipts.
        /// Asks where to save, writes it and offers to open it. Returns true when saved.
        /// </summary>
        public static bool SavePdf(FrameworkElement anchor, ExportDocument document)
        {
            var owner = Window.GetWindow(anchor);
            var dialog = new SaveFileDialog
            {
                Title = Loc.Format("Str_Export_Save0AsPdf", document.Title.ToLowerInvariant()),
                FileName = document.FileBaseName,
                DefaultExt = ".pdf",
                Filter = Loc.Get("Str_Export_PdfDocumentPdfPdf"),
                AddExtension = true,
                OverwritePrompt = true,
                InitialDirectory = _lastFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
            };
            if (dialog.ShowDialog(owner) != true) return false;

            try
            {
                PdfExporter.Save(document, dialog.FileName);
                _lastFolder = Path.GetDirectoryName(dialog.FileName);
            }
            catch (IOException ex)
            {
                MessageBox.Show(owner,
                    Loc.Format("Str_Export_CouldnTWriteThe_9db4", ex.Message),
                    document.Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            catch (Exception ex)
            {
                MessageBox.Show(owner, Loc.Format("Str_Export_CouldnTMakeThe", ex.Message), document.Title,
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }

            if (MessageBox.Show(owner, Loc.Format("Str_Export_SavedTo0Open", dialog.FileName), document.Title,
                    MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
                OpenWithShell(dialog.FileName, owner);
            return true;
        }

        /// <summary>Subtitle line: "All 12 borrowers" or "8 of 12 borrowers (filtered)".</summary>
        public static string ShownText(int shown, int total, string noun)
        {
            string Plural(int n) => n == 1 ? noun : noun + "s";
            return shown == total
                ? Loc.Format("Str_Export_All01", total, Plural(total))
                : Loc.Format("Str_Export_0Of12", shown, total, Plural(total));
        }

        /// <summary>Opens a file or folder with its default program (Excel, PDF viewer, Explorer).</summary>
        public static void OpenWithShell(string path, Window owner = null)
        {
            try
            {
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show(owner ?? Application.Current?.MainWindow, Loc.Format("Str_Export_CouldnTOpenIt", ex.Message), Loc.Get("Str_Export_CoinTrace"),
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}
