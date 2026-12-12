namespace _1001AlbumHelper;

/// <summary>A song starred in Apple Music (Favorite Songs), as the Music app reports it.</summary>
/// <param name="AlbumTrackCount">The album's track count from the song's own tags; 0 if Music doesn't know.</param>
public sealed record FavoriteSong(string Title, string Album, string Artist, string PersistentId, int AlbumTrackCount);

/// <summary>
/// A read-only look at Apple Music's Favorite Songs, to tell songs picked one at a time from whole
/// albums starred in bulk — and to compare it with “Almost forgot to listen to these today”, the
/// playlist kept by hand as the same thing.
/// <para>
/// Grouped by album, because that's where bulk shows: a song picked by hand is one or two from a
/// record, a bulk star is most of it. An album counts as <see cref="Kind.WholeAlbum"/> when at
/// least <see cref="BulkMinimum"/> of its songs are starred and they're at least three quarters of
/// it; four or more short of that is <see cref="Kind.Many"/> (worth a look); anything less is
/// <see cref="Kind.Picked"/>. Nothing here writes anything.
/// </para>
/// </summary>
public sealed class FavoriteSongsAudit
{
    public const int BulkMinimum = 4;

    public enum Kind { Picked, Many, WholeAlbum }

    /// <param name="InPlaylist">How many of these songs are also in the hand-kept playlist.</param>
    public sealed record AlbumGroup(string Album, string Artist, IReadOnlyList<FavoriteSong> Songs,
                                    int TrackCount, int InPlaylist, Kind Kind);

    public IReadOnlyList<AlbumGroup> Albums { get; }
    public int Songs { get; }
    public int PlaylistTracks { get; }
    public int PlaylistStarred { get; }
    public int StarredNotInPlaylist { get; }

    private FavoriteSongsAudit(IReadOnlyList<AlbumGroup> albums, int songs, int playlistTracks,
                               int playlistStarred, int starredNotInPlaylist)
    {
        Albums = albums;
        Songs = songs;
        PlaylistTracks = playlistTracks;
        PlaylistStarred = playlistStarred;
        StarredNotInPlaylist = starredNotInPlaylist;
    }

    public IEnumerable<AlbumGroup> Of(Kind kind) => Albums.Where(a => a.Kind == kind);

    /// <param name="favorites">Every starred song in the library.</param>
    /// <param name="playlistIds">The persistent ids of every track in the hand-kept playlist.</param>
    public static FavoriteSongsAudit Build(IReadOnlyList<FavoriteSong> favorites, IReadOnlyList<string> playlistIds)
    {
        var inPlaylist = new HashSet<string>(playlistIds, StringComparer.OrdinalIgnoreCase);
        var starred = new HashSet<string>(favorites.Select(f => f.PersistentId), StringComparer.OrdinalIgnoreCase);

        var albums = favorites
            .GroupBy(f => (NumberedList.Normalize(f.Album), NumberedList.Normalize(f.Artist)))
            .Select(g =>
            {
                var songs = g.ToList();
                int tracks = songs.Max(s => s.AlbumTrackCount);
                return new AlbumGroup(songs[0].Album, songs[0].Artist, songs, tracks,
                                      songs.Count(s => inPlaylist.Contains(s.PersistentId)),
                                      Classify(songs.Count, tracks));
            })
            .OrderByDescending(a => a.Kind)
            .ThenByDescending(a => a.Songs.Count)
            .ThenBy(a => a.Artist, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new FavoriteSongsAudit(
            albums,
            favorites.Count,
            playlistIds.Count,
            playlistIds.Count(starred.Contains),
            favorites.Count(f => !inPlaylist.Contains(f.PersistentId)));
    }

    /// <summary>How an album's starred songs look: picked, several, or most of the album.</summary>
    public static Kind Classify(int starred, int trackCount) =>
        starred < BulkMinimum ? Kind.Picked
        : trackCount > 0 && starred * 4 >= trackCount * 3 ? Kind.WholeAlbum
        : Kind.Many;

    /// <summary>The report, one line at a time, naming the playlist it compares against.</summary>
    public IEnumerable<string> Report(string playlistName)
    {
        int Count(Kind k) => Of(k).Sum(a => a.Songs.Count);

        yield return $"{Songs} songs are starred in Apple Music (Favorite Songs), from {Albums.Count} albums.";
        yield return $"“{playlistName}” holds {PlaylistTracks} tracks — {PlaylistStarred} of them starred, "
                     + $"{PlaylistTracks - PlaylistStarred} not.";
        yield return $"{StarredNotInPlaylist} starred songs aren't in “{playlistName}”.";
        yield return "";

        var whole = Of(Kind.WholeAlbum).ToList();
        yield return $"Most of the album starred — {whole.Count} albums, {Count(Kind.WholeAlbum)} songs. "
                     + "These look like bulk stars, not picks:";
        foreach (var a in whole) yield return Line(a);
        yield return "";

        var many = Of(Kind.Many).ToList();
        yield return $"{BulkMinimum} or more from one album — {many.Count} albums, {Count(Kind.Many)} songs. Worth a look:";
        foreach (var a in many) yield return Line(a);
        yield return "";

        var picked = Of(Kind.Picked).ToList();
        yield return $"Picked one at a time (1–{BulkMinimum - 1} from an album) — {Count(Kind.Picked)} songs "
                     + $"from {picked.Count} albums. These look like real favorites.";
    }

    private static string Line(AlbumGroup a)
    {
        // More starred than the album has tracks means two copies of it in the library.
        string of = a.TrackCount >= a.Songs.Count ? $"{a.Songs.Count} of {a.TrackCount}" : $"{a.Songs.Count}";
        string playlist = a.InPlaylist == 0 ? "" : $"   ({a.InPlaylist} in the playlist)";
        return $"   {of,-9} {a.Album} — {a.Artist}{playlist}";
    }
}
