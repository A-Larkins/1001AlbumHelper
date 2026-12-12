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

    [Fact]
    public void A_rating_is_kept_by_song_and_artist_and_survives_a_reopen()
    {
        var path = Path.Combine(Path.GetTempPath(), $"song-ratings-{Guid.NewGuid():N}.json");
        try
        {
            var song = new Song(12, "Strange Fruit", "Billie Holiday", 1939);
            var ratings = SongRatings.Open(path);
            Assert.Equal("", ratings.Get(song));

            ratings.Set(song, RatingSession.Starred);

            // Renumbered and recased: still the same song.
            var moved = new Song(13, "Strange fruit", "Billie Holiday", 1939);
            Assert.Equal(RatingSession.Starred, SongRatings.Open(path).Get(moved));

            ratings.Set(song, "");
            Assert.Equal("", SongRatings.Open(path).Get(song));
        }
        finally { File.Delete(path); }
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
        Directory.CreateDirectory(dir);
        try
        {
            var ratingsPath = Path.Combine(dir, "ratings.json");
            var pdf = Path.Combine(dir, "songs.pdf");

            var none = Operations.ExportSongsPdf(pdf, ratingsPath);
            Assert.Null(none.Path);
            Assert.False(File.Exists(pdf));

            var songs = SongList.Load();
            var ratings = SongRatings.Open(ratingsPath);
            foreach (var s in songs.Take(120)) ratings.Set(s, RatingSession.Choices[s.Number % 4].Symbol);

            var done = Operations.ExportSongsPdf(pdf, ratingsPath);
            Assert.Equal(pdf, done.Path);
            var bytes = File.ReadAllBytes(pdf);
            Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}
