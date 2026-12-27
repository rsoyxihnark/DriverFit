using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DriverFit
{
    /// <summary>The icons Windows itself uses for each kind of device, as in the Device Manager.</summary>
    internal static class Icons
    {
        // the kind Windows gives to a device it knows nothing about
        private static readonly Guid UnknownKind = new Guid("4d36e97e-e325-11ce-bfc1-08002be10318");
        private static readonly Dictionary<string, ImageSource> Loaded = new Dictionary<string, ImageSource>();

        /// <summary>Can be called from any thread. Returns null when Windows has no icon at all.</summary>
        public static ImageSource For(Guid deviceClass, int pixels)
        {
            lock (Loaded)
                return Load(deviceClass, pixels) ?? Load(UnknownKind, pixels);
        }

        private static ImageSource Load(Guid deviceClass, int pixels)
        {
            string key = deviceClass + "/" + pixels;
            ImageSource image;
            if (Loaded.TryGetValue(key, out image))
                return image;

            IntPtr icon = Win.ClassIcon(deviceClass, pixels);
            if (icon != IntPtr.Zero)
            {
                try
                {
                    image = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    image.Freeze();
                }
                finally
                {
                    Win.DestroyIcon(icon);
                }
            }
            Loaded[key] = image;
            return image;
        }
    }
}
