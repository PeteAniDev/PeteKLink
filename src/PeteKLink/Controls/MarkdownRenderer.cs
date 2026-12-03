using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

using Markdig;
using Markdig.Extensions.TaskLists;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

using MdTable = Markdig.Extensions.Tables.Table;
using MdTableRow = Markdig.Extensions.Tables.TableRow;
using MdTableCell = Markdig.Extensions.Tables.TableCell;
using MdTableAlign = Markdig.Extensions.Tables.TableColumnAlign;
using WpfBlock = System.Windows.Documents.Block;
using WpfInline = System.Windows.Documents.Inline;
using WpfTable = System.Windows.Documents.Table;
using WpfList = System.Windows.Documents.List;

namespace PeteKLink.Controls;

/// <summary>Markdown → a GitHub-styled FlowDocument (parsed with Markdig).</summary>
public sealed partial class MarkdownRenderer
{
    static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UsePipeTables().UseGridTables().UseEmphasisExtras().UseTaskLists().UseAutoLinks().UseAutoIdentifiers()
        .Build();

    static readonly Brush Text = Brush("#1F2328");
    static readonly Brush Muted = Brush("#59636E");
    static readonly Brush Border = Brush("#D1D9E0");
    static readonly Brush CodeBg = Brush("#F6F8FA");
    static readonly Brush InlineCodeBg = Brush("#EFF1F3");
    static readonly Brush LinkBrush = Brush("#0969DA");
    static readonly FontFamily Body = new("Segoe UI");
    static readonly FontFamily Code = new("Cascadia Mono, Consolas");
    const double Size = 14;

    readonly Func<string, Task<byte[]?>> _loadImage;
    readonly Action<string> _openLink;
    readonly string _folder;

    /// <param name="folder">Repository folder of the Markdown file ("" at the root), for relative links and images.</param>
    /// <param name="loadImage">Bytes of a repository file (at the version shown), or null.</param>
    /// <param name="openLink">Called with an absolute URL, or a repository path for relative links.</param>
    MarkdownRenderer(string folder, Func<string, Task<byte[]?>> loadImage, Action<string> openLink)
    {
        _folder = folder;
        _loadImage = loadImage;
        _openLink = openLink;
    }

    public static FlowDocument Render(string markdown, string folder, Func<string, Task<byte[]?>> loadImage, Action<string> openLink)
    {
        var doc = new FlowDocument
        {
            FontFamily = Body, FontSize = Size, Foreground = Text, Background = Brushes.White,
            PagePadding = new Thickness(32, 24, 32, 40), TextAlignment = TextAlignment.Left,
            ColumnWidth = double.PositiveInfinity, MaxPageWidth = 980, LineHeight = Size * 1.5,
            IsOptimalParagraphEnabled = false, IsHyphenationEnabled = false,
        };
        var r = new MarkdownRenderer(folder, loadImage, openLink);
        var parsed = Markdig.Markdown.Parse(markdown, Pipeline);
        foreach (var block in parsed) r.AddBlock(doc.Blocks, block);
        return doc;
    }

    // ------------------------------------------------------------------ blocks

