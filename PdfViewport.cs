using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace QuickPDF;

internal sealed class PdfViewport : FrameworkElement, IScrollInfo
{
    private const double MarginSize = 24;
    private const double Gap = 16;
    private const double PointsToDip = 96d / 72;
    private static readonly Brush Paper = Brushes.White;
    private static readonly Brush Shadow = new SolidColorBrush(Color.FromArgb(27, 30, 49, 56));
    private readonly PageCache cache = new();
    private readonly HashSet<int> errors = new();
    private DocumentSession? document;
    private Size[] sizes = [];
    private double[] tops = [];
    private double widest;
    private double scale = PointsToDip;
    private bool renderRunning;
    private bool renderPending;
    private int fitPage;
    private Size viewport;
    private enum ZoomMode { Manual, Width, Page }
    private ZoomMode zoomMode;
    public event Action? Changed;

    public int Count => sizes.Length;
    public int CurrentPage => Count == 0 ? 0 : PageAt(VerticalOffset + Math.Min(MarginSize + 1, ViewportHeight / 2));
    public int ZoomPercent => (int)Math.Round(scale / PointsToDip * 100);
    public bool CurrentPageFailed => errors.Contains(CurrentPage);
    public bool HasRenderAttempt { get; private set; }

    public void SetDocument(DocumentSession? session)
    {
        document = session;
        cache.Clear();
        errors.Clear();
        HasRenderAttempt = false;
        sizes = session is null ? [] : new Size[session.Count];
        if (session is not null)
            Array.Fill(sizes, session.FirstPage);
        tops = new double[sizes.Length];
        fitPage = 0;
        zoomMode = ZoomMode.Width;
        HorizontalOffset = VerticalOffset = 0;
        Reflow();
    }

    private void Reflow()
    {
        widest = sizes.Length == 0 ? 0 : sizes.Max(s => s.Width);
        if (Count > 0 && ViewportWidth > MarginSize * 2)
        {
            if (zoomMode == ZoomMode.Width)
                scale = FitScale((ViewportWidth - MarginSize * 2) / widest);
            else if (zoomMode == ZoomMode.Page && ViewportHeight > MarginSize * 2)
            {
                var page = sizes[fitPage];
                scale = FitScale(Math.Min((ViewportWidth - MarginSize * 2) / page.Width,
                    (ViewportHeight - MarginSize * 2) / page.Height));
            }
        }
        double y = MarginSize;
        for (int i = 0; i < Count; i++)
        {
            tops[i] = y;
            y += sizes[i].Height * scale + Gap;
        }
        ExtentHeight = Count == 0 ? ViewportHeight : Math.Max(tops[^1] - MarginSize + ViewportHeight, y + MarginSize - Gap);
        ExtentWidth = Math.Max(ViewportWidth, widest * scale + MarginSize * 2);
        ClampOffsets();
        Refresh();
    }

    private static double FitScale(double value) => Math.Clamp(value, 0.0001, 8 * PointsToDip);

    private int PageAt(double y)
    {
        int index = Array.BinarySearch(tops, y);
        return Math.Clamp(index < 0 ? ~index - 1 : index, 0, Count - 1);
    }

    private Rect PageRect(int index)
    {
        var size = sizes[index];
        double width = size.Width * scale;
        return new Rect((ExtentWidth - width) / 2, tops[index], width, size.Height * scale);
    }

    private (int Page, double X, double Y) Capture(Point location)
    {
        int page = PageAt(VerticalOffset + location.Y);
        var rect = PageRect(page);
        return (page, (HorizontalOffset + location.X - rect.X) / scale,
            (VerticalOffset + location.Y - rect.Y) / scale);
    }

    private void Restore((int Page, double X, double Y) anchor, Point location)
    {
        var rect = PageRect(anchor.Page);
        HorizontalOffset = rect.X + anchor.X * scale - location.X;
        VerticalOffset = rect.Y + anchor.Y * scale - location.Y;
        ClampOffsets();
        Refresh();
    }

    public void UpdateSizes(int start, Size[] dimensions)
    {
        var location = new Point(ViewportWidth / 2, 0);
        var anchor = Capture(location);
        dimensions.CopyTo(sizes, start);
        Reflow();
        Restore(anchor, location);
    }

    public void Zoom(double factor, Point anchorPoint)
    {
        if (Count == 0)
            return;
        var anchor = Capture(anchorPoint);
        zoomMode = ZoomMode.Manual;
        scale = FitScale(scale * factor);
        Reflow();
        Restore(anchor, anchorPoint);
    }

    public void SetFit(bool page)
    {
        if (Count == 0)
            return;
        fitPage = CurrentPage;
        zoomMode = page ? ZoomMode.Page : ZoomMode.Width;
        Reflow();
        GoTo(fitPage);
    }

    public void GoTo(int index)
    {
        if (Count == 0)
            return;
        index = Math.Clamp(index, 0, Count - 1);
        if (zoomMode == ZoomMode.Page)
        {
            fitPage = index;
            Reflow();
        }
        HorizontalOffset = (ExtentWidth - ViewportWidth) / 2;
        VerticalOffset = tops[index] - MarginSize;
        ClampOffsets();
        Refresh();
    }

