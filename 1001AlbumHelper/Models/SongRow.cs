using System.ComponentModel;

namespace _1001AlbumHelper;

/// <summary>
/// One row of the 1001 Songs page. Change-notifying for the same reason <see cref="ViewRow"/> is:
/// the list virtualizes, so a rating has to live on the row, never on the button showing it.
/// </summary>
public sealed class SongRow : INotifyPropertyChanged
{
    private string _rating;

    public SongRow(SongSheet.Entry entry)
    {
        Entry = entry;
        Song = entry.Song;
        _rating = entry.Rating;
        var song = Song;
        Haystack = $"{song.Number} {NumberedList.Normalize(song.Title)} {NumberedList.Normalize(song.Artist)} {Year}";
    }

    /// <summary>Where the song sits on the spreadsheet — what a rating is written through.</summary>
    public SongSheet.Entry Entry { get; }

    public Song Song { get; }
    public string Number => Song.Number.ToString();
    public string Title => Song.Title;
    public string Artist => Song.Artist;
    public string Year => Song.Year > 0 ? Song.Year.ToString() : "";

    /// <summary>Everything searchable, normalized once.</summary>
    public string Haystack { get; }

    public string Rating
    {
        get => _rating;
        set
        {
            if (_rating == value) return;
            _rating = value;
            foreach (var name in new[] { nameof(Rating), nameof(IsStarred), nameof(IsLiked), nameof(IsDisliked), nameof(IsTrash) })
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }

    public bool IsHeard => _rating.Length > 0;
    public bool IsStarred => _rating == RatingSession.Starred;
    public bool IsLiked => _rating == RatingSession.Liked;
    public bool IsDisliked => _rating == RatingSession.Disliked;
    public bool IsTrash => _rating == RatingSession.Trash;

    public event PropertyChangedEventHandler? PropertyChanged;
}
