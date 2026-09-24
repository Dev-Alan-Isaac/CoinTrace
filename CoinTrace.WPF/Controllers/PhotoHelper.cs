using System;
using System.Globalization;
using System.IO;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CoinTrace.WPF.Controllers
{
    /// <summary>
    /// Picture handling for collateral photos (WPF imaging, so it lives in the view layer):
    ///   - PrepareForImport: a phone photo can be 5+ MB; this makes a copy at most
    ///     1600 px on its long side as a JPEG (turned the right way up), so backups stay small.
    ///   - Load: opens a picture without locking the file (so it can be replaced or
    ///     deleted while shown), optionally decoded small for thumbnails.
    /// </summary>
    public static class PhotoHelper
    {
        public const int MaxSide = 1600;

        public const string OpenFilter = "Pictures (*.jpg;*.jpeg;*.png;*.bmp;*.gif)|*.jpg;*.jpeg;*.png;*.bmp;*.gif";

        /// <summary>
        /// Returns a temporary JPEG no bigger than MaxSide, or the original path if
        /// it's already small (or can't be re-encoded, e.g. an animated GIF).
        /// The caller deletes the temp file when done (see <see cref="CleanUp"/>).
        /// </summary>
        public static string PrepareForImport(string sourcePath)
        {
            try
            {
                BitmapFrame frame;
                int rotation;
                using (var stream = File.OpenRead(sourcePath))
                {
                    var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
                    frame = decoder.Frames[0];
                    rotation = ReadRotation(frame);   // while the file is still open
                }
                long size = new FileInfo(sourcePath).Length;
                bool small = frame.PixelWidth <= MaxSide && frame.PixelHeight <= MaxSide;
                if (small && rotation == 0 && size < 700 * 1024)
                    return sourcePath;   // fine as it is

                double scale = Math.Min(1.0, (double)MaxSide / Math.Max(frame.PixelWidth, frame.PixelHeight));
                BitmapSource result = new TransformedBitmap(frame, new ScaleTransform(scale, scale));
                if (rotation != 0)
                    result = new TransformedBitmap(result, new RotateTransform(rotation));

                var encoder = new JpegBitmapEncoder { QualityLevel = 85 };
                encoder.Frames.Add(BitmapFrame.Create(result));

                var temp = Path.Combine(Path.GetTempPath(), "cointrace-photo-" + Guid.NewGuid().ToString("N") + ".jpg");
                using (var output = File.Create(temp))
                    encoder.Save(output);
                return temp;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[PhotoHelper] Couldn't shrink {sourcePath}: {ex.Message}");
                return sourcePath;
            }
        }

        /// <summary>Deletes a temp file made by PrepareForImport (never the user's original).</summary>
        public static void CleanUp(string preparedPath, string originalPath)
        {
            if (string.IsNullOrEmpty(preparedPath) || string.Equals(preparedPath, originalPath, StringComparison.OrdinalIgnoreCase)) return;
            try { File.Delete(preparedPath); } catch { /* temp folder - not important */ }
        }

        /// <summary>Loads a picture without keeping the file open. Null if it's missing or unreadable.</summary>
        public static BitmapImage Load(string path, int decodeWidth = 0)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            try
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;              // read now, release the file
                image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;  // a replaced photo shows the new one
                image.UriSource = new Uri(path, UriKind.Absolute);
                if (decodeWidth > 0) image.DecodePixelWidth = decodeWidth;
                image.EndInit();
                image.Freeze();
                return image;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>EXIF orientation of a phone photo, as clockwise degrees (0 if unknown).</summary>
        private static int ReadRotation(BitmapFrame frame)
        {
            try
            {
                if (frame.Metadata is BitmapMetadata meta && meta.ContainsQuery("System.Photo.Orientation"))
                {
                    switch (Convert.ToInt32(meta.GetQuery("System.Photo.Orientation")))
                    {
                        case 3: return 180;
                        case 6: return 90;
                        case 8: return 270;
                    }
                }
            }
            catch { /* no metadata - leave as is */ }
            return 0;
        }
    }

    /// <summary>
    /// Binds an Image to a photo's file path without locking the file:
    /// Source="{Binding PhotoPath, Converter={StaticResource PhotoThumb}}".
    /// ConverterParameter = decode width in pixels (default 200; 0 = full size).
    /// </summary>
    public class PhotoThumbConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            int width = 200;
            if (parameter != null && int.TryParse(parameter.ToString(), out var w)) width = w;
            return PhotoHelper.Load(value as string, width);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => Binding.DoNothing;
    }
}
