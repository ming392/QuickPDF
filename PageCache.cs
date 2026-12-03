using System.Windows.Media.Imaging;

namespace QuickPDF;

internal sealed class PageCache
{
    private const long Budget = 96L * 1024 * 1024;
    private readonly Dictionary<int, LinkedListNode<Entry>> entries = new();
    private readonly LinkedList<Entry> recency = new();
    private long bytes;

    internal sealed record Entry(int Page, int Resolution, BitmapSource Image)
    {
        public long Bytes => (long)Image.PixelWidth * Image.PixelHeight * 4;
    }

    public Entry? Get(int page)
    {
        if (!entries.TryGetValue(page, out var node))
            return null;
        recency.Remove(node);
        recency.AddFirst(node);
        return node.Value;
    }

    public void Add(Entry entry)
    {
        if (entries.Remove(entry.Page, out var previous))
        {
            bytes -= previous.Value.Bytes;
            recency.Remove(previous);
        }
        while (bytes + entry.Bytes > Budget && recency.Last is { } oldest)
        {
            entries.Remove(oldest.Value.Page);
            bytes -= oldest.Value.Bytes;
            recency.RemoveLast();
        }
        if (entry.Bytes > Budget)
            return;
        entries.Add(entry.Page, recency.AddFirst(entry));
        bytes += entry.Bytes;
    }

    public void Clear()
    {
        entries.Clear();
        recency.Clear();
        bytes = 0;
    }
}
