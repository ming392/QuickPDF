using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace QuickPDF;

public partial class ReaderWindow : Window
{
    private readonly PdfViewport view = new();
    private DocumentSession? document;
    private DocumentSession? sizing;
    private int openVersion;
    private bool opening;
    private string? notice;

    public ReaderWindow()
    {
        InitializeComponent();
        var uri = new Uri("pack://application:,,,/QuickPDF;component/Assets/QuickPDF.ico");
        using (var iconStream = Application.GetResourceStream(uri).Stream)
        {
            var icon = new IconBitmapDecoder(iconStream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            Icon = icon.Frames.OrderByDescending(frame => frame.PixelWidth).First();
        }
        BrandIcon.Source = Icon;
        Scroller.Content = view;
        view.ClipToBounds = true;
        view.Focusable = true;
        view.Changed += UpdateToolbar;
    }

    public async Task OpenPdf(string path)
    {
        int version = ++openVersion;
        opening = true;
        notice = null;
        EmptyMessage.Text = "PDF를 여는 중…";
        Status.Text = "PDF를 여는 중…";
        DocumentSession? next = null;
        try
        {
            path = Path.GetFullPath(path);
            if (!string.Equals(Path.GetExtension(path), ".pdf", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("PDF 파일을 선택하세요.");
            next = await Task.Run(() =>
            {
                var pdf = new MuPdfDocument(path);
                try { return new DocumentSession(pdf, pdf.GetPageSize(0)); }
                catch { pdf.Dispose(); throw; }
            });
            if (version != openVersion)
            {
                await next.Close();
                return;
            }

            var previous = document;
            document = next;
            sizing = null;
            FileLabel.Text = Path.GetFileName(path);
            FileLabel.ToolTip = path;
            Title = $"{FileLabel.Text} — QuickPDF";
            Empty.Visibility = Visibility.Collapsed;
            view.SetDocument(next);
            view.Focus();
            if (previous is not null)
                _ = CloseSession(previous);
        }
        catch (Exception ex)
        {
            if (version != openVersion)
                return;
            notice = ex is FileNotFoundException or InvalidDataException ? ex.Message
                : ex is UnauthorizedAccessException ? "이 PDF에 접근할 수 없습니다."
                : "PDF를 열 수 없습니다. 파일이 손상되었거나 읽을 수 없는 상태입니다.";
            System.Diagnostics.Trace.TraceError(ex.ToString());
            EmptyMessage.Text = notice;
        }
        finally
        {
            if (version == openVersion)
            {
                opening = false;
                UpdateToolbar();
            }
        }
    }

    private static async Task CloseSession(DocumentSession session)
    {
        try { await session.Close(); }
        catch (Exception ex) { System.Diagnostics.Trace.TraceError(ex.ToString()); }
    }

    protected override void OnClosed(EventArgs e)
    {
        ++openVersion;
        if (document is not null)
            _ = CloseSession(document);
        base.OnClosed(e);
    }

    private async Task LoadDimensions(DocumentSession session)
    {
        const int Batch = 64;
        try
        {
            for (int start = 1; start < session.Count; start += Batch)
            {
                await Dispatcher.Yield(DispatcherPriority.ContextIdle);
                if (session != document)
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
                if (session != document)
                    return;
                view.UpdateSizes(first, dimensions);
            }
        }
        catch (OperationCanceledException) when (session.IsClosed) { }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceError(ex.ToString());
            if (session == document)
            {
                notice = "일부 페이지 크기를 확인할 수 없습니다.";
                UpdateToolbar();
            }
        }
    }

    private void UpdateToolbar()
    {
        Tools.IsEnabled = view.Count > 0;
        if (!PageNumber.IsKeyboardFocused)
            PageNumber.Text = view.Count == 0 ? "" : (view.CurrentPage + 1).ToString();
        PageTotal.Text = view.Count == 0 ? "" : $"/ {view.Count}";
        ZoomLabel.Text = view.Count == 0 ? "" : $"{view.ZoomPercent}%";
        Status.Text = opening ? "PDF를 여는 중…" : notice ??
            (view.CurrentPageFailed ? "이 페이지를 표시할 수 없습니다." :
                view.Count == 0 ? "QuickPDF 0.1.1" : "Ctrl+휠로 확대 및 축소");
        if (document is { } session && session != sizing && view.HasRenderAttempt)
        {
            sizing = session;
            _ = LoadDimensions(session);
        }
    }

    private void ChooseFile(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "PDF (*.pdf)|*.pdf", CheckFileExists = true };
        if (dialog.ShowDialog(this) == true)
            _ = OpenPdf(dialog.FileName);
    }

    private static string? DroppedPdf(IDataObject data) =>
        data.GetData(DataFormats.FileDrop) is string[] paths
            ? paths.FirstOrDefault(p => string.Equals(Path.GetExtension(p), ".pdf", StringComparison.OrdinalIgnoreCase))
            : null;

    private void CheckDrop(object sender, DragEventArgs e)
    {
        e.Effects = DroppedPdf(e.Data) is null ? DragDropEffects.None : DragDropEffects.Copy;
        e.Handled = true;
    }

    private void OpenDrop(object sender, DragEventArgs e)
    {
        if (DroppedPdf(e.Data) is { } path)
            _ = OpenPdf(path);
        e.Handled = true;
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
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && e.Key == Key.O)
            ChooseFile(this, e);
        else if (view.Count == 0)
            return;
        else if (PageNumber.IsKeyboardFocused)
        {
            if (e.Key == Key.Enter)
            {
                if (int.TryParse(PageNumber.Text, out int page) && page >= 1 && page <= view.Count)
                    view.GoTo(page - 1);
                view.Focus();
            }
            else if (e.Key == Key.Escape)
                view.Focus();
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
                case Key.Space when e.OriginalSource is System.Windows.Controls.Button: return;
                case Key.Space when Keyboard.Modifiers.HasFlag(ModifierKeys.Shift): view.PageUp(); break;
                case Key.Space: view.PageDown(); break;
                case Key.Home: view.GoTo(0); break;
                case Key.End: view.GoTo(view.Count - 1); break;
                default: return;
            }
        }
        e.Handled = true;
    }
}


