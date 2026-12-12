using _1001AlbumHelper;

namespace _1001AlbumHelper.Tests;

/// <summary>
/// The Favorite Songs audit's sorting of starred songs into picked, several, and most-of-an-album.
/// The Music app half is read-only and needs the Mac (<c>favaudit</c>); this pins the grouping.
/// </summary>
public class FavoriteSongsAuditTests
{
    private static int _id;

    private static IEnumerable<FavoriteSong> Songs(string album, string artist, int starred, int trackCount) =>
        Enumerable.Range(1, starred).Select(i =>
            new FavoriteSong($"{album} {i}", album, artist, $"ID{++_id:X8}", trackCount));

    [Theory]
    [InlineData(1, 11, FavoriteSongsAudit.Kind.Picked)]
    [InlineData(3, 3, FavoriteSongsAudit.Kind.Picked)]      // a short record, but only three songs
    [InlineData(11, 11, FavoriteSongsAudit.Kind.WholeAlbum)]
    [InlineData(6, 8, FavoriteSongsAudit.Kind.WholeAlbum)]  // three quarters counts
    [InlineData(5, 8, FavoriteSongsAudit.Kind.Many)]
    [InlineData(9, 15, FavoriteSongsAudit.Kind.Many)]
    [InlineData(5, 0, FavoriteSongsAudit.Kind.Many)]        // no track count: can't call it whole
    public void Sorts_an_album_by_how_much_of_it_is_starred(int starred, int tracks, FavoriteSongsAudit.Kind kind)
    {
        Assert.Equal(kind, FavoriteSongsAudit.Classify(starred, tracks));
    }

    [Fact]
    public void Groups_by_album_and_compares_with_the_playlist()
    {
        var rumours = Songs("Rumours", "Fleetwood Mac", 11, 11).ToList();
        var picked = Songs("Back In the High Life", "Steve Winwood", 1, 8).ToList();
        var favorites = rumours.Concat(picked).ToList();

        // The playlist holds the picked song, two of Rumours, and one track that isn't starred.
        var playlist = new[] { picked[0].PersistentId, rumours[0].PersistentId, rumours[1].PersistentId, "UNSTARRED" };

        var audit = FavoriteSongsAudit.Build(favorites, playlist);

        Assert.Equal(12, audit.Songs);
        Assert.Equal(2, audit.Albums.Count);
        Assert.Equal(4, audit.PlaylistTracks);
        Assert.Equal(3, audit.PlaylistStarred);
        Assert.Equal(9, audit.StarredNotInPlaylist);

        var whole = Assert.Single(audit.Of(FavoriteSongsAudit.Kind.WholeAlbum));
        Assert.Equal("Rumours", whole.Album);
        Assert.Equal(2, whole.InPlaylist);
        Assert.Equal("Back In the High Life", Assert.Single(audit.Of(FavoriteSongsAudit.Kind.Picked)).Album);
    }

    [Fact]
    public void Bulk_albums_come_first_in_the_report()
    {
        var favorites = Songs("Picked", "A", 1, 10).Concat(Songs("Whole", "B", 7, 7)).ToList();
        var audit = FavoriteSongsAudit.Build(favorites, Array.Empty<string>());

        Assert.Equal("Whole", audit.Albums[0].Album);
        Assert.Contains(audit.Report("Almost forgot"), l => l.Contains("7 of 7") && l.Contains("Whole — B"));
    }
}
