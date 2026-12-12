using _1001AlbumHelper;

namespace _1001AlbumHelper.Tests;

/// <summary>The 1001 Songs list baked into the app, and the ratings file kept beside it.</summary>
public class SongListTests
{
    [Fact]
    public void The_built_in_list_loads_in_order()
    {
        var songs = SongList.Load();

        Assert.Equal(1001, songs.Count);
        Assert.True(songs.Zip(songs.Skip(1)).All(p => p.First.Year <= p.Second.Year), "the book runs oldest first");
        Assert.All(songs, s => Assert.InRange(s.Year, 1900, 2010));
        Assert.Equal(Enumerable.Range(1, songs.Count), songs.Select(s => s.Number));
        Assert.All(songs, s => Assert.False(string.IsNullOrWhiteSpace(s.Title) || string.IsNullOrWhiteSpace(s.Artist)));
        Assert.Equal(songs.Count, songs.Select(s => s.Key).Distinct().Count()); // no two songs share a rating
    }

    [Fact]
    public void Parse_skips_the_header_and_blank_lines()
    {
        var songs = SongList.Parse("#\tSong\tArtist\tYear\n1\tHey Jude\tThe Beatles\t1968\n\n2\tGo Do\tJónsi\n");

        Assert.Equal(2, songs.Count);
        Assert.Equal(new Song(2, "Go Do", "Jónsi", 0), songs[1]);
    }
}

/// <summary>
/// The "1001 Songs" tab: made and filled the first time, read back after that, and rated one cell
/// at a time. Against <see cref="FakeSheets"/> — never the real spreadsheet.
/// </summary>
public class SongSheetTests
{
    private const string Tab = SongSheet.DefaultTab;

    private static readonly Song[] Seed =
    {
        new(1, "'O Sole Mio", "Enrico Caruso", 1916),
        new(2, "St. Louis Blues", "Bessie Smith", 1925),
        new(3, "Strange Fruit", "Billie Holiday", 1939),
    };

    private static FakeSheets Empty() => new("1001 albums", new List<string[]>());

    [Fact]
    public async Task The_first_open_makes_the_tab_and_fills_it()
    {
        var sheets = Empty();

        var sheet = await SongSheet.OpenAsync(sheets, Tab, Seed);

        Assert.True(sheet.Seeded);
        Assert.True(sheets.HasTab(Tab));
        Assert.Equal(new[] { "#", "Rating", "Song", "Artist", "Year" }, sheets.Rows(Tab)[0]);
        Assert.Equal(new[] { "3", "", "Strange Fruit", "Billie Holiday", "1939" }, sheets.Rows(Tab)[3]);
        Assert.Equal(new[] { 2, 3, 4 }, sheet.Entries.Select(e => e.SheetRow));
    }

    [Fact]
    public async Task A_rating_goes_in_the_songs_rating_cell_and_reads_back()
    {
        var sheets = Empty();
        var first = await SongSheet.OpenAsync(sheets, Tab, Seed);

        await first.SetRatingAsync(first.Entries[2], RatingSession.Starred);
        Assert.Equal(RatingSession.Starred, sheets.Cell(Tab, "B4"));

        // The second open reads the sheet instead of seeding it again — the seed is ignored.
        var again = await SongSheet.OpenAsync(sheets, Tab, Array.Empty<Song>());
        Assert.False(again.Seeded);
        Assert.Equal(RatingSession.Starred, again.Entries.Single(e => e.Song.Title == "Strange Fruit").Rating);

        await again.SetRatingAsync(again.Entries[2], "");
        Assert.Equal("", sheets.Cell(Tab, "B4"));
    }

    /// <summary>Edits made on the sheet by hand show up — the tab is the list, not the built-in copy.</summary>
    [Fact]
    public async Task Rows_typed_on_the_sheet_are_read()
    {
        var sheets = Empty().Add(Tab, new List<string[]>
        {
            new[] { "#", "Rating", "Song", "Artist", "Year" },
            new[] { "1", "👍", "Happy", "Pharrell Williams", "2013" },
            new[] { "", "", "", "", "" },
            new[] { "2", "", "Shake It Off", "Taylor Swift" },
        });

        var sheet = await SongSheet.OpenAsync(sheets, Tab, Seed);

        Assert.Equal(new[] { "Happy", "Shake It Off" }, sheet.Entries.Select(e => e.Song.Title));
        Assert.Equal(RatingSession.Liked, sheet.Entries[0].Rating);
        Assert.Equal(4, sheet.Entries[1].SheetRow); // the blank row 3 is skipped, not renumbered
        Assert.Equal(0, sheet.Entries[1].Song.Year);
    }

    [Fact]
    public async Task A_tab_laid_out_differently_is_refused_and_left_alone()
    {
        var sheets = Empty().Add(Tab, new List<string[]>
        {
            new[] { "#", "Song", "Artist", "Rating" },
            new[] { "1", "Happy", "Pharrell Williams", "" },
        });

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => SongSheet.OpenAsync(sheets, Tab, Seed));
        Assert.Contains("column B", ex.Message);
        Assert.Equal("Happy", sheets.Cell(Tab, "B2"));
    }
}

/// <summary>The 1001 Songs PDF: grouped by rating, ⭐ first, book order, and it renders.</summary>
public class SongsExportTests
{
    private static readonly Song A = new(5, "Song A", "Artist A", 0);
    private static readonly Song B = new(2, "Song B", "Artist B", 0);
    private static readonly Song C = new(9, "Song C", "Artist C", 0);

    [Fact]
    public void A_section_per_rating_starred_first_in_book_order_unheard_left_out()
    {
        var sections = SongsPdfExporter.Sections(new[]
        {
            (A, RatingSession.Starred), (B, RatingSession.Starred), (C, RatingSession.Trash),
            (new Song(1, "Unheard", "X", 0), ""),
        });

        Assert.Equal(new[] { RatingSession.Starred, RatingSession.Trash }, sections.Select(s => s.Symbol));
        Assert.Equal(new[] { 2, 5 }, sections[0].Songs.Select(s => s.Number));
    }

    [Fact]
    public void Renders_a_pdf_and_refuses_when_nothing_is_rated()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"songs-export-{Guid.NewGuid():N}");
        try
        {
            var pdf = Path.Combine(dir, "songs.pdf");
            var songs = SongList.Load();

            var none = Operations.WriteSongsPdf(songs.Select((s, i) => new SongSheet.Entry(s, "", i + 2)).ToList(), pdf);
            Assert.Null(none.Path);
            Assert.False(File.Exists(pdf));

            var rated = songs.Select((s, i) => new SongSheet.Entry(
                s, i < 120 ? RatingSession.Choices[s.Number % 4].Symbol : "", i + 2)).ToList();
            var done = Operations.WriteSongsPdf(rated, pdf);

            Assert.Equal(pdf, done.Path);
            var bytes = File.ReadAllBytes(pdf);
            Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}
