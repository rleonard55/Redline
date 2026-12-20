using System.Windows.Media.Imaging;
using Drawing = System.Drawing;

namespace Redline;

static class Brand
{
    static Stream Open() => typeof(Brand).Assembly.GetManifestResourceStream("Redline.Redline.ico")!;
    public static ImageSource WindowIcon { get; } = LoadIcon();

    static BitmapFrame LoadIcon()
    {
        using var stream = Open();
        var frame = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        frame.Freeze();
        return frame;
    }

    [DllImport("user32.dll")]
    static extern bool DestroyIcon(nint handle);

    public static Drawing.Icon TrayIcon(bool paused)
    {
        using var stream = Open();
        using var original = new Drawing.Icon(stream, System.Windows.Forms.SystemInformation.SmallIconSize);
        if (!paused) return (Drawing.Icon)original.Clone();

        // Preserve the original glyph and alpha. Only desaturate the paused state.
        using var bitmap = original.ToBitmap();
        for (int y = 0; y < bitmap.Height; y++)
        for (int x = 0; x < bitmap.Width; x++)
        {
            var c = bitmap.GetPixel(x, y);
            int gray = (c.R + c.G + c.B) / 3;
            bitmap.SetPixel(x, y, Drawing.Color.FromArgb(c.A, gray, gray, gray));
        }
        var handle = bitmap.GetHicon();
        try
        {
            using var borrowed = Drawing.Icon.FromHandle(handle);
            return (Drawing.Icon)borrowed.Clone();
        }
        finally { DestroyIcon(handle); }
    }
}