    void AddBlock(BlockCollection into, Markdig.Syntax.Block block)
    {
        switch (block)
        {
            case HeadingBlock h:
                into.Add(Heading(h));
                break;
            case ParagraphBlock p:
                if (LoneImage(p.Inline) is LinkInline img) into.Add(ImageBlock(img.Url, AltText(img)));
                else into.Add(Para(p.Inline));
                break;
            case FencedCodeBlock or CodeBlock:
                into.Add(CodeBox(((LeafBlock)block).Lines.ToString()));
                break;
            case QuoteBlock q:
            {
                var section = new Section
                {
                    BorderBrush = Border, BorderThickness = new Thickness(4, 0, 0, 0), Padding = new Thickness(14, 0, 0, 0),
                    Foreground = Muted, Margin = new Thickness(0, 0, 0, 16),
                };
                foreach (var b in q) AddBlock(section.Blocks, b);
                TrimLastMargin(section.Blocks);
                into.Add(section);
                break;
            }
            case ListBlock list:
                into.Add(List(list));
                break;
            case ThematicBreakBlock:
                into.Add(new BlockUIContainer(new System.Windows.Controls.Border { Height = 4, Background = Border, Margin = new Thickness(0, 8, 0, 8) }));
                break;
            case MdTable t:
                into.Add(Table(t));
                break;
            case HtmlBlock html:
                AddHtml(into, html.Lines.ToString());
                break;
            case ContainerBlock container:
                foreach (var b in container) AddBlock(into, b);
                break;
            case LeafBlock leaf when leaf.Lines.Count > 0:
                into.Add(new Paragraph(new Run(leaf.Lines.ToString())) { Margin = new Thickness(0, 0, 0, 16) });
                break;
        }
    }

    WpfBlock Heading(HeadingBlock h)
    {
        double[] sizes = { 2, 1.5, 1.25, 1, 0.875, 0.85 };
        var p = Para(h.Inline);
        p.FontSize = Size * sizes[Math.Clamp(h.Level, 1, 6) - 1];
        p.FontWeight = FontWeights.SemiBold;
        p.LineHeight = p.FontSize * 1.25;
        p.Margin = new Thickness(0, 24, 0, 16);
        if (h.Level == 6) p.Foreground = Muted;
        if (h.Level <= 2)
        {
            p.BorderBrush = Border;
            p.BorderThickness = new Thickness(0, 0, 0, 1);
            p.Padding = new Thickness(0, 0, 0, 6);
        }
        return p;
    }

    Paragraph Para(ContainerInline? inlines)
    {
        var p = new Paragraph { Margin = new Thickness(0, 0, 0, 16) };
        if (inlines is not null) AddInlines(p.Inlines, inlines);
        return p;
    }

    static WpfBlock CodeBox(string code)
    {
        var box = new TextBox
        {
            Text = code.TrimEnd('\r', '\n'), IsReadOnly = true, BorderThickness = new Thickness(0), Background = Brushes.Transparent,
            FontFamily = Code, FontSize = 12.5, Foreground = Text, TextWrapping = TextWrapping.NoWrap,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(0),
        };
        var border = new System.Windows.Controls.Border
        {
            Background = CodeBg, CornerRadius = new CornerRadius(6), Padding = new Thickness(14, 12, 14, 12), Child = box,
        };
        return new BlockUIContainer(border) { Margin = new Thickness(0, 0, 0, 16) };
    }

    WpfBlock List(ListBlock list)
    {
        var l = new WpfList
        {
            MarkerStyle = list.IsOrdered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc,
            Margin = new Thickness(0, 0, 0, 16), Padding = new Thickness(26, 0, 0, 0), MarkerOffset = 8,
        };
        if (list.IsOrdered && int.TryParse(list.OrderedStart, out var start)) l.StartIndex = start;
        bool tasks = list.OfType<ListItemBlock>().Any(i => i.FirstOrDefault() is ParagraphBlock { Inline.FirstChild: TaskList });
        if (tasks) l.MarkerStyle = TextMarkerStyle.None;
        foreach (var item in list.OfType<ListItemBlock>())
        {
            var li = new ListItem();
            foreach (var b in item) AddBlock(li.Blocks, b);
            foreach (var b in li.Blocks) b.Margin = new Thickness(0, 0, 0, 4); // tight items
            if (li.Blocks.LastBlock is WpfList) li.Blocks.LastBlock.Margin = new Thickness(0);
            l.ListItems.Add(li);
        }
        return l;
    }

