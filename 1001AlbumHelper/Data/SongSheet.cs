namespace _1001AlbumHelper;

/// <summary>
/// The 1001 Songs as they live on the spreadsheet — a "1001 Songs" tab beside the albums, laid out
/// like them: <c># | Rating | Song | Artist | Year</c> under a header row. The tab is the record:
/// the app reads the list and the ratings from it, and a rating is one write to that song's Rating
/// cell, the way <see cref="RatingSession"/> rates an album. So the app is a view of the sheet, and
/// anything typed into the sheet by hand shows up in the app.
/// <para>
/// The first time, when the tab is missing or empty, it's created and filled from the list built
/// into the app (<see cref="SongList"/>). A tab whose header isn't the one above is left alone and
/// reported, rather than written into the wrong column.
/// </para>
/// </summary>
public sealed class SongSheet
{
    public const string DefaultTab = "1001 Songs";

    /// <summary>The header row, and so the layout every write assumes.</summary>
    public static readonly string[] Header = { "#", "Rating", "Song", "Artist", "Year" };

    /// <summary>One song on the tab, and the 1-indexed sheet row its rating is written to.</summary>
    public sealed record Entry(Song Song, string Rating, int SheetRow);

    private readonly ISheetsClient _client;

    private SongSheet(ISheetsClient client, string tab, IReadOnlyList<Entry> entries, bool seeded)
    {
        _client = client;
        Tab = tab;
        Entries = entries;
        Seeded = seeded;
    }

    public string Tab { get; }
    public IReadOnlyList<Entry> Entries { get; }

    /// <summary>Whether this open created the list on the sheet (the tab was missing or empty).</summary>
    public bool Seeded { get; }

    /// <summary>
    /// Reads the tab, creating and filling it from <paramref name="seed"/> first if it's missing or
    /// empty. Throws <see cref="InvalidOperationException"/> if the tab is there but laid out
    /// differently — nothing is written to it then.
    /// </summary>
    public static async Task<SongSheet> OpenAsync(ISheetsClient client, string tab, IReadOnlyList<Song> seed)
    {
        await client.EnsureTabAsync(tab);
        var rows = await client.ReadTabAsync(tab, "A1:E");

        bool empty = rows.All(r => r.All(string.IsNullOrWhiteSpace));
        if (empty)
        {
            var values = new List<IList<object>> { Header.Cast<object>().ToList() };
            values.AddRange(seed.Select(s => (IList<object>)new List<object>
            {
                s.Number.ToString(), "", s.Title, s.Artist, s.Year > 0 ? s.Year.ToString() : "",
            }));
            await client.WriteRangeAsync(tab, "A1", values);
            return new SongSheet(client, tab,
                seed.Select((s, i) => new Entry(s, "", i + 2)).ToList(), seeded: true);
        }

        if (LayoutProblem(rows[0]) is { } problem)
            throw new InvalidOperationException(problem);

        return new SongSheet(client, tab, Parse(rows), seeded: false);
    }

    /// <summary>Why the header row isn't the expected one, or null if it is.</summary>
    public static string? LayoutProblem(IReadOnlyList<string> headerRow)
    {
        for (int c = 0; c < Header.Length; c++)
        {
            string got = c < headerRow.Count ? headerRow[c].Trim() : "";
            if (!string.Equals(got, Header[c], StringComparison.OrdinalIgnoreCase))
                return $"The \"{DefaultTab}\" tab's column {(char)('A' + c)} is \"{got}\", not \"{Header[c]}\" — "
                       + "fix the header row on the sheet (# | Rating | Song | Artist | Year) and reload.";
        }
        return null;
    }

    /// <summary>The data rows under the header; rows without a song are skipped.</summary>
    public static IReadOnlyList<Entry> Parse(IReadOnlyList<IReadOnlyList<string>> rows)
    {
        string Cell(IReadOnlyList<string> r, int c) => c < r.Count ? r[c].Trim() : "";

        var entries = new List<Entry>();
        for (int i = 1; i < rows.Count; i++)
        {
            var r = rows[i];
            string title = Cell(r, 2);
            if (title.Length == 0) continue;
            int number = int.TryParse(Cell(r, 0), out int n) ? n : entries.Count + 1;
            int year = int.TryParse(Cell(r, 4), out int y) ? y : 0;
            entries.Add(new Entry(new Song(number, title, Cell(r, 3), year), Cell(r, 1), i + 1));
        }
        return entries;
    }

    /// <summary>Writes a rating (or "" to clear it) into that song's Rating cell.</summary>
    public Task SetRatingAsync(Entry entry, string symbol) =>
        _client.UpdateCellAsync(Tab, $"B{entry.SheetRow}", symbol);
}
