using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MuPDF.NET;

namespace QuickPDF;

internal interface IPdfDocument : IDisposable
{
    int PageCount { get; }
    Size GetPageSize(int index);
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

// Access to each native document stays serialized, including disposal.
internal sealed class DocumentSession(IPdfDocument document, Size firstPage)
{
    private readonly SemaphoreSlim gate = new(1);
    private readonly CancellationTokenSource lifetime = new();
    public int Count { get; } = document.PageCount;
    public Size FirstPage { get; } = firstPage;
    public bool IsClosed => lifetime.IsCancellationRequested;

    public async Task<T> Run<T>(Func<IPdfDocument, T> operation)
    {
        var token = lifetime.Token;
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

