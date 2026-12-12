using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace _1001AlbumHelper;

/// <summary>
/// The 1001 Songs: the whole list, searchable, with a rating on every row. No Apple Music — the
/// playlist to listen from already exists. The list and its ratings are the spreadsheet's "1001
/// Songs" tab (<see cref="SongSheet"/>), so this page is a view of it: a rating is written straight
/// to the sheet. Deliberately no keyboard rating, unlike the Rate page: a page that rates on bare
/// keys is one stray keystroke from a wrong rating.
/// </summary>
public partial class SongsPage : UserControl, IPage
{
    private const string Unheard = "unheard";
    private const string DefaultStatus =
        "The whole 1001, from the 2010 book. Some won't be on Apple Music. Ratings are saved to the “1001 Songs” tab of your spreadsheet.";

    private List<SongRow> _all = new();
    private SongSheet? _sheet;
    private string _filter = "";
    private bool _loaded;

    public SongsPage()
    {
        InitializeComponent();
        SearchBox.TextChanged += (_, _) => ApplyFilter();
    }

    public async void OnShown()
    {
        if (_loaded) return;
        _loaded = true;
        await LoadAsync();
    }

    /// <summary>Reads the list and its ratings off the sheet (making the tab, the first time).</summary>
    private async Task LoadAsync()
    {
        ShowMessage("Loading the 1001 Songs from Google Sheets…");
        ReloadButton.IsVisible = false;
        StatusText.Text = DefaultStatus;

        var (sheet, problem) = await Task.Run(Operations.OpenSongSheetAsync);
        if (sheet is null)
        {
            ShowMessage($"Couldn't load the 1001 Songs.\n\n{problem}");
            ReloadButton.IsVisible = true;
            return;
        }

        _sheet = sheet;
        _all = sheet.Entries.Select(e => new SongRow(e)).ToList();
        if (sheet.Seeded) StatusText.Text = $"✓ Made the “{sheet.Tab}” tab on your spreadsheet — ratings save there.";

        UpdateProgress();
        ApplyFilter();
        ScrollToNextUnheard(); // open where you are, like Browse does for the 1001
    }

    private async void OnReload(object? sender, RoutedEventArgs e) => await LoadAsync();

    // ---------- Rating ----------

    /// <summary>
    /// Rates the row with the symbol pressed — or, if that's already its rating, takes it away —
    /// and writes it to the sheet. The row changes at once and goes back if the write fails. It
    /// stays on screen even when the filter no longer covers it (rating a song under "Not heard
    /// yet" shouldn't make it vanish under the pointer); the next filter or search drops it.
    /// </summary>
    private async void OnRate(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string symbol, DataContext: SongRow row } || _sheet is null) return;

        string before = row.Rating;
        string next = before == symbol ? "" : symbol;
        row.Rating = next;
        UpdateProgress();

        try
        {
            await _sheet.SetRatingAsync(row.Entry, next);
        }
        catch (Exception ex)
        {
            if (row.Rating == next) row.Rating = before; // unless a later press has changed it again
            UpdateProgress();
            StatusText.Text = $"⚠ Couldn't save the rating for “{row.Title}” to the sheet — {ex.Message}";
        }
    }

    private void UpdateProgress()
    {
        int heard = _all.Count(r => r.IsHeard);
        ProgressText.Text = $"{heard} / {_all.Count}";
        BreakdownText.Text = string.Join("  ·  ", RatingSession.Choices
            .Select(c => $"{c.Symbol} {_all.Count(r => r.Rating == c.Symbol)}"));
    }

    // ---------- Filtering ----------

    private void OnPickFilter(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: var tag }) return;
        _filter = tag as string ?? "";
        foreach (var b in new[] { AllButton, UnheardButton, StarredButton, LikedButton, DislikedButton, TrashButton })
            b.Classes.Set("on", ReferenceEquals(b, sender));
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        if (_all.Count == 0) return;

        IEnumerable<SongRow> rows = _filter switch
        {
            "" => _all,
            Unheard => _all.Where(r => !r.IsHeard),
            var symbol => _all.Where(r => r.Rating == symbol),
        };

        string query = SearchBox.Text?.Trim() ?? "";
        if (query.Length > 0)
        {
            // Every term must appear somewhere, so "dylan 1965" narrows rather than widens.
            var terms = NumberedList.Normalize(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            rows = rows.Where(r => terms.All(t => r.Haystack.Contains(t, StringComparison.Ordinal)));
        }

        var shown = rows.ToList();
        RowsList.ItemsSource = shown;
        CountText.Text = shown.Count == _all.Count ? $"{_all.Count} songs" : $"{shown.Count} of {_all.Count}";

        MessageText.IsVisible = shown.Count == 0;
        if (shown.Count == 0)
            MessageText.Text = query.Length > 0 ? $"Nothing matches “{query}”."
                : _filter == Unheard ? "You've rated every song. 🎉"
                : "No songs with that rating yet.";
    }

    // ---------- Finding your place ----------

    private void OnNextUnheard(object? sender, RoutedEventArgs e) => ScrollToNextUnheard();

    /// <summary>
    /// Brings the first unrated song in the current view near the top, with a couple of rows above
    /// it for context — the overshoot-then-back trick Browse uses, since ScrollIntoView only scrolls
    /// as far as it must. Posted, because the rows aren't laid out until the list has rendered.
    /// </summary>
    private void ScrollToNextUnheard()
    {
        if (RowsList.ItemsSource is not List<SongRow> rows || rows.Count == 0) return;
        int next = rows.FindIndex(r => !r.IsHeard);
        if (next < 0) return;

        int target = Math.Max(0, next - 2);
        Dispatcher.UIThread.Post(() =>
        {
            if (!ReferenceEquals(RowsList.ItemsSource, rows)) return;
            RowsList.ScrollIntoView(rows.Count - 1);
            RowsList.ScrollIntoView(target);
        }, DispatcherPriority.Background);
    }

    // ---------- Export ----------

    private string? _lastExport;

    /// <summary>Writes the PDF off the UI thread and opens it in a browser tab, like the albums' export.</summary>
    private async void OnExport(object? sender, RoutedEventArgs e)
    {
        ExportButton.IsEnabled = false;
        StatusText.Text = "Exporting…";
        Operations.SongsExport result;
        try { result = await Task.Run(() => Operations.ExportSongsPdfAsync()); }
        finally { ExportButton.IsEnabled = true; }

        if (result.Path is null) { StatusText.Text = result.Message; return; }

        _lastExport = result.Path;
        StatusText.Text = $"✓ Exported {Path.GetFileName(result.Path)}  ·  {DateTime.Now:h:mm tt}";
        LastExportButtons.IsVisible = true;
        await ExportedFile.OpenAsync(result.Path);
    }

    private void OnOpenExport(object? sender, RoutedEventArgs e)
    {
        if (_lastExport is not null) _ = ExportedFile.OpenAsync(_lastExport);
    }

    private void OnRevealExport(object? sender, RoutedEventArgs e)
    {
        if (_lastExport is not null) ExportedFile.Reveal(_lastExport);
    }

    private void ShowMessage(string message)
    {
        MessageText.Text = message;
        MessageText.IsVisible = true;
        RowsList.ItemsSource = null;
        CountText.Text = "";
    }
}
