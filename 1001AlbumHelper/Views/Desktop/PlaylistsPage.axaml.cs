using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace _1001AlbumHelper;

/// <summary>
/// One album a push couldn't add, as listed under the playlist. Top-level so the failure row
/// template can bind to it.
/// </summary>
/// <param name="OpenUrl">Its page in the Music app, when adding it there by hand would fix it.</param>
public sealed record PushFailure(string Text, string? OpenUrl)
{
    public bool CanOpen => OpenUrl is not null;
}

/// <summary>
/// The Mac's view of the two working playlists — the desktop counterpart of the phone's Playlist
/// tabs, and the same model: this list is the clean one the user fully controls, while the Music
/// app playlist it maps to by name is an add-only listening queue.
///
/// <para>
/// "Get from Apple Music" brings the working list in line with whatever the Music app playlist
/// currently holds, keeping albums queued here that haven't been sent yet; "Send new to Apple Music" sends the albums not yet there the other way, naming any album that
/// couldn't be added and why. Albums already in the playlist aren't sent again, which used to
/// leave a second copy of each one in it. The two are deliberately not symmetrical — pulling is a full sync because Apple Music is
/// where the listening happens, while pushing can only add (see PROJECT.md §5). Both need
/// <see cref="AppleMusic.Writer"/>, which only macOS supplies (see MusicAppPlaylistWriter) — on
/// Windows/Linux the two buttons stay disabled and the rest of the window still works.
/// </para>
/// </summary>
public partial class PlaylistsPage : UserControl, IPage
{
    /// <summary>The Music app playlist each working list maps to, by name.</summary>
    private static readonly Dictionary<int, string> AppleMusicNames = new()
    {
        [1] = "PLAYLIST1",
        [2] = "PLAYLIST2",
    };

    /// <summary>
    /// True while Playlist 2 — the recommendations queue — is the one on screen. A styled property
    /// rather than a field because the row template binds to it to decide whether to offer
    /// "＋ Shortlist": Playlist 1 holds the 1001 itself, which is what the shortlist replaces.
    /// </summary>
    public static readonly StyledProperty<bool> IsRecommendationsProperty =
        AvaloniaProperty.Register<PlaylistsPage, bool>(nameof(IsRecommendations));

    public bool IsRecommendations
    {
        get => GetValue(IsRecommendationsProperty);
        private set => SetValue(IsRecommendationsProperty, value);
    }

    private int _current = 1;
    private PlaylistStore? _store;
    private bool _busy;

    public PlaylistsPage()
    {
        InitializeComponent();
    }

    private bool _loaded;

    /// <summary>Opens on Playlist 1 the first time; after that re-reads whichever is showing,
    /// so albums queued from Browse or the shortlist meanwhile are there.</summary>
    public void OnShown()
    {
        if (!_loaded) { _loaded = true; Show(1); return; }
        if (!_busy) Refresh();
    }

    private string AppleMusicName => AppleMusicNames[_current];

    // ---------- Which playlist ----------

    private void OnPickPlaylist1(object? sender, RoutedEventArgs e) => Show(1);
    private void OnPickPlaylist2(object? sender, RoutedEventArgs e) => Show(2);

    private void Show(int id)
    {
        if (_busy) return; // don't swap the list out from under a push that's still running

        _current = id;
        IsRecommendations = id == 2;
        Playlist1Button.Classes.Set("on", id == 1);
        Playlist2Button.Classes.Set("on", id == 2);
        FailuresList.IsVisible = false;
        StatusText.Text = "";
        Refresh();
    }

    /// <summary>Re-shows the working list, so albums queued elsewhere in the app show up.</summary>
    private void Refresh()
    {
        _store = PlaylistStore.Shared(_current);

        var active = _store.Active;
        RowsList.ItemsSource = active;
        EmptyText.IsVisible = active.Count == 0;
        CountText.Text = active.Count == 1 ? "1 album" : $"{active.Count} albums";

        var toRemove = _store.ToRemove;
        ToRemoveSection.IsVisible = toRemove.Count > 0;
        ToRemoveHeader.Text = $"Still in your Apple Music playlist ({toRemove.Count})";
        ToRemoveRows.ItemsSource = toRemove;

        UpdateButtons();
    }

    private void UpdateButtons()
    {
        bool available = AppleMusic.IsAvailable;
        ImportButton.IsEnabled = !_busy && available;
        PushButton.IsEnabled = !_busy && available && (_store?.Active.Any(a => !a.InAppleMusic) ?? false);
        Playlist1Button.IsEnabled = !_busy;
        Playlist2Button.IsEnabled = !_busy;

        if (!available)
        {
            ToolTip.SetTip(ImportButton, "The Music app isn't available on this platform.");
            ToolTip.SetTip(PushButton, "The Music app isn't available on this platform.");
        }
    }

