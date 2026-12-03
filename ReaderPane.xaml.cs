using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace QuickPDF;

public partial class ReaderPane : UserControl, IDisposable
{
    private readonly PdfViewport view = new();
    private readonly ReaderPreferences preferences;
    private DocumentSession? document;
    private DocumentSession? sizing;
    private bool active;
    private bool opening;
    private bool closed;
    private bool printing;
    private string? notice;

    internal ReaderPane(string path, ReaderPreferences preferences)
    {
        FilePath = path;
        this.preferences = preferences;
        InitializeComponent();
        Scroller.Content = view;
        view.ClipToBounds = true;
        view.Focusable = true;
        view.Changed += UpdateToolbar;
        view.MouseLeftButtonDown += StartSelection;
        view.MouseMove += ExtendSelection;
        view.MouseLeftButtonUp += EndSelection;
        view.LostMouseCapture += (_, _) => dragging = false;
    }

    internal string FilePath { get; }

    internal async Task LoadPdf()
    {
        if (closed || opening || document is not null)
            return;
        opening = true;
        notice = null;
        EmptyMessage.Text = "PDF를 여는 중…";
        UpdateToolbar();
        try
        {
            var next = await Task.Run(() =>
            {
                var pdf = new MuPdfDocument(FilePath);
                try { return new DocumentSession(pdf, pdf.GetPageSize(0)); }
                catch { pdf.Dispose(); throw; }
            });
            if (closed)
            {
                await CloseSession(next);
                return;
            }

            document = next;
            EmptyMessage.Visibility = Visibility.Collapsed;
            view.SetDocument(next);
            if (preferences.Lookup(FilePath) is { } position)
                view.RestoreReadingPosition(position);
        }
        catch (Exception ex)
        {
            if (closed)
                return;
            notice = ex is FileNotFoundException or InvalidDataException ? ex.Message
                : ex is UnauthorizedAccessException ? "이 PDF에 접근할 수 없습니다."
                : "PDF를 열 수 없습니다. 파일이 손상되었거나 읽을 수 없는 상태입니다.";
            System.Diagnostics.Trace.TraceError(ex.ToString());
            EmptyMessage.Text = notice;
        }
        finally
        {
            opening = false;
            if (!closed)
                UpdateToolbar();
        }
    }

    internal void SetActive(bool value)
    {
        if (!value)
            SaveReadingPosition();
        active = value;
        view.SetActive(value);
    }

    internal void FocusDocument()
    {
        if (active && view.Count > 0)
            view.Focus();
    }

    private void SaveReadingPosition()
    {
        if (active && !opening && view.Count > 0)
            preferences.Remember(FilePath, view.GetReadingPosition());
    }

    private static async Task CloseSession(DocumentSession session)
    {
        try { await session.Close(); }
        catch (Exception ex) { System.Diagnostics.Trace.TraceError(ex.ToString()); }
    }

    public void Dispose()
    {
        if (closed)
            return;
        SaveReadingPosition();
        closed = true;
        CancelSearch();
        ClearTextSelection();
        view.SetActive(false);
        view.SetDocument(null);
        if (document is { } session)
        {
            document = null;
            _ = CloseSession(session);
        }
    }

