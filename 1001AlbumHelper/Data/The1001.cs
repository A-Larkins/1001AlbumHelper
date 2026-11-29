namespace _1001AlbumHelper;

/// <summary>
/// The one answer to "is this album already on the 1001?", asked everywhere an album can be put
/// forward as a replacement: the add forms, the shortlist, a Playlist 2 pull, and Keep.
/// <para>
/// It used to be asked only when an album reached the replacements list, and by exact name — so
/// Discogs' "Black Holes And Revelations" walked straight past the 1001's "Black Holes &amp;
/// Revelations". Names are compared here the way the sources actually differ: "and"/"&amp;",
/// "(Remastered)", the list's own "(self titled)", and "Neil Young" for "Neil Young &amp; Crazy Horse".
/// </para>
/// </summary>
public static class The1001
{
    /// <summary>One album on the 1001, as far as this check needs to know it.</summary>
    public sealed record Entry(string Number, string Title, string Artist, string Year, string Rating = "")
    {
        private string[]? _artistKey;

        /// <summary>Kept, because a shortlist is checked row by row against the whole list.</summary>
        internal string[] ArtistWords => _artistKey ??= ArtistKey(Artist);
    }

    private static IReadOnlyList<Entry>? _entries;

    /// <summary>
    /// The 1001 as this device last saw it, needing no network: the last live read this session,
    /// else the saved copy of the lists, else the list built into the app.
    /// </summary>
    public static IReadOnlyList<Entry> Entries => _entries ??= LoadOffline();

    /// <summary>Takes a live read of the list, so the check follows edits made in the sheet.</summary>
    public static void Remember(IEnumerable<AlbumEntry> master) => _entries = master.Select(From).ToList();

    public static Entry From(AlbumEntry a) => new(a.Number, a.Title, a.Artist, a.Year, a.Rating);

    private static IReadOnlyList<Entry> LoadOffline()
    {
        if (Operations.LoadListsSnapshot() is { Master.Count: > 0 } saved)
            return saved.Master.Select(From).ToList();
        try
        {
            return MobileData.Load1001()
                .Select(r => new Entry(r.Number, r.Title, r.Artist, r.Year, r.Rating)).ToList();
        }
        catch { return Array.Empty<Entry>(); } // Keep still checks the live sheet before writing
    }

    /// <summary>The 1001's entry for this album, or null when it isn't on there.</summary>
    public static Entry? Find(string title, string artist, string year = "") =>
        Find(Entries, title, artist, year);

    /// <inheritdoc cref="Find(string, string, string)"/>
    public static Entry? Find(IEnumerable<Entry> list, string title, string artist, string year = "")
    {
        var key = ArtistKey(artist);
        return list.FirstOrDefault(e => SameArtist(e, artist, key) && IsSameTitle(e, title, artist, year));
    }

    /// <summary>The other albums the 1001 has by this artist — worth a mention, never a refusal.</summary>
    public static IReadOnlyList<Entry> ByArtist(IEnumerable<Entry> list, string artist)
    {
        var key = ArtistKey(artist);
        return key.Length == 0
            ? Array.Empty<Entry>()
            : list.Where(e => e.ArtistWords.SequenceEqual(key)).ToList();
    }

    /// <summary>
    /// The name a playlist album goes on a list under: without its pressing's brackets or subtitle,
    /// unless those are all that tell it from an album on the 1001. "Grace (Live)" isn't on there,
    /// but shortened to "Grace" it would be.
    /// </summary>
    public static string ListName(IReadOnlyList<Entry>? list, string title, string artist, string year = "")
    {
        string bare = DiscogsApiClient.BareTitle(title);
        return list is not null && Find(list, bare, artist, year) is not null && Find(list, title, artist, year) is null
            ? title.Trim() : bare;
    }

    private const string AlreadyOnLead = "Yo, this is already on there, dummy 😄";

    /// <summary>Whether a row's note is <see cref="AlreadyOn"/>'s, rather than some other feedback.</summary>
    public static bool IsAlreadyOnNote(string note) => note.StartsWith(AlreadyOnLead, StringComparison.Ordinal);