    // ---------- Editing the working list ----------

    /// <summary>
    /// Takes an album off the working list — and, on the Mac, out of the Music playlist too (the
    /// playlist only; the library keeps it). Where Music can't remove it, it goes on the
    /// "delete these" checklist as before. The shortlist is left alone: taking a recommendation out
    /// of the listening queue isn't necessarily a verdict on it.
    /// </summary>
    private void OnRemove(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: PlaylistEntry entry }) _ = RemoveAsync(entry, dropFromShortlist: false);
    }

    /// <summary>
    /// Playlist 2 only: removes the album as <see cref="OnRemove"/> does, and also turns the
    /// recommendation down — the shortlist marks it dropped (see
    /// <see cref="Operations.DropFromShortlistAsync"/>) so it isn't offered again.
    /// </summary>
    private void OnRemoveAndDrop(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: PlaylistEntry entry } && _current == 2)
            _ = RemoveAsync(entry, dropFromShortlist: true);
    }

    private async Task RemoveAsync(PlaylistEntry entry, bool dropFromShortlist)
    {
        if (_store is null || _busy) return;

        SetBusy(true, $"Removing {entry.Title}…");
        var notes = new List<string>();
        try
        {
            if (entry.InAppleMusic && AppleMusic.CanRemove)
            {
                var result = await AppleMusic.Writer!.RemoveAlbumAsync(AppleMusicName, entry);
                if (result.Ok) _store.ConfirmRemoved(entry);
                else { _store.RequestRemoval(entry); notes.Add($"⚠ {result.Message} It's on the list below to delete by hand."); }
                if (result.Ok) notes.Add(result.Message);
            }
            else
            {
                // Not in Music yet, or Music can't remove it here — the checklist covers the latter.
                _store.RequestRemoval(entry);
                notes.Add(entry.InAppleMusic ? $"{entry.Title} needs deleting in Apple Music by hand (below)." : $"Removed {entry.Title}.");
            }

            if (dropFromShortlist) notes.Add(await Operations.DropFromShortlistAsync(entry));
        }
        catch (Exception ex) { notes.Add($"Couldn't remove {entry.Title} — {ex.Message}"); }
        finally
        {
            SetBusy(false, string.Join(" ", notes));
            Refresh();
        }
    }

    /// <summary>
    /// Clears an album off the "delete these" checklist. On the Mac it does the deleting first,
    /// taking the album out of the Music playlist — and one already deleted by hand simply isn't
    /// found, which counts as done.
    /// </summary>
    private async void OnConfirmRemoved(object? sender, RoutedEventArgs e)
    {
        if (_store is null || _busy || sender is not Button { DataContext: PlaylistEntry entry }) return;

        if (AppleMusic.CanRemove)
        {
            SetBusy(true, $"Removing {entry.Title} from {AppleMusicName}…");
            var result = await AppleMusic.Writer!.RemoveAlbumAsync(AppleMusicName, entry);
            SetBusy(false, result.Ok ? result.Message : $"⚠ {result.Message}");
            if (!result.Ok) return;
        }
        _store.ConfirmRemoved(entry);
        Refresh();
    }

    /// <summary>
    /// Puts one album from Playlist 2 straight on to the potentials shortlist — the same route a
    /// pull-down takes (see <see cref="ShortlistIntake"/>), for the one album rather than the whole
    /// queue, so noting down what you're listening to doesn't mean a trip back to Browse.
    /// <para>
    /// The button keeps no per-row state: the list virtualizes, so a label set on it would follow
    /// its container on to another album. The status line says what happened instead, and a second
    /// press is harmless — the intake compares against the shortlist itself, so an album already on
    /// it (or already ruled out) is left exactly as it is.
    /// </para>
    /// </summary>
    private async void OnAddToShortlist(object? sender, RoutedEventArgs e)
    {
        if (_busy || sender is not Button { DataContext: PlaylistEntry entry }) return;

        SetBusy(true, $"Adding {entry.Title} to the shortlist…");
        try
        {
            var intake = await ShortlistIntake.AbsorbAsync(
                new[] { entry }, cacheLocally: true, progress: Note);

            Note(intake.Problem is not null ? $"⚠ {intake.Problem}"
                 : intake.On1001 is { Count: > 0 } ? $"Not added. {intake.Summary}"
                 : intake.Added.Count > 0 ? $"✓ {entry.Title} is on the shortlist. {intake.Summary}".TrimEnd()
                 : $"{entry.Title} was already on the shortlist. {intake.Summary}".TrimEnd());
        }
        catch (Exception ex) { Note($"Couldn't add {entry.Title} to the shortlist — {ex.Message}"); }
        finally { SetBusy(false); }
    }

    /// <summary>
    /// The decided version of the button above, and the same thing the shortlist window's "Keep"
    /// does: on to the replacements list proper — slotted into its year block and renumbered — and
    /// marked kept on the shortlist. See
    /// <see cref="Operations.KeepFromPlaylistAsync(PlaylistEntry, Action{string})"/>.
    /// </summary>
    private async void OnKeep(object? sender, RoutedEventArgs e)
    {
        if (_busy || sender is not Button { DataContext: PlaylistEntry entry }) return;

        SetBusy(true, $"Keeping {entry.Title}…");
        try
        {
            var result = await Operations.KeepFromPlaylistAsync(entry, progress: Note);
            Note(result.Message);
        }
        catch (Exception ex) { Note($"Couldn't keep {entry.Title} — {ex.Message}"); }
        finally { SetBusy(false); }
    }

    // ---------- Apple Music ----------

    /// <summary>
    /// Pulls the working list down from the Music app, which becomes the source of truth — the
    /// list ends up holding what that playlist holds, plus anything queued here and not sent yet.
    /// See <see cref="PlaylistStore.SyncFromAppleMusic"/>.
    /// <para>
    /// On Playlist 2 the pull does one thing more: albums it finds there for the first time were
    /// queued in the Music app by hand, which is exactly what a potential replacement is, so they
    /// go on to the shortlist as well (see <see cref="ShortlistIntake"/>).
    /// </para>
    /// </summary>
    private async void OnImportFromAppleMusic(object? sender, RoutedEventArgs e)
    {
        if (_store is null || _busy) return;
        if (!AppleMusic.IsAvailable) { Note("The Music app isn't available on this platform."); return; }

        bool isRecommendations = _current == 2;
        SetBusy(true, $"Reading “{AppleMusicName}” from the Music app…");
        try
        {
            var albums = await AppleMusic.Writer!.ReadAlbumsAsync(AppleMusicName);
            var sync = _store.SyncFromAppleMusic(albums);
            string note = albums.Count == 0
                ? $"“{AppleMusicName}” is empty, or the Music app has no playlist by that name."
                  + (sync.KeptUnsent > 0 ? $" Kept {sync.KeptUnsent} not sent yet." : "")
                : Summarize(sync, albums.Count);

            // Music reports no years, so anything new arrives blank — fill those before moving on.
            Refresh();
            await FillMissingYearsAsync(line => Note($"{note} {line}"));

            if (isRecommendations && albums.Count > 0)
            {
                // The pulled list is already on disk, so show it before the shortlist round trip —
                // that one talks to Google Sheets and can take a moment.
                Refresh();
                Note($"{note} Checking the shortlist…");

                // The whole playlist, not just what the pull found new: see ShortlistIntake. The
                // Discogs year lookups take a second each, so they report their way down the list.
                var intake = await ShortlistIntake.AbsorbAsync(
                    albums, cacheLocally: true, progress: line => Note($"{note} {line}"));
                note = $"{note} {intake.Summary}".TrimEnd();
            }

            Note(note);
        }
        catch (Exception ex)
        {
            Note($"Couldn't read “{AppleMusicName}” — {ex.Message}");
        }
        finally
        {
            SetBusy(false);
            Refresh();
        }
    }

    /// <summary>
    /// Gives albums with no year one: from the lists first — the 1001, Must Hear and Replacements,
    /// which is where a Playlist 1 album nearly always comes from and whose year is the one the rest
    /// of the app shows — then from Discogs, which dates an album by its first release rather than
    /// a remaster, for anything the lists don't hold. Whatever neither knows stays blank.
    /// </summary>
    private async Task FillMissingYearsAsync(Action<string> progress)
    {
        if (_store is null || _store.Entries.All(e => !string.IsNullOrWhiteSpace(e.Year))) return;

        progress("Looking up years…");
        var known = new List<PlaylistEntry>();
        try
        {
            var lists = await Task.Run(Operations.LoadAllListsAsync);
            if (lists.Error is null)
            {
                known.AddRange(lists.Master.Select(a => new PlaylistEntry(a.Title, a.Artist, a.Year)));
                known.AddRange(lists.MustHear.Concat(lists.Replacements).Select(r => new PlaylistEntry(r.Title, r.Artist, r.Year)));
            }
        }
        catch { /* Discogs below still gets its turn */ }

        _store.FillMissingYears(e =>
            known.FirstOrDefault(k => !string.IsNullOrWhiteSpace(k.Year) && PlaylistStore.SameAlbum(k, e))?.Year);

        var discogs = DiscogsApiClient.TryCreate();
        var still = _store.Entries.Where(e => string.IsNullOrWhiteSpace(e.Year)).ToList();
        if (discogs is null || still.Count == 0) return;

        var found = new Dictionary<PlaylistEntry, string>();
        for (int i = 0; i < still.Count; i++)
        {
            if (i > 0) await Task.Delay(1100); // Discogs allows about a request a second
            progress($"Looking up years on Discogs… {i + 1}/{still.Count}");
            try
            {
                var year = (await discogs.FindAlbumAsync(DiscogsApiClient.BareTitle(still[i].Title), still[i].Artist))?.Year;
                if (!string.IsNullOrWhiteSpace(year)) found[still[i]] = year;
            }
            catch { /* one album Discogs can't answer for doesn't stop the rest */ }
        }
        _store.FillMissingYears(e => found.TryGetValue(e, out var y) ? y : null);
    }

    /// <summary>
    /// Adds the albums on the working list that aren't in the Music app playlist yet, one at a time,
    /// listing the ones that failed and why rather than reporting a bare count.
    /// </summary>
    private async void OnPushToAppleMusic(object? sender, RoutedEventArgs e)
    {
        if (_store is null || _busy) return;
        if (!AppleMusic.IsAvailable) { Note("The Music app isn't available on this platform."); return; }

        var albums = _store.Active.Where(a => !a.InAppleMusic).ToList();
        if (albums.Count == 0) { Note("Everything here is already in Apple Music."); return; }

        SetBusy(true, "");
        int added = 0;
        var failures = new List<PushFailure>();

        foreach (var album in albums)
        {
            Note($"Adding {album.Title}… ({added + failures.Count + 1}/{albums.Count})");
            var result = await AppleMusic.Writer!.AddAlbumAsync(AppleMusicName, album);
            if (result.Ok) { _store.MarkInAppleMusic(album); added++; }
            else failures.Add(new PushFailure($"{album.Title} — {album.Artist}: {result.Message}", result.OpenUrl));
        }

        Note($"Sent {added} to “{AppleMusicName}”"
             + (failures.Count > 0 ? $", {failures.Count} couldn't be added (below)." : "."));
        FailuresList.ItemsSource = failures;
        FailuresList.IsVisible = failures.Count > 0;

        SetBusy(false);
        Refresh();
    }

    /// <summary>
    /// Opens a failed album's page in the Music app, where ＋ adds it to the library — the one step
    /// AppleScript can't take. The row stays put: the next push is what confirms it worked.
    /// </summary>
    private async void OnOpenInMusic(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: PushFailure { OpenUrl: { } url } }) return;
        if (TopLevel.GetTopLevel(this) is not { } top || !await top.Launcher.LaunchUriAsync(new Uri(url)))
            Note("Couldn't open the Music app.");
    }

    // ---------- Chrome ----------

    private void OnReload(object? sender, RoutedEventArgs e)
    {
        if (_busy) return;
        Refresh();
    }

    /// <summary>Spells out what the pull actually changed, rather than just saying it finished.</summary>
    private static string Summarize(PlaylistSyncResult sync, int inAppleMusic)
    {
        var parts = new List<string>();
        if (sync.Added > 0) parts.Add($"{sync.Added} new");
        if (sync.Removed > 0) parts.Add($"{sync.Removed} gone from the Music app, dropped");
        if (sync.ClearedFromChecklist > 0) parts.Add($"{sync.ClearedFromChecklist} ticked off the checklist");
        if (sync.KeptUnsent > 0) parts.Add($"{sync.KeptUnsent} not sent yet, kept");

        string what = parts.Count > 0 ? string.Join(", ", parts) : "no changes";
        return $"Pulled {inAppleMusic} album{(inAppleMusic == 1 ? "" : "s")} — {what}.";
    }

    private void Note(string message) => StatusText.Text = message;

    private void SetBusy(bool busy, string? message = null)
    {
        _busy = busy;
        if (busy) FailuresList.IsVisible = false; // clear failures left over from a previous push
        if (message is not null) Note(message);
        UpdateButtons();
    }
}