    WpfBlock Table(MdTable t)
    {
        var table = new WpfTable { CellSpacing = 0, BorderBrush = Border, BorderThickness = new Thickness(1, 1, 0, 0), Margin = new Thickness(0, 0, 0, 16) };
        int columns = t.ColumnDefinitions.Count;
        if (columns == 0) columns = t.OfType<MdTableRow>().Select(r => r.Count).DefaultIfEmpty(1).Max();
        for (int i = 0; i < columns; i++) table.Columns.Add(new TableColumn { Width = GridLength.Auto });
        var group = new TableRowGroup();
        int index = 0;
        foreach (var row in t.OfType<MdTableRow>())
        {
            var tr = new System.Windows.Documents.TableRow();
            if (!row.IsHeader && index++ % 2 == 1) tr.Background = CodeBg;
            int col = 0;
            foreach (var cell in row.OfType<MdTableCell>())
            {
                var tc = new System.Windows.Documents.TableCell
                {
                    BorderBrush = Border, BorderThickness = new Thickness(0, 0, 1, 1), Padding = new Thickness(12, 5, 12, 5),
                    ColumnSpan = Math.Max(1, cell.ColumnSpan),
                };
                if (row.IsHeader)
                {
                    tc.FontWeight = FontWeights.SemiBold;
                    tc.Background = CodeBg;
                }
                foreach (var b in cell) AddBlock(tc.Blocks, b);
                TrimLastMargin(tc.Blocks);
                foreach (var b in tc.Blocks)
                {
                    b.Margin = new Thickness(0);
                    if (row.IsHeader) b.FontWeight = FontWeights.Bold;
                }
                int at = cell.ColumnIndex >= 0 ? cell.ColumnIndex : col;
                if (at < t.ColumnDefinitions.Count)
                    tc.TextAlignment = t.ColumnDefinitions[at].Alignment switch
                    {
                        MdTableAlign.Center => TextAlignment.Center,
                        MdTableAlign.Right => TextAlignment.Right,
                        _ => TextAlignment.Left,
                    };
                tr.Cells.Add(tc);
                col += tc.ColumnSpan;
            }
            group.Rows.Add(tr);
        }
        table.RowGroups.Add(group);
        return table;
    }

    static void TrimLastMargin(BlockCollection blocks)
    {
        if (blocks.LastBlock is WpfBlock last) last.Margin = new Thickness(last.Margin.Left, last.Margin.Top, last.Margin.Right, 0);
    }

    // Raw HTML: keep images and the text; drop the tags.
    void AddHtml(BlockCollection into, string html)
    {
        var images = ImgTag().Matches(html);
        foreach (Match m in images)
        {
            var src = SrcAttr().Match(m.Value);
            if (!src.Success) continue;
            var alt = AltAttr().Match(m.Value);
            var widthAttr = WidthAttr().Match(m.Value);
            double? width = widthAttr.Success && double.TryParse(widthAttr.Groups[1].Value, out var w) ? w : null;
            into.Add(ImageBlock(src.Groups[1].Value, alt.Success ? alt.Groups[1].Value : "", width,
                html.Contains("center", StringComparison.OrdinalIgnoreCase)));
        }
        var text = System.Net.WebUtility.HtmlDecode(Tag().Replace(BreakTag().Replace(html, "\n"), "")).Trim();
        if (text.Length > 0)
            into.Add(new Paragraph(new Run(text)) { Margin = new Thickness(0, 0, 0, 16), Foreground = Muted });
    }

    // ------------------------------------------------------------------ inlines

    void AddInlines(InlineCollection into, ContainerInline container)
    {
        foreach (var inline in container) AddInline(into, inline);
    }