    protected override Size MeasureOverride(Size available) => new(
        double.IsFinite(available.Width) ? available.Width : 0,
        double.IsFinite(available.Height) ? available.Height : 0);

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (viewport != finalSize)
        {
            var anchor = Count > 0 ? Capture(new Point(ViewportWidth / 2, 0)) : default;
            viewport = finalSize;
            Reflow();
            if (Count > 0)
                Restore(anchor, new Point(ViewportWidth / 2, 0));
        }
        return finalSize;
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi) => Refresh();

    protected override void OnRender(DrawingContext drawing)
    {
        drawing.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (Count == 0)
            return;

        foreach (int index in VisiblePages())
        {
            var rect = PageRect(index);
            rect.Offset(-HorizontalOffset, -VerticalOffset);
            var shadow = rect;
            shadow.Offset(0, 3);
            drawing.DrawRectangle(Shadow, null, shadow);
            drawing.DrawRectangle(Paper, null, rect);
            if (cache.Get(index) is { } entry)
                drawing.DrawImage(entry.Image, rect);
            else if (errors.Contains(index))
            {
                var message = new FormattedText("페이지를 표시할 수 없습니다.", CultureInfo.CurrentUICulture,
                    FlowDirection.LeftToRight, new Typeface("Segoe UI"), 14, Brushes.DarkSlateGray,
                    VisualTreeHelper.GetDpi(this).PixelsPerDip);
                drawing.DrawText(message, rect.TopLeft + new Vector(12, 12));
            }
        }
    }

    private IEnumerable<int> VisiblePages()
    {
        if (Count == 0 || ViewportHeight <= 0)
            yield break;
        double bottom = VerticalOffset + ViewportHeight;
        for (int index = PageAt(VerticalOffset); index < Count && tops[index] < bottom; index++)
        {
            if (tops[index] + sizes[index].Height * scale > VerticalOffset)
                yield return index;
        }
    }

    private int Resolution => Math.Max(1, (int)Math.Round(scale * VisualTreeHelper.GetDpi(this).DpiScaleX * 256));

    private void Refresh()
    {
        InvalidateVisual();
        ScrollOwner?.InvalidateScrollInfo();
        Changed?.Invoke();
        if (document is null)
            return;
        renderPending = true;
        if (!renderRunning)
        {
            renderRunning = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => _ = RenderVisible()));
        }
    }

    private async Task RenderVisible()
    {
        try
        {
            while (renderPending && document is { } session)
            {
                renderPending = false;
                int resolution = Resolution;
                var visible = VisiblePages().ToArray();
                foreach (int index in visible)
                {
                    if (!ReferenceEquals(session, document) || renderPending)
                        break;
                    if (errors.Contains(index) || cache.Get(index)?.Resolution == resolution)
                        continue;
                    try
                    {
                        var bitmap = await session.Run(pdf => pdf.Render(index, resolution / 256d));
                        if (ReferenceEquals(session, document) && resolution == Resolution)
                            cache.Add(new PageCache.Entry(index, resolution, bitmap));
                    }
                    catch (OperationCanceledException) when (session.IsClosed) { break; }
                    catch (Exception) when (ReferenceEquals(session, document))
                    {
                        errors.Add(index);
                    }
                    catch (Exception) when (!ReferenceEquals(session, document)) { break; }

                    if (ReferenceEquals(session, document))
                    {
                        HasRenderAttempt = true;
                        InvalidateVisual();
                        Changed?.Invoke();
                    }
                }
            }
        }
        finally { renderRunning = false; }
    }

    public ScrollViewer? ScrollOwner { get; set; }
    public bool CanHorizontallyScroll { get; set; }
    public bool CanVerticallyScroll { get; set; }
    public double ExtentWidth { get; private set; }
    public double ExtentHeight { get; private set; }
    public double ViewportWidth => viewport.Width;
    public double ViewportHeight => viewport.Height;
    public double HorizontalOffset { get; private set; }
    public double VerticalOffset { get; private set; }

    private void ClampOffsets()
    {
        HorizontalOffset = Math.Clamp(HorizontalOffset, 0, ExtentWidth - ViewportWidth);
        VerticalOffset = Math.Clamp(VerticalOffset, 0, ExtentHeight - ViewportHeight);
    }

    public void SetHorizontalOffset(double offset)
    {
        double clamped = Math.Clamp(offset, 0, ExtentWidth - ViewportWidth);
        if (clamped == HorizontalOffset)
            return;
        HorizontalOffset = clamped;
        Refresh();
    }

    public void SetVerticalOffset(double offset)
    {
        double clamped = Math.Clamp(offset, 0, ExtentHeight - ViewportHeight);
        if (clamped == VerticalOffset)
            return;
        VerticalOffset = clamped;
        Refresh();
    }

    public void LineUp() => SetVerticalOffset(VerticalOffset - 40);
    public void LineDown() => SetVerticalOffset(VerticalOffset + 40);
    public void LineLeft() => SetHorizontalOffset(HorizontalOffset - 40);
    public void LineRight() => SetHorizontalOffset(HorizontalOffset + 40);
    public void PageUp() => SetVerticalOffset(VerticalOffset - ViewportHeight);
    public void PageDown() => SetVerticalOffset(VerticalOffset + ViewportHeight);
    public void PageLeft() => SetHorizontalOffset(HorizontalOffset - ViewportWidth);
    public void PageRight() => SetHorizontalOffset(HorizontalOffset + ViewportWidth);
    public void MouseWheelUp() => SetVerticalOffset(VerticalOffset - 120);
    public void MouseWheelDown() => SetVerticalOffset(VerticalOffset + 120);
    public void MouseWheelLeft() => SetHorizontalOffset(HorizontalOffset - 120);
    public void MouseWheelRight() => SetHorizontalOffset(HorizontalOffset + 120);
    public Rect MakeVisible(Visual visual, Rect rectangle) => rectangle;
}


