using System.Text;

namespace _1001AlbumHelper;

/// <summary>One entry of the 1001 Songs list, in the book's (chronological) order.</summary>
/// <param name="Year">The year the book gives — the song's own, not a reissue's. 0 if unknown.</param>
public sealed record Song(int Number, string Title, string Artist, int Year)
{
    /// <summary>
    /// What a rating is saved under: the song and the artist, not the number, so a list rebuilt
    /// with a song added or taken out doesn't shift every rating below it onto its neighbor.
    /// </summary>
    public string Key => SongList.KeyFor(Title, Artist);
}

/// <summary>
/// The 1001 Songs list: every entry of <em>1001 Songs You Must Hear Before You Die</em> (ed. Robert
/// Dimery, 2010 edition), in the book's order — oldest first — with the book's titles, credits and
/// years, baked into the app as <c>Data/1001-songs.tsv</c>. Taken from the book's text; spellings
/// were checked against the Apple Music playlist "1001 Songs You Must Hear" where it has the song
/// (992 of them). No song depends on Apple Music being able to play it. This copy only seeds the
/// spreadsheet's "1001 Songs" tab the first time; after that the tab is the list (see <see cref="SongSheet"/>).
/// </summary>
public static class SongList
{
    public const string ResourceName = "songs-1001.tsv";

    /// <summary>The whole list, in order.</summary>
    public static IReadOnlyList<Song> Load()
    {
        using var stream = typeof(SongList).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded resource '{ResourceName}' not found.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return Parse(reader.ReadToEnd());
    }

    /// <summary>Reads the tab-separated list: a header, then number, song, artist, year.</summary>
    public static IReadOnlyList<Song> Parse(string tsv)
    {
        var songs = new List<Song>();
        foreach (var raw in tsv.Split('\n'))
        {
            var cells = raw.TrimEnd('\r').Split('\t');
            if (cells.Length < 3 || !int.TryParse(cells[0], out int number)) continue; // header, blanks
            int year = cells.Length > 3 && int.TryParse(cells[3].Trim(), out int y) ? y : 0;
            songs.Add(new Song(number, cells[1].Trim(), cells[2].Trim(), year));
        }
        return songs;
    }

    /// <summary>Song + artist, normalized so a change of case, accents or punctuation keeps its rating.</summary>
    public static string KeyFor(string title, string artist) =>
        $"{NumberedList.Normalize(title)}|{NumberedList.Normalize(artist)}";
}