    /// <summary>What to tell someone adding an album that's already on there.</summary>
    public static string AlreadyOn(Entry e) =>
        $"{AlreadyOnLead} — #{e.Number} on the 1001: “{e.Title}” by {e.Artist} ({e.Year}), "
        + $"{(string.IsNullOrWhiteSpace(e.Rating) ? "not yet rated" : $"rated {e.Rating}")}.";

    /// <summary>
    /// What the add forms say about an album just picked: that it's already on the 1001, or which
    /// others by the artist are. Null when there's nothing to mention.
    /// </summary>
    public static string? Remark(string title, string artist, string year = "") =>
        Remark(Entries, title, artist, year);

    /// <inheritdoc cref="Remark(string, string, string)"/>
    public static string? Remark(IReadOnlyList<Entry> list, string title, string artist, string year = "")
    {
        if (Find(list, title, artist, year) is { } same) return AlreadyOn(same);

        var others = ByArtist(list, artist);
        if (others.Count == 0) return null;

        const int Shown = 3;
        string named = string.Join(", ", others.Take(Shown).Select(e => $"#{e.Number} “{e.Title}”"));
        string more = others.Count > Shown ? $" and {others.Count - Shown} more" : "";
        return $"FYI: the 1001 already has {named}{more} by {others[0].Artist}.";
    }

    private static bool IsSameTitle(Entry e, string title, string artist, string year)
    {
        string core = CoreTitle(title);
        if (!SameExactTitle(e.Title, title) && !DiscogsApiClient.SameTitle(CoreTitle(e.Title), core)) return false;

        // Acts name more than one album after themselves (Weezer, Peter Gabriel), and only the year
        // tells those apart once "(self titled)" is set aside.
        bool selfTitled = DiscogsApiClient.SameTitle(core, artist);
        return !(selfTitled && int.TryParse(e.Year, out int a) && int.TryParse(year, out int b) && Math.Abs(a - b) > 1);
    }

    private static bool SameExactTitle(string a, string b)
    {
        string x = NumberedList.Normalize(a);
        // A title that's all symbols normalizes to nothing, and nothing would match any other such title.
        return x.Length > 0
            ? x == NumberedList.Normalize(b)
            : string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The title with edition wording and "(self titled)" taken off, and nothing else: "(Green
    /// Album)", "(Live)" and "- EP" name different records, and refusing one of those would be wrong.
    /// </summary>
    private static string CoreTitle(string title)
    {
        var (bare, tags) = AppleMusicCatalog.SplitEdition(title);
        string words = $" {NumberedList.Normalize(tags)} ";
        if (words.Contains(" live ")) return title;
        bool furniture = words.Contains(" self titled ")
            || AppleMusicCatalog.EditionOf(title) is AlbumEdition.Remaster or AlbumEdition.Deluxe;
        string core = furniture ? bare : title;

        // Apple Music also hangs an edition on a colon: "Kind of Blue: Legacy Edition".
        int colon = core.IndexOf(':');
        if (colon > 2
            && AppleMusicCatalog.EditionOf($"{core[..colon]} ({core[(colon + 1)..]})") is AlbumEdition.Remaster or AlbumEdition.Deluxe
            && !$" {NumberedList.Normalize(core[(colon + 1)..])} ".Contains(" live "))
            return core[..colon].Trim();
        return core;
    }

    /// <summary>
    /// The same act, allowing for one side naming only the front of the billing ("Neil Young" and
    /// "Neil Young &amp; Crazy Horse"). Whole words from the start only — "America" isn't "Midnight in America".
    /// </summary>
    private static bool SameArtist(Entry e, string artist, string[] key)
    {
        var theirs = e.ArtistWords;
        if (theirs.Length == 0 || key.Length == 0)
            return string.Equals(e.Artist.Trim(), artist.Trim(), StringComparison.OrdinalIgnoreCase);
        int n = Math.Min(theirs.Length, key.Length);
        return theirs.Take(n).SequenceEqual(key.Take(n));
    }

    private static string[] ArtistKey(string artist)
    {
        var words = NumberedList.Normalize(artist).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var key = words.Where(w => w is not ("and" or "the")).ToArray();
        return key.Length > 0 ? key : words; // "The The"
    }
}