    void AddInline(InlineCollection into, Markdig.Syntax.Inlines.Inline inline)
    {
        switch (inline)
        {
            case LiteralInline lit:
                into.Add(new Run(lit.Content.ToString()));
                break;
            case CodeInline code:
                into.Add(new Run(code.Content) { FontFamily = Code, FontSize = Size * 0.88, Background = InlineCodeBg });
                break;
            case LineBreakInline br:
                if (br.IsHard) into.Add(new LineBreak());
                else into.Add(new Run(" "));
                break;
            case TaskList task:
                into.Add(new Run(task.Checked ? "☑ " : "☐ ") { FontFamily = new FontFamily("Segoe UI Symbol"), Foreground = Muted });
                break;
            case EmphasisInline em:
            {
                Span span = em.DelimiterChar switch
                {
                    '~' => new Span { TextDecorations = TextDecorations.Strikethrough },
                    '=' => new Span { Background = Brush("#FFF8C5") },
                    _ when em.DelimiterCount >= 2 => new Bold(),
                    _ => new Italic(),
                };
                AddInlines(span.Inlines, em);
                into.Add(span);
                break;
            }
            case LinkInline { IsImage: true } img:
                into.Add(InlineImage(img.Url, AltText(img)));
                break;
            case LinkInline link:
            {
                var h = MakeLink(link.Url);
                AddInlines(h.Inlines, link);
                if (h.Inlines.Count == 0) h.Inlines.Add(new Run(link.Url ?? ""));
                into.Add(h);
                break;
            }
            case AutolinkInline auto:
            {
                var h = MakeLink(auto.IsEmail ? "mailto:" + auto.Url : auto.Url);
                h.Inlines.Add(new Run(auto.Url));
                into.Add(h);
                break;
            }
            case HtmlInline html:
                if (BreakTag().IsMatch(html.Tag)) into.Add(new LineBreak());
                else if (ImgTag().IsMatch(html.Tag) && SrcAttr().Match(html.Tag) is { Success: true } src)
                    into.Add(InlineImage(src.Groups[1].Value, ""));
                break;
            case HtmlEntityInline entity:
                into.Add(new Run(entity.Transcoded.ToString()));
                break;
            case ContainerInline c:
                AddInlines(into, c);
                break;
        }
    }

