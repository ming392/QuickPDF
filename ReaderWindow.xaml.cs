using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace QuickPDF;

public partial class ReaderWindow : Window
{
    private readonly ReaderPreferences preferences;
    private readonly Dictionary<string, TabItem> documents = new(StringComparer.OrdinalIgnoreCase);
    private ReaderPane? activeReader;
    private bool closed;

    public ReaderWindow() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "QuickPDF", "state.json")) { }

    internal ReaderWindow(string settingsPath)
    {
        preferences = new ReaderPreferences(settingsPath);
        InitializeComponent();
        using var iconStream = Application.GetResourceStream(
            new Uri("pack://application:,,,/QuickPDF;component/Assets/QuickPDF.ico")).Stream;
        var icon = new IconBitmapDecoder(iconStream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        Icon = icon.Frames.OrderByDescending(frame => frame.PixelWidth).First();
        BrandIcon.Source = Icon;
        ApplyTheme();
    }

    public async Task OpenPdf(string path)
    {
        if (closed)
            return;

        try
        {
            path = Path.GetFullPath(path);
            if (!IsPdf(path))
                throw new ArgumentException("PDF 파일을 선택하세요.");
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            MessageBox.Show(this, "PDF 파일 경로를 확인하세요.", "QuickPDF", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (documents.TryGetValue(path, out var existing))
        {
            Tabs.SelectedItem = existing;
            FocusTab(existing);
            await ((ReaderPane)existing.Content).LoadPdf();
            return;
        }

        var pane = new ReaderPane(path, preferences);
        var tab = new TabItem { Content = pane, ToolTip = path };
        var header = new StackPanel { Orientation = Orientation.Horizontal };
        header.Children.Add(new TextBlock
        {
            Text = Path.GetFileName(path), MaxWidth = 156, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        var close = new Button
        {
            Content = "×", Width = 25, MinWidth = 25, Height = 25, Padding = new Thickness(0),
            Margin = new Thickness(6, 0, 0, 0), ToolTip = "탭 닫기 (Ctrl+W)"
        };
        AutomationProperties.SetName(close, $"{Path.GetFileName(path)} 탭 닫기");
        close.Click += (_, _) => CloseTab(tab);
        header.Children.Add(close);
        tab.Header = header;
        documents.Add(path, tab);
        Tabs.Visibility = Visibility.Visible;
        Welcome.Visibility = Visibility.Collapsed;
        Tabs.Items.Add(tab);
        Tabs.SelectedItem = tab;
        FocusTab(tab);
        await pane.LoadPdf();
        if (pane == activeReader && !closed)
            pane.FocusDocument();
    }

    internal async Task OpenFiles(IEnumerable<string> paths)
    {
        foreach (var path in paths)
            await OpenPdf(path);
    }

    private static bool IsPdf(string path) => string.Equals(Path.GetExtension(path), ".pdf", StringComparison.OrdinalIgnoreCase);

    private void ChooseFile(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "PDF (*.pdf)|*.pdf", CheckFileExists = true, Multiselect = true };
        if (dialog.ShowDialog(this) == true)
            _ = OpenFiles(dialog.FileNames);
    }

    private void TabChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, Tabs))
            return;
        activeReader?.SetActive(false);
        activeReader = (Tabs.SelectedItem as TabItem)?.Content as ReaderPane;
        activeReader?.SetActive(true);
        Title = activeReader is null ? "QuickPDF" : $"{Path.GetFileName(activeReader.FilePath)} — QuickPDF";
        if (Tabs.SelectedItem is TabItem selected)
            FocusTab(selected);
    }

    private void FocusTab(TabItem item)
    {
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (!closed && ReferenceEquals(Tabs.SelectedItem, item))
            {
                item.BringIntoView();
                activeReader?.FocusDocument();
            }
        }));
    }

    private void CloseTab(TabItem tab)
    {
        var pane = (ReaderPane)tab.Content;
        documents.Remove(pane.FilePath);
        Tabs.Items.Remove(tab);
        pane.Dispose();
        if (Tabs.Items.Count == 0)
        {
            Tabs.Visibility = Visibility.Collapsed;
            Welcome.Visibility = Visibility.Visible;
        }
    }

    private static IEnumerable<string> DroppedPdfs(IDataObject data) =>
        data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] paths
            ? paths.Where(IsPdf) : [];

    private void CheckDrop(object sender, DragEventArgs e)
    {
        e.Effects = DroppedPdfs(e.Data).Any() ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OpenDrop(object sender, DragEventArgs e)
    {
        _ = OpenFiles(DroppedPdfs(e.Data));
        e.Handled = true;
    }

    private void HandleKey(object sender, KeyEventArgs e)
    {
        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            return;
        switch (e.Key)
        {
            case Key.O:
                ChooseFile(this, e);
                break;
            case Key.F when activeReader is not null:
                activeReader.OpenSearch();
                break;
            case Key.P when activeReader is not null:
                activeReader.PrintDocument();
                break;
            case Key.W when Tabs.SelectedItem is TabItem tab:
                CloseTab(tab);
                break;
            case Key.Tab when Tabs.Items.Count > 1:
                int step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1;
                Tabs.SelectedIndex = (Tabs.SelectedIndex + step + Tabs.Items.Count) % Tabs.Items.Count;
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void ToggleTheme(object sender, RoutedEventArgs e)
    {
        preferences.SetDark(!preferences.Dark);
        ApplyTheme();
    }

    private void ApplyTheme()
    {
        bool dark = preferences.Dark;
        SetBrush("Canvas", dark ? 0x152127 : 0xEEF3F4);
        SetBrush("Surface", dark ? 0x1D2C33 : 0xFAFCFC);
        SetBrush("Button", dark ? 0x253841 : 0xF2F7F7);
        SetBrush("Text", dark ? 0xEDF6F7 : 0x16333A);
        SetBrush("Muted", dark ? 0xA9C4C8 : 0x4B666D);
        SetBrush("Border", dark ? 0x39525C : 0xD9E5E6);
        SetBrush("Accent", dark ? 0x66C9BC : 0x28998D);
        ThemeButton.Content = dark ? "라이트 모드" : "다크 모드";
    }

    private void SetBrush(string key, int rgb)
    {
        var brush = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        brush.Freeze();
        Resources[$"Reader.{key}"] = brush;
    }

    protected override void OnClosed(EventArgs e)
    {
        closed = true;
        foreach (var tab in documents.Values)
            ((ReaderPane)tab.Content).Dispose();
        documents.Clear();
        preferences.Flush();
        base.OnClosed(e);
    }
}
