using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PeteKLink.Controls;

/// <summary>The PeteKLink icon: a small white node graph on a violet rounded square. Drawn in code so the window,
/// the title bar and the exe's .ico (written with <c>--export-icon</c>) all come from one design.</summary>
public static class AppIcon
{
    static readonly Color Top = (Color)ColorConverter.ConvertFromString("#9A6BFF");
    static readonly Color Bottom = (Color)ColorConverter.ConvertFromString("#6A3FD8");
    static readonly Color Hub = (Color)ColorConverter.ConvertFromString("#5B2FC2");

    /// <summary>The icon as a bitmap of <paramref name="size"/> pixels (small sizes draw a simpler graph).</summary>
    public static BitmapSource Render(int size)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            double s = size / 256.0;
            dc.PushTransform(new ScaleTransform(s, s));
            Draw(dc, size);
            dc.Pop();
        }
        var bmp = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        bmp.Freeze();
        return bmp;
    }

    // Drawn on a 256 × 256 canvas.
    static void Draw(DrawingContext dc, int size)
    {
        bool small = size <= 32;
        var bg = new LinearGradientBrush(Top, Bottom, new Point(0, 0), new Point(1, 1));
        double inset = small ? 0 : 8;
        dc.DrawRoundedRectangle(bg, null, new Rect(inset, inset, 256 - inset * 2, 256 - inset * 2), 58, 58);

        var hub = new Point(122, 140);
        Point[] nodes = small
            ? new[] { new Point(62, 70), new Point(196, 74), new Point(70, 200) }
            : new[] { new Point(64, 76), new Point(186, 62), new Point(204, 178), new Point(78, 202) };
        double[] radii = small ? new[] { 26.0, 30, 26 } : new[] { 17.0, 20, 17, 21 };
        double line = small ? Math.Max(14, 256.0 / size * 1.6) : 11;
        var white = new SolidColorBrush(Color.FromArgb(235, 255, 255, 255));
        var pen = new Pen(white, line) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };

        foreach (var n in nodes) dc.DrawLine(pen, hub, n);
        if (!small) dc.DrawLine(pen, nodes[1], nodes[2]); // one cross link: a graph, not a star

        for (int i = 0; i < nodes.Length; i++) dc.DrawEllipse(Brushes.White, null, nodes[i], radii[i], radii[i]);
        double hubR = small ? 40 : 32;
        dc.DrawEllipse(Brushes.White, null, hub, hubR, hubR);
        dc.DrawEllipse(new SolidColorBrush(Hub), null, hub, hubR * 0.45, hubR * 0.45);
    }

    /// <summary>Writes a Windows .ico with PNG images from 16 to 256 px.</summary>
    public static void SaveIco(string path)
    {
        int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
        var images = sizes.Select(size =>
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(Render(size)));
            using var ms = new MemoryStream();
            encoder.Save(ms);
            return ms.ToArray();
        }).ToList();

        using var fs = File.Create(path);
        using var w = new BinaryWriter(fs);
        w.Write((short)0); // reserved
        w.Write((short)1); // icon
        w.Write((short)sizes.Length);
        int offset = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++)
        {
            w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            w.Write((byte)0); // palette
            w.Write((byte)0);
            w.Write((short)1); // planes
            w.Write((short)32); // bits per pixel
            w.Write(images[i].Length);
            w.Write(offset);
            offset += images[i].Length;
        }
        foreach (var img in images) w.Write(img);
    }
}
