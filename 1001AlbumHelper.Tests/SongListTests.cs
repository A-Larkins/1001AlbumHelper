using _1001AlbumHelper;

namespace _1001AlbumHelper.Tests;

/// <summary>The 1001 Songs list baked into the app, and the ratings file kept beside it.</summary>
public class SongListTests
{
    [Fact]
    public void The_built_in_list_loads_in_order()
    {
        var songs = SongList.Load();

        Assert.Equal(992, songs.Count);
        Assert.Equal(Enumerable.Range(1, songs.Count), songs.Select(s => s.Number));
        Assert.All(songs, s => Assert.False(string.IsNullOrWhiteSpace(s.Title) || string.IsNullOrWhiteSpace(s.Artist)));
        Assert.Equal(songs.Count, songs.Select(s => s.Key).Distinct().Count()); // no two songs share a rating
    }

    [Fact]
    public void Parse_skips_the_header_and_blank_lines()
    {
        var songs = SongList.Parse("#\tSong\tArtist\tAlbum\n1\tHey Jude\tThe Beatles\tHey Jude\n\n2\tGo Do\tJónsi\n");

        Assert.Equal(2, songs.Count);
        Assert.Equal(new Song(2, "Go Do", "Jónsi", ""), songs[1]);
    }

    [Fact]
    public void A_rating_is_kept_by_song_and_artist_and_survives_a_reopen()
    {
        var path = Path.Combine(Path.GetTempPath(), $"song-ratings-{Guid.NewGuid():N}.json");
        try
        {
            var song = new Song(12, "Strange Fruit", "Billie Holiday", "");
            var ratings = SongRatings.Open(path);
            Assert.Equal("", ratings.Get(song));

            ratings.Set(song, RatingSession.Starred);

            // Renumbered and recased: still the same song.
            var moved = new Song(13, "Strange fruit", "Billie Holiday", "Some Compilation");
            Assert.Equal(RatingSession.Starred, SongRatings.Open(path).Get(moved));

            ratings.Set(song, "");
            Assert.Equal("", SongRatings.Open(path).Get(song));
        }
        finally { File.Delete(path); }
    }
}
