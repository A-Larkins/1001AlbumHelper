using _1001AlbumHelper;

namespace _1001AlbumHelper.Tests;

/// <summary>
/// The bookkeeping the favorites backfill decides from. The Apple Music round trip itself can only
/// be exercised on a Mac with the Music app running (that's what <c>favtest</c> is for) — what's
/// worth pinning here is the arithmetic the card and the log report, since a wrong count is the
/// difference between "press to write 412 changes" and "press to write 4".
/// </summary>
public class FavoritesBackfillTests
{
    private static Operations.FavoritesBackfillItem Item(string title, bool favorite) =>
        new(new PlaylistEntry(title, "Artist", "1970"), favorite);

    private static Operations.FavoritesBackfillPlan Plan(params Operations.FavoritesBackfillItem[] items) =>
        new(items, FavoritedInLibrary: 500);

    [Fact]
    public void Counts_what_is_favorited_and_what_is_not()
    {
        var plan = Plan(
            Item("Needs a heart", favorite: true),
            Item("Favorited already", favorite: false),
            Item("Also needs one", favorite: true));

        Assert.Equal(3, plan.Considered);
        Assert.Equal(1, plan.AlreadyFavorited);
        Assert.Equal(2, plan.Work.Count);
    }

    /// <summary>
    /// The work list is what the backfill walks, and what the card counts down. An album that's
    /// already favorited must not be in it — otherwise a run over a list Apple Music already
    /// agrees with would still cost one library search per album.
    /// </summary>
    [Fact]
    public void Work_skips_the_albums_already_favorited()
    {
        var plan = Plan(
            Item("Needs a heart", favorite: true),
            Item("Nothing to do", favorite: false),
            Item("Needs one too", favorite: true));

        Assert.Equal(new[] { "Needs a heart", "Needs one too" }, plan.Work.Select(i => i.Album.Title));
    }

    [Fact]
    public void An_agreeing_list_leaves_no_work_at_all()
    {
        var plan = Plan(Item("A", favorite: false), Item("B", favorite: false));

        Assert.Empty(plan.Work);
        Assert.Equal(2, plan.AlreadyFavorited);
    }

    /// <summary>
    /// The plan has no playlist half any more (it filled “Almost forgot to listen to these today”
    /// with whole albums, 2026-12-11). Pinned through the summary, which is what the card and log show.
    /// </summary>
    [Fact]
    public void The_plan_never_mentions_a_playlist()
    {
        var summary = Plan(Item("A", favorite: true)).Summary;

        Assert.DoesNotContain("playlist", summary, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(AppleMusic.FavoritesPlaylistName, summary);
    }

    /// <summary>A failure carries the reason and nothing else — no half-plan for a caller to act on.</summary>
    [Fact]
    public void A_failed_plan_has_no_work()
    {
        var plan = Operations.FavoritesBackfillPlan.Failed("Google Sheets isn't configured.");

        Assert.Equal("Google Sheets isn't configured.", plan.Error);
        Assert.Equal(0, plan.Considered);
        Assert.Empty(plan.Work);
    }

    /// <summary>
    /// The two lists are matched against Apple Music the loose way, because Apple Music names an
    /// album by whichever edition it stocks. Pinned here because it is what decides whether an
    /// already-favorited album gets counted as needing a heart all over again.
    /// </summary>
    [Fact]
    public void An_album_matches_the_edition_apple_music_stocks()
    {
        var ours = new PlaylistEntry("Tago Mago", "Can", "1971");
        var theirs = new PlaylistEntry("Tago Mago (2011 Remastered)", "Can", "");

        Assert.True(PlaylistStore.SameAlbum(ours, theirs));
    }
}
