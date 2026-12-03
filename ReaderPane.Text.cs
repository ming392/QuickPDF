using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace QuickPDF;

public partial class ReaderPane
{
    private const int SearchLimit = 20000;
    private const int PerPageSearchLimit = 1024;
    private readonly List<SearchHit> hits = [];
    private CancellationTokenSource? searchCancellation;
    private string? searchedQuery;
    private bool searchRunning;
    private bool searchTruncated;
    private int searchIndex = -1;

    private int selectionVersion;
    private int wordPage = -1;
    private int dragPage;
    private IReadOnlyList<PdfWord> words = [];
    private Point dragStart;
    private Point dragEnd;
    private bool dragging;
    private bool selectionMoved;
    private (int First, int Last)? selectedWordRange;

    private void ShowSearch(object sender, RoutedEventArgs e) => OpenSearch();
    private void HideSearch(object sender, RoutedEventArgs e) => CloseSearch();
    private void FindPrevious(object sender, RoutedEventArgs e) => StartOrStepSearch(-1);
    private void FindNext(object sender, RoutedEventArgs e) => StartOrStepSearch(1);

    internal void OpenSearch()
    {
        if (document is null)
            return;
        FindBar.Visibility = Visibility.Visible;
        FindQuery.Focus();
        FindQuery.SelectAll();
        if (searchedQuery is null && !string.IsNullOrWhiteSpace(FindQuery.Text))
            FindResult.Text = "Enter로 검색";
    }

    private void CloseSearch()
    {
        CancelSearch();
        FindResult.Text = "";
        FindBar.Visibility = Visibility.Collapsed;
        FocusDocument();
    }

    private void SearchQueryChanged(object sender, TextChangedEventArgs e)
    {
        CancelSearch();
        FindResult.Text = string.IsNullOrWhiteSpace(FindQuery.Text) ? "" : "Enter로 검색";
    }

    private void CancelSearch()
    {
        searchCancellation?.Cancel();
        searchCancellation = null;
        searchedQuery = null;
        searchRunning = searchTruncated = false;
        hits.Clear();
        searchIndex = -1;
        view.SetSearchHit(null);
    }

    private void StartOrStepSearch(int direction)
    {
        if (document is not { } session)
            return;
        string query = FindQuery.Text.Trim();
        if (query.Length == 0)
        {
            FindQuery.Focus();
            return;
        }

        if (!string.Equals(query, searchedQuery, StringComparison.Ordinal))
        {
            _ = SearchDocument(session, query, direction);
            return;
        }
        if (hits.Count > 0)
            ShowHit((searchIndex + direction + hits.Count) % hits.Count);
    }