    private async Task LoadDimensions(DocumentSession session)
    {
        const int Batch = 64;
        try
        {
            for (int start = 1; start < session.Count; start += Batch)
            {
                await Dispatcher.Yield(DispatcherPriority.ContextIdle);
                if (closed)
                    return;
                int first = start;
                int length = Math.Min(Batch, session.Count - first);
                var dimensions = await session.Run(pdf =>
                {
                    var result = new Size[length];
                    for (int i = 0; i < length; i++)
                    {
                        try { result[i] = pdf.GetPageSize(first + i); }
                        catch (Exception ex) when (ex is not OutOfMemoryException)
                        {
                            result[i] = session.FirstPage;
                            System.Diagnostics.Trace.TraceError(ex.ToString());
                        }
                    }
                    return result;
                });
                if (closed)
                    return;
                view.UpdateSizes(first, dimensions);
            }
        }
        catch (OperationCanceledException) when (session.IsClosed) { }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceError(ex.ToString());
            if (!closed)
            {
                notice = "일부 페이지 크기를 확인할 수 없습니다.";
                UpdateToolbar();
            }
        }
    }

    private void UpdateToolbar()
    {
        if (closed)
            return;

        DocumentActions.IsEnabled = Tools.IsEnabled = view.Count > 0;
        if (!PageNumber.IsKeyboardFocused)
            PageNumber.Text = view.Count == 0 ? "" : (view.CurrentPage + 1).ToString();
        PageTotal.Text = view.Count == 0 ? "" : $"/ {view.Count}";
        ZoomLabel.Text = view.Count == 0 ? "" : $"{view.ZoomPercent}%";
        Status.Text = opening ? "PDF를 여는 중…" : notice ??
            (view.CurrentPageFailed ? "이 페이지를 표시할 수 없습니다." :
                view.Count == 0 ? "" : "Ctrl+휠로 확대 및 축소");
        SaveReadingPosition();
        if (document is { } session && session != sizing && view.HasRenderAttempt)
        {
            sizing = session;
            _ = LoadDimensions(session);
        }
    }

    private void HandleWheel(object sender, MouseWheelEventArgs e)
    {
        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || view.Count == 0)
            return;
        view.Zoom(Math.Pow(1.16, e.Delta / 120d), e.GetPosition(view));
        e.Handled = true;
    }

    private void ZoomAtCenter(double factor) => view.Zoom(factor, new Point(view.ViewportWidth / 2, view.ViewportHeight / 2));
    private void ZoomIn(object sender, RoutedEventArgs e) => ZoomAtCenter(1.16);
    private void ZoomOut(object sender, RoutedEventArgs e) => ZoomAtCenter(1 / 1.16);
    private void FitWidth(object sender, RoutedEventArgs e) => view.SetFit(false);
    private void FitPage(object sender, RoutedEventArgs e) => view.SetFit(true);
    private void PreviousPage(object sender, RoutedEventArgs e) => view.GoTo(view.CurrentPage - 1);
    private void NextPage(object sender, RoutedEventArgs e) => view.GoTo(view.CurrentPage + 1);
    private void PageNumberLostFocus(object sender, KeyboardFocusChangedEventArgs e) => UpdateToolbar();

    private void HandleKey(object sender, KeyEventArgs e)
    {
        if (view.Count == 0)
            return;
        if (FindQuery.IsKeyboardFocused)
        {
            if (e.Key is Key.Enter or Key.F3)
                StartOrStepSearch(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1);
            else if (e.Key == Key.Escape)
                CloseSearch();
            else
                return;
        }
        else if (PageNumber.IsKeyboardFocused)
        {
            if (e.Key == Key.Enter)
            {
                if (int.TryParse(PageNumber.Text, out int page) && page >= 1 && page <= view.Count)
                    view.GoTo(page - 1);
                FocusDocument();
            }
            else if (e.Key == Key.Escape)
                FocusDocument();
            else
                return;
        }
        else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            switch (e.Key)
            {
                case Key.Add: case Key.OemPlus: ZoomAtCenter(1.16); break;
                case Key.Subtract: case Key.OemMinus: ZoomAtCenter(1 / 1.16); break;
                case Key.D1: case Key.NumPad1: view.SetFit(false); break;
                case Key.D2: case Key.NumPad2: view.SetFit(true); break;
                case Key.G: PageNumber.Focus(); PageNumber.SelectAll(); break;
                case Key.C: CopySelection(); break;
                default: return;
            }
        }
        else
        {
            switch (e.Key)
            {
                case Key.Up: view.LineUp(); break;
                case Key.Down: view.LineDown(); break;
                case Key.Left when Keyboard.Modifiers.HasFlag(ModifierKeys.Shift): view.LineLeft(); break;
                case Key.Left: view.GoTo(view.CurrentPage - 1); break;
                case Key.Right when Keyboard.Modifiers.HasFlag(ModifierKeys.Shift): view.LineRight(); break;
                case Key.Right: view.GoTo(view.CurrentPage + 1); break;
                case Key.PageUp: view.PageUp(); break;
                case Key.PageDown: view.PageDown(); break;
                case Key.Space when e.OriginalSource is Button: return;
                case Key.Space when Keyboard.Modifiers.HasFlag(ModifierKeys.Shift): view.PageUp(); break;
                case Key.Space: view.PageDown(); break;
                case Key.Home: view.GoTo(0); break;
                case Key.End: view.GoTo(view.Count - 1); break;
                case Key.F3 when FindBar.Visibility == Visibility.Visible:
                    StartOrStepSearch(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1);
                    break;
                case Key.Escape when FindBar.Visibility == Visibility.Visible: CloseSearch(); break;
                case Key.Escape when selectedWordRange is not null: ClearTextSelection(); break;
                default: return;
            }
        }
        e.Handled = true;
    }

    private void Print(object sender, RoutedEventArgs e) => PrintDocument();

    internal void PrintDocument()
    {
        if (document is not { } session || printing)
            return;
        if (!session.CanPrint)
        {
            Status.Text = "이 PDF는 인쇄를 허용하지 않습니다.";
            return;
        }

        printing = true;
        try
        {
            var dialog = new PrintDialog
            {
                UserPageRangeEnabled = true, CurrentPageEnabled = true, MinPage = 1, MaxPage = (uint)session.Count
            };
            if (dialog.ShowDialog() != true || closed)
                return;

            int first = 0;
            int last = session.Count - 1;
            if (dialog.PageRangeSelection == PageRangeSelection.UserPages)
            {
                first = Math.Clamp(dialog.PageRange.PageFrom - 1, first, last);
                last = Math.Clamp(dialog.PageRange.PageTo - 1, first, last);
            }
            else if (dialog.PageRangeSelection == PageRangeSelection.CurrentPage)
                first = last = view.CurrentPage;

            var capabilities = dialog.PrintQueue.GetPrintCapabilities(dialog.PrintTicket);
            var area = capabilities.PageImageableArea;
            var paper = new Size(capabilities.OrientedPageMediaWidth ?? dialog.PrintableAreaWidth,
                capabilities.OrientedPageMediaHeight ?? dialog.PrintableAreaHeight);
            var printable = area is null ? new Rect(paper) :
                new Rect(area.OriginWidth, area.OriginHeight, area.ExtentWidth, area.ExtentHeight);
            if (printable.Width <= 0 || printable.Height <= 0)
                throw new InvalidOperationException("The printer returned an invalid printable area.");

            dialog.PrintDocument(new PdfPrintPaginator(session, first, last - first + 1, paper, printable), Path.GetFileName(FilePath));
            Status.Text = "인쇄 작업을 보냈습니다.";
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceError(ex.ToString());
            Status.Text = "인쇄할 수 없습니다. 프린터와 인쇄 설정을 확인하세요.";
        }
        finally { printing = false; }
    }
}