    Hyperlink MakeLink(string? url)
    {
        var h = new Hyperlink { Foreground = LinkBrush, TextDecorations = null, Cursor = System.Windows.Input.Cursors.Hand, ToolTip = url };
        h.MouseEnter += (_, _) => h.TextDecorations = TextDecorations.Underline;
        h.MouseLeave += (_, _) => h.TextDecorations = null;
        h.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(url) || url.StartsWith('#')) return;
            _openLink(IsAbsolute(url) ? url : Resolve(url));
        };
        return h;
    }

    static string AltText(LinkInline img) =>
        string.Concat(img.Descendants<LiteralInline>().Select(l => l.Content.ToString()));

    static LinkInline? LoneImage(ContainerInline? inlines)
    {
        if (inlines is null) return null;
        var items = inlines.Where(i => i is not LiteralInline l || !string.IsNullOrWhiteSpace(l.Content.ToString())).ToList();
        if (items.Count == 1 && items[0] is LinkInline { IsImage: true } img) return img;
        // a linked image: [![alt](img)](url)
        if (items.Count == 1 && items[0] is LinkInline { IsImage: false } link && link.Count() == 1 && link.FirstChild is LinkInline { IsImage: true } inner)
            return inner;
        return null;
    }

    // ------------------------------------------------------------------ images

    WpfBlock ImageBlock(string? url, string alt, double? width = null, bool center = false)
    {
        var image = MakeImage(url, alt, width, out var fallback);
        var host = new Grid { HorizontalAlignment = center ? HorizontalAlignment.Center : HorizontalAlignment.Left };
        host.Children.Add(image);
        host.Children.Add(fallback);
        return new BlockUIContainer(host) { Margin = new Thickness(0, 0, 0, 16) };
    }

    WpfInline InlineImage(string? url, string alt)
    {
        var image = MakeImage(url, alt, null, out var fallback);
        image.MaxHeight = 40; // badges and icons in running text
        var host = new Grid();
        host.Children.Add(image);
        host.Children.Add(fallback);
        return new InlineUIContainer(host) { BaselineAlignment = BaselineAlignment.Center };
    }

    /// <summary>An Image that loads in the background; the fallback shows the alt text when it can't.</summary>
    Image MakeImage(string? url, string alt, double? width, out TextBlock fallback)
    {
        var image = new Image { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, ToolTip = string.IsNullOrEmpty(alt) ? null : alt };
        if (width is double w) image.MaxWidth = w;
        var fb = new TextBlock { Text = string.IsNullOrEmpty(alt) ? "[image]" : $"[{alt}]", Foreground = Muted, FontStyle = FontStyles.Italic, Visibility = Visibility.Collapsed };
        fallback = fb;
        if (string.IsNullOrWhiteSpace(url)) { fb.Visibility = Visibility.Visible; return image; }

        if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            if (url.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) || url.Contains("shields.io", StringComparison.OrdinalIgnoreCase))
            {
                fb.Visibility = Visibility.Visible; // SVG isn't supported by WPF imaging
                return image;
            }
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = new Uri(url);
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.EndInit();
                bmp.DownloadFailed += (_, _) => fb.Visibility = Visibility.Visible;
                bmp.DecodeFailed += (_, _) => fb.Visibility = Visibility.Visible;
                image.Source = bmp;
            }
            catch (Exception)
            {
                fb.Visibility = Visibility.Visible;
            }
            return image;
        }

        _ = LoadLocalAsync(Resolve(url), image, fb);
        return image;
    }

    async Task LoadLocalAsync(string path, Image image, TextBlock fallback)
    {
        try
        {
            var bytes = await _loadImage(path);
            var bmp = bytes is null ? null : Decode(bytes);
            if (bmp is null) fallback.Visibility = Visibility.Visible;
            else
            {
                image.Source = bmp;
                if (double.IsPositiveInfinity(image.MaxWidth)) image.MaxWidth = bmp.PixelWidth;
            }
        }
        catch (Exception)
        {
            fallback.Visibility = Visibility.Visible;
        }
    }

    /// <summary>A frozen bitmap from file bytes, or null when WPF can't decode them.</summary>
    public static BitmapSource? Decode(byte[] bytes)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.StreamSource = new MemoryStream(bytes);
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch (Exception)
        {
            return null;
        }
    }

    // ------------------------------------------------------------------ paths

    static bool IsAbsolute(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" or "mailto";

    /// <summary>A relative link or image → a repository path (query, anchor and ./ ../ resolved).</summary>
    string Resolve(string url)
    {
        var path = Uri.UnescapeDataString(url.Split('#', '?')[0]).Replace('\\', '/');
        var parts = new List<string>();
        if (!path.StartsWith('/') && _folder.Length > 0) parts.AddRange(_folder.Split('/'));
        foreach (var part in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".") continue;
            if (part == "..") { if (parts.Count > 0) parts.RemoveAt(parts.Count - 1); continue; }
            parts.Add(part);
        }
        return string.Join('/', parts);
    }

    static SolidColorBrush Brush(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    [GeneratedRegex(@"<img\b[^>]*>", RegexOptions.IgnoreCase)] private static partial Regex ImgTag();
    [GeneratedRegex(@"\bsrc\s*=\s*[""']([^""']+)[""']", RegexOptions.IgnoreCase)] private static partial Regex SrcAttr();
    [GeneratedRegex(@"\balt\s*=\s*[""']([^""']*)[""']", RegexOptions.IgnoreCase)] private static partial Regex AltAttr();
    [GeneratedRegex(@"\bwidth\s*=\s*[""']?(\d+)", RegexOptions.IgnoreCase)] private static partial Regex WidthAttr();
    [GeneratedRegex(@"<[^>]+>")] private static partial Regex Tag();
    [GeneratedRegex(@"<br\s*/?>", RegexOptions.IgnoreCase)] private static partial Regex BreakTag();
}
