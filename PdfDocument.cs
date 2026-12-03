using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MuPDF.NET;
using Rect = System.Windows.Rect;

namespace QuickPDF;

internal interface IPdfDocument : IDisposable
{
    int PageCount { get; }
    bool CanCopy { get; }
    bool CanPrint { get; }
    bool CanPrintHighQuality { get; }
    Size GetPageSize(int index);
    IReadOnlyList<PdfWord> ReadWords(int index);
    IReadOnlyList<Rect> FindText(int index, string query, int limit);
    BitmapSource Render(int index, double pixelsPerPoint);
}

internal sealed class MuPdfDocument : IPdfDocument
{
    private readonly Document document;

    public MuPdfDocument(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("PDF 파일을 찾을 수 없습니다.", path);

        document = new Document(path);
        try
        {
            if (document.NeedsPass)
                throw new InvalidDataException("이 PDF는 암호로 보호되어 있습니다.");
            if (document.PageCount < 1)
                throw new InvalidDataException("읽을 수 있는 페이지가 없습니다.");
        }
        catch
        {
            document.Dispose();
            throw;
        }
    }

    public int PageCount => document.PageCount;
    public bool CanCopy => HasPermission(PermissionCodes.PDF_PERM_COPY);
    public bool CanPrint => HasPermission(PermissionCodes.PDF_PERM_PRINT);
    public bool CanPrintHighQuality => HasPermission(PermissionCodes.PDF_PERM_PRINT_HQ);

    private bool HasPermission(PermissionCodes permission) => (document.Permissions & (int)permission) != 0;

    public IReadOnlyList<PdfWord> ReadWords(int index)
    {
        if (!CanCopy)
            return [];
        using var page = document[index];
        using var text = page.GetTextPage();
        var rotation = page.RotationMatrix;
        return text.ExtractWords()
            .Select(word => new PdfWord(word.Text, ToPageRect(new MuPDF.NET.Rect(word.X0, word.Y0, word.X1, word.Y1) * rotation),
                word.BlockNum, word.LineNum))
            .Where(word => !word.Bounds.IsEmpty)
            .ToArray();
    }

    public IReadOnlyList<Rect> FindText(int index, string query, int limit)
    {
        using var page = document[index];
        var rotation = page.RotationMatrix;
        return page.SearchForRects(query, maxHits: limit)
            .Select(bounds => ToPageRect(bounds * rotation))
            .Where(bounds => !bounds.IsEmpty)
            .ToArray();
    }

    private static Rect ToPageRect(MuPDF.NET.Rect bounds)
    {
        if (!double.IsFinite(bounds.X0) || !double.IsFinite(bounds.Y0) ||
            !double.IsFinite(bounds.X1) || !double.IsFinite(bounds.Y1) ||
            bounds.Width <= 0 || bounds.Height <= 0)
            return Rect.Empty;
        return new Rect(bounds.X0, bounds.Y0, bounds.Width, bounds.Height);
    }

    public Size GetPageSize(int index)
    {
        using var page = document[index];
        var bounds = page.Rect;
        if (!double.IsFinite(bounds.Width) || !double.IsFinite(bounds.Height) || bounds.Width <= 0 || bounds.Height <= 0)
            throw new InvalidDataException("페이지 크기가 올바르지 않습니다.");
        return new Size(bounds.Width, bounds.Height);
    }

    public BitmapSource Render(int index, double pixelsPerPoint)
    {
        using var page = document[index];
        var bounds = page.Rect;
        double width = Math.Max(1, bounds.Width);
        double height = Math.Max(1, bounds.Height);
        double scale = Math.Min(pixelsPerPoint, Math.Sqrt(5_000_000d / width / height));
        scale = Math.Min(scale, 4094 / Math.Max(width, height));

        using var pixmap = page.GetPixmap(matrix: new MuPDF.NET.Matrix((float)scale, (float)scale));
        var bitmap = BitmapSource.Create(pixmap.W, pixmap.H, 96, 96, PixelFormats.Rgb24,
            null, pixmap.SamplesPtr, checked(pixmap.Stride * pixmap.H), pixmap.Stride);
        bitmap.Freeze();
        return bitmap;
    }

    public void Dispose() => document.Dispose();
}

internal readonly record struct PdfWord(string Text, Rect Bounds, int Block, int Line);
internal readonly record struct SearchHit(int Page, Rect Bounds);

// Access to each native document stays serialized, including disposal.
internal sealed class DocumentSession(IPdfDocument document, Size firstPage)
{
    private readonly SemaphoreSlim gate = new(1);
    private readonly CancellationTokenSource lifetime = new();
    public int Count { get; } = document.PageCount;
    public Size FirstPage { get; } = firstPage;
    public bool CanCopy { get; } = document.CanCopy;
    public bool CanPrint { get; } = document.CanPrint;
    public bool CanPrintHighQuality { get; } = document.CanPrintHighQuality;
    public bool IsClosed => lifetime.IsCancellationRequested;

    public async Task<T> Run<T>(Func<IPdfDocument, T> operation, CancellationToken cancellation = default)
    {
        using var linked = cancellation.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, cancellation) : null;
        var token = linked?.Token ?? lifetime.Token;
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => operation(document), token).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task Close()
    {
        lifetime.Cancel();
        await gate.WaitAsync().ConfigureAwait(false);
        try { await Task.Run(document.Dispose).ConfigureAwait(false); }
        finally { gate.Release(); }
    }
}

