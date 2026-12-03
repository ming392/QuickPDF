using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace QuickPDF;

internal sealed class PdfPrintPaginator(DocumentSession session, int first, int count, Size paper, Rect printable)
    : DocumentPaginator
{
    public override bool IsPageCountValid => true;
    public override int PageCount => count;
    public override Size PageSize { get; set; } = paper;
    public override IDocumentPaginatorSource? Source => null;

    public override DocumentPage GetPage(int pageNumber)
    {
        if (pageNumber < 0 || pageNumber >= PageCount)
            return DocumentPage.Missing;

        var image = session.Run(pdf =>
        {
            int index = first + pageNumber;
            var size = pdf.GetPageSize(index);
            double fit = Math.Min(printable.Width / size.Width, printable.Height / size.Height);
            var target = new Size(size.Width * fit, size.Height * fit);
            double dpi = session.CanPrintHighQuality ? 210 : 120;
            return (Bitmap: pdf.Render(index, fit * dpi / 96), Target: target);
        }).GetAwaiter().GetResult();

        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            var target = new Rect(printable.X + (printable.Width - image.Target.Width) / 2,
                printable.Y + (printable.Height - image.Target.Height) / 2, image.Target.Width, image.Target.Height);
            context.DrawImage(image.Bitmap, target);
        }
        return new DocumentPage(visual, PageSize, new Rect(PageSize), printable);
    }
}
