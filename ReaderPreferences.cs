using System.IO;
using System.Text.Json;
using System.Windows.Threading;

namespace QuickPDF;

internal readonly record struct ReadingPosition(int Page, double Offset);

internal sealed class ReaderPreferences
{
    private sealed record Entry(ReadingPosition Position, DateTimeOffset ReadAt);
    private sealed record SavedState(bool Dark, Dictionary<string, Entry>? Files);
    private const int Limit = 200;
    private readonly string path;
    private readonly DispatcherTimer timer;
    private readonly Dictionary<string, Entry> files = new(StringComparer.OrdinalIgnoreCase);
    private bool dirty;
    public bool Dark { get; private set; }

    public ReaderPreferences(string path)
    {
        this.path = path;
        timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(850) };
        timer.Tick += (_, _) => Flush();

        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length > 1_000_000)
                return;
            var state = JsonSerializer.Deserialize<SavedState>(File.ReadAllText(path));
            if (state is null)
                return;
            Dark = state.Dark;
            if (state.Files is not null)
            {
                foreach (var file in state.Files.OrderByDescending(item => item.Value.ReadAt).Take(Limit))
                    files[file.Key] = file.Value;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            System.Diagnostics.Trace.TraceError(ex.ToString());
        }
    }

    public ReadingPosition? Lookup(string file) => files.TryGetValue(file, out var entry) ? entry.Position : null;

    public void Remember(string file, ReadingPosition position)
    {
        if (files.TryGetValue(file, out var entry) && entry.Position == position)
            return;
        files[file] = new Entry(position, DateTimeOffset.UtcNow);
        if (files.Count > Limit)
            files.Remove(files.MinBy(item => item.Value.ReadAt).Key);
        Schedule();
    }

    public void SetDark(bool dark)
    {
        if (Dark == dark)
            return;
        Dark = dark;
        Schedule();
    }

    private void Schedule()
    {
        dirty = true;
        timer.Stop();
        timer.Start();
    }

    public void Flush()
    {
        timer.Stop();
        if (!dirty)
            return;
        string temporary = path + "." + Environment.ProcessId + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(temporary, JsonSerializer.Serialize(new SavedState(Dark, files)));
            File.Move(temporary, path, overwrite: true);
            dirty = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceError(ex.ToString());
        }
    }
}
