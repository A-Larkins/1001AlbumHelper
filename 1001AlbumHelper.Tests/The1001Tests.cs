using _1001AlbumHelper;

namespace _1001AlbumHelper.Tests;

/// <summary>Whether an album put forward as a replacement is already on the 1001.</summary>
public class The1001Tests
{
    private static The1001.Entry E(string title, string artist, string year = "2006", string number = "1008") =>
        new(number, title, artist, year);

    [Theory]
    [InlineData("Black Holes & Revelations", "Muse", "Black Holes And Revelations", "Muse")] // the one that got through
    [InlineData("Come Away With Me", "Norah Jones", "Come Away with Me", "Norah Jones")]
    [InlineData("Tago Mago", "Can", "Tago Mago (2011 Remastered)", "Can")]
    [InlineData("Illmatic", "Nas", "Illmatic (Deluxe Edition)", "Nas")]
    [InlineData("Elvis Presley (self titled)", "Elvis Presley", "Elvis Presley", "Elvis Presley")]
    [InlineData("Zuma", "Neil Young", "Zuma", "Neil Young & Crazy Horse")]
    [InlineData("Kind Of Blue", "Miles Davis", "Kind of Blue: Legacy Edition", "Miles Davis")]
    [InlineData("Bookends", "Simon And Garfunkel", "Bookends", "Simon & Garfunkel")]
    public void The_same_album_is_recognized(string title, string artist, string addedTitle, string addedArtist) =>
        Assert.NotNull(The1001.Find(new[] { E(title, artist) }, addedTitle, addedArtist));

    [Theory]
    [InlineData("Black Holes & Revelations", "Muse", "Absolution", "Muse")]
    [InlineData("Tical", "Method Man", "Tical 2000: Judgement Day", "Method Man")]
    [InlineData("Weezer (self titled)", "Weezer", "Weezer (Green Album)", "Weezer")]
    [InlineData("Faith", "George Michael", "Faith", "Faith Evans")]
    [InlineData("The Rising", "Bruce Springsteen", "Rising", "Rainbow")]
    [InlineData("Homecoming", "Midnight in America", "Homecoming", "America")]
    [InlineData("Grace", "Jeff Buckley", "Grace (Live)", "Jeff Buckley")]
    [InlineData("()", "Sigur Rós", "+", "Sigur Rós")]
    public void A_different_album_is_not(string title, string artist, string addedTitle, string addedArtist) =>
        Assert.Null(The1001.Find(new[] { E(title, artist) }, addedTitle, addedArtist));

    [Fact]
    public void Self_titled_albums_are_told_apart_by_year()
    {
        var list = new[] { E("Peter Gabriel (self titled)", "Peter Gabriel", "1977") };
        Assert.NotNull(The1001.Find(list, "Peter Gabriel", "Peter Gabriel", "1977"));
        Assert.Null(The1001.Find(list, "Peter Gabriel", "Peter Gabriel", "1980"));
        Assert.Null(The1001.Find(list, "Peter Gabriel (self titled)", "Peter Gabriel", "1980"));
    }

    [Fact]
    public void Another_album_by_the_artist_is_mentioned_not_refused()
    {
        var list = new[] { E("Black Holes & Revelations", "Muse") };
        Assert.Contains("FYI", The1001.Remark(list, "Absolution", "Muse", "2003"));
        Assert.Contains("already on there", The1001.Remark(list, "Black Holes And Revelations", "Muse", "2006"));
        Assert.Null(The1001.Remark(list, "Zuma", "Neil Young", "1975"));
    }

    [Fact]
    public void An_intake_leaves_the_1001s_own_albums_off_the_shortlist()
    {
        var shortlist = new List<CandidateAlbum>();
        var result = ShortlistIntake.Merge(shortlist, new[]
        {
            new PlaylistEntry("Black Holes And Revelations", "Muse", ""),
            new PlaylistEntry("Absolution", "Muse", ""),
        }, new[] { E("Black Holes & Revelations", "Muse") });

        Assert.Equal("Absolution", Assert.Single(shortlist).Title);
        Assert.Single(result.On1001!);
        Assert.Contains("#1008", result.Summary);
    }

    [Fact]
    public void An_intake_doesnt_shorten_an_album_into_one_on_the_1001()
    {
        var shortlist = new List<CandidateAlbum>();
        ShortlistIntake.Merge(shortlist, new[]
        {
            new PlaylistEntry("Grace (Live)", "Jeff Buckley", ""),
            new PlaylistEntry("Cassini (Remastered)", "Nobody", ""),
        }, new[] { E("Grace", "Jeff Buckley") });

        Assert.Equal(new[] { "Grace (Live)", "Cassini" }, shortlist.Select(a => a.Title));
    }

    [Fact]
    public void An_intake_names_only_a_few_of_the_1001s_albums_and_each_once()
    {
        var titles = new[] { "One", "Two", "Three", "Four", "Four (Remastered)" };
        var result = ShortlistIntake.Merge(new List<CandidateAlbum>(),
            titles.Select(t => new PlaylistEntry(t, "Muse", "")),
            titles.Take(4).Select(t => E(t, "Muse")).ToList());

        Assert.Equal(4, result.On1001!.Count);
        Assert.Contains("1 more", result.Summary);
        Assert.DoesNotContain("Four", result.Summary);
    }

    [Fact]
    public async Task Keep_refuses_it()
    {
        var sheets = Sheets();
        var refused = await Operations.AddReplacementAlbumAsync(
            sheets, "R", "M", "S", "Black Holes And Revelations", "Muse", 2006);
        Assert.Equal(Operations.AddOutcome.AlreadyIn1001, refused.Outcome);
        Assert.Single(sheets.Rows("R")); // the header
    }

    [Fact]
    public async Task Adding_a_replacement_tells_the_screens_to_re_read()
    {
        bool raised = false;
        void Note() => raised = true;
        Operations.ListsChanged += Note;
        try
        {
            var added = await Operations.AddReplacementAlbumAsync(Sheets(), "R", "M", "S", "Absolution", "Muse", 2003);
            Assert.Equal(Operations.AddOutcome.Added, added.Outcome);
            Assert.True(raised);
        }
        finally { Operations.ListsChanged -= Note; }
    }

    [Fact]
    public async Task Discogs_artist_numbers_in_the_sheet_are_not_shown()
    {
        var sheets = new FakeSheets("M", new[]
            {
                new[] { "#", "Rating", "Album", "Artist", "Year", "Genre" },
                new[] { "768", "", "Definitely Maybe", "Oasis (2)", "1994", "" },
            })
            .Add("S", new[]
            {
                new[] { "#", "Album", "Artist", "Year" },
                new[] { "1", "Bad Co", "Bad Company (3)", "1974" },
            });

        Assert.Equal("Oasis", (await RatingSession.LoadAsync(sheets, "M", "S")).AllAlbums.Single().Artist);
        Assert.Equal("Bad Company", (await NumberedList.ReadAsync(sheets, "S")).Rows.Single().Artist);
    }

    private static FakeSheets Sheets() =>
        new FakeSheets("R", new[] { new[] { "#", "Album", "Artist", "Year" } })
            .Add("M", new[]
            {
                new[] { "#", "Rating", "Album", "Artist", "Year", "Genre" },
                new[] { "1008", "", "Black Holes & Revelations", "Muse", "2006", "" },
            })
            .Add("S", new[] { new[] { "#", "Album", "Artist", "Year" } });
}