    private async Task SearchDocument(DocumentSession session, string query, int direction)
    {
        CancelSearch();
        using var request = new CancellationTokenSource();
        searchCancellation = request;
        searchedQuery = query;
        searchRunning = true;
        FindResult.Text = "검색 중…";
        int start = view.CurrentPage;
        try
        {
            for (int scan = 0; scan < session.Count && hits.Count < SearchLimit; scan++)
            {
                // Yield to scrolling/rendering between pages while the search runs.
                await Dispatcher.Yield(DispatcherPriority.Background);
                request.Token.ThrowIfCancellationRequested();
                int page = (start + scan) % session.Count;
                int limit = Math.Min(PerPageSearchLimit, SearchLimit - hits.Count);
                var matches = await session.Run(pdf => pdf.FindText(page, query, limit), request.Token);
                request.Token.ThrowIfCancellationRequested();
                searchTruncated |= matches.Count >= limit;
                foreach (var bounds in matches)
                    hits.Add(new SearchHit(page, bounds));
                if (searchIndex < 0 && hits.Count > 0 && direction > 0)
                    ShowHit(0);
                else if (matches.Count > 0)
                    UpdateSearchStatus();
            }

            searchRunning = false;
            if (searchIndex < 0 && hits.Count > 0)
                ShowHit(direction < 0 ? hits.Count - 1 : 0);
            else
                UpdateSearchStatus();
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested || session.IsClosed) { }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceError(ex.ToString());
            if (ReferenceEquals(searchCancellation, request))
            {
                searchRunning = false;
                FindResult.Text = hits.Count > 0 ? "일부 페이지만 검색됨" : "이 PDF를 검색할 수 없습니다.";
            }
        }
        finally
        {
            if (ReferenceEquals(searchCancellation, request))
                searchCancellation = null;
        }
    }

    private void ShowHit(int index)
    {
        searchIndex = index;
        view.SetSearchHit(hits[index]);
        UpdateSearchStatus();
    }

    private void UpdateSearchStatus()
    {
        if (searchIndex < 0)
        {
            FindResult.Text = searchRunning ? "검색 중…" : "검색 결과 없음";
            return;
        }

        string suffix = searchRunning ? " · 검색 중…" : searchTruncated ? " · 일부 결과" : "";
        FindResult.Text = $"{searchIndex + 1} / {hits.Count}{suffix}";
    }

    private async void StartSelection(object sender, MouseButtonEventArgs e)
    {
        ClearTextSelection();
        FocusDocument();
        if (document is not { CanCopy: true } session || view.TextPosition(e.GetPosition(view)) is not { } location)
            return;

        if (!view.CaptureMouse())
            return;
        int version = selectionVersion;
        dragPage = location.Page;
        dragStart = dragEnd = location.Position;
        dragging = true;
        selectionMoved = false;
        e.Handled = true;

        if (wordPage == location.Page)
            return;
        try
        {
            var extracted = await session.Run(pdf => pdf.ReadWords(location.Page));
            if (closed || version != selectionVersion)
                return;
            words = extracted;
            wordPage = location.Page;
            UpdateSelection();
        }
        catch (OperationCanceledException) when (session.IsClosed) { }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceError(ex.ToString());
            if (!closed && version == selectionVersion)
                Status.Text = "이 페이지의 텍스트를 읽을 수 없습니다.";
        }
    }


    private void ExtendSelection(object sender, MouseEventArgs e)
    {
        if (!dragging || e.LeftButton != MouseButtonState.Pressed)
            return;
        UpdateDrag(e.GetPosition(view));
    }

    private void EndSelection(object sender, MouseButtonEventArgs e)
    {
        if (!dragging)
            return;
        UpdateDrag(e.GetPosition(view));
        dragging = false;
        view.ReleaseMouseCapture();
        e.Handled = true;
    }

    private void UpdateDrag(Point location)
    {
        if (view.TextPosition(location, dragPage) is not { } point)
            return;
        dragEnd = point.Position;
        selectionMoved |= (dragEnd - dragStart).LengthSquared >= 9;
        if (selectionMoved)
            UpdateSelection();
    }

    private void UpdateSelection()
    {
        if (!selectionMoved || wordPage != dragPage || words.Count == 0)
            return;

        int first = ClosestWord(dragStart);
        var startBounds = words[first].Bounds;
        startBounds.Inflate(5, 5);
        if (!startBounds.Contains(dragStart))
            return;

        int last = ClosestWord(dragEnd);
        selectedWordRange = (Math.Min(first, last), Math.Max(first, last));
        var (begin, end) = selectedWordRange.Value;
        view.SetTextSelection(wordPage, words.Skip(begin).Take(end - begin + 1).Select(word => word.Bounds).ToArray());
    }

    private int ClosestWord(Point point)
    {
        int best = 0;
        double bestDistance = double.PositiveInfinity;
        for (int i = 0; i < words.Count; i++)
        {
            var word = words[i].Bounds;
            double dx = point.X - Math.Clamp(point.X, word.Left, word.Right);
            double dy = point.Y - Math.Clamp(point.Y, word.Top, word.Bottom);
            double distance = dx * dx + 4 * dy * dy;
            if (distance < bestDistance)
            {
                best = i;
                bestDistance = distance;
                if (distance == 0)
                    break;
            }
        }
        return best;
    }

    private void ClearTextSelection()
    {
        selectionVersion++;
        dragging = false;
        if (view.IsMouseCaptured)
            view.ReleaseMouseCapture();
        selectedWordRange = null;
        view.SetTextSelection(-1, []);
    }

    private string SelectedText()
    {
        if (selectedWordRange is not { } selection)
            return "";
        var text = new StringBuilder();
        for (int i = selection.First; i <= selection.Last; i++)
        {
            if (i > selection.First)
            {
                var previous = words[i - 1];
                if (previous.Block != words[i].Block || previous.Line != words[i].Line)
                    text.AppendLine();
                else
                    text.Append(' ');
            }
            text.Append(words[i].Text);
        }
        return text.ToString();
    }

    private void CopySelection()
    {
        string text = SelectedText();
        if (text.Length == 0)
            return;
        try
        {
            Clipboard.SetText(text);
            Status.Text = "선택한 텍스트를 복사했습니다.";
        }
        catch (ExternalException ex)
        {
            System.Diagnostics.Trace.TraceError(ex.ToString());
            Status.Text = "클립보드에 복사할 수 없습니다. 다시 시도하세요.";
        }
    }
}
