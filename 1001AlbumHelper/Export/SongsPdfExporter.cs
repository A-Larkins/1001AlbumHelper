using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace _1001AlbumHelper;

/// <summary>
/// The 1001 Songs as a PDF: every song you've rated, a section per rating — ⭐ first, since those
/// are the point — each in the book's order and under the book's own number, so a song can be
/// found again in the book or the playlist. Songs not heard yet are left out; the header says how
/// far through the list that is. Styled to match the albums' <see cref="PdfExporter"/>.
/// </summary>
public static class SongsPdfExporter
{
    public const string Title = "1001 Songs Larkins Thinks You Must Hear";

    private const string Ink = "#1b1714";
    private const string Muted = "#7a6a5c";
    private const string Rule = "#d9cec3";
    private const string Accent = "#8a6318";

    /// <summary>One rating's songs, in book order.</summary>
    public sealed record Section(string Symbol, string Heading, IReadOnlyList<Song> Songs);

    /// <summary>
    /// Sorts the rated songs into one section per rating, in the order the legend lists them.
    /// Ratings with no songs are left out.
    /// </summary>
    public static IReadOnlyList<Section> Sections(IEnumerable<(Song Song, string Rating)> rated)
    {
        var all = rated.ToList();
        return RatingSession.Choices
            .Select(c => new Section(c.Symbol, c.Label,
                all.Where(r => r.Rating == c.Symbol).Select(r => r.Song).OrderBy(s => s.Number).ToList()))
            .Where(s => s.Songs.Count > 0)
            .ToList();
    }

    /// <summary>Writes the PDF to <paramref name="path"/>.</summary>
    /// <param name="totalSongs">How many songs the whole list holds, for the "n of 1001 heard" line.</param>
    public static void Write(string path, IReadOnlyList<Section> sections, int totalSongs)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        int heard = sections.Sum(s => s.Songs.Count);

        Document.Create(doc =>
        {
            doc.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(1.5f, Unit.Centimetre);
                page.DefaultTextStyle(t => t.FontSize(9.5f).FontColor(Ink));

                page.Header().PaddingBottom(14).Column(col =>
                {
                    col.Item().Text(Title).FontSize(19).Bold().FontColor(Ink);
                    col.Item().PaddingTop(3)
                        .Text($"{heard} of {totalSongs} songs heard · "
                              + string.Join(" · ", sections.Select(s => $"{s.Symbol} {s.Songs.Count}"))
                              + $" · compiled {DateTime.Now:d MMMM yyyy}")
                        .FontSize(9).FontColor(Muted);
                    col.Item().PaddingTop(9).LineHorizontal(1).LineColor(Rule);
                });

                page.Content().Column(col =>
                {
                    foreach (var section in sections)
                    {
                        col.Item().PaddingTop(14).PaddingBottom(2)
                            .Text($"{section.Symbol}  {section.Heading}").FontSize(13).Bold().FontColor(Accent);
                        col.Item().PaddingBottom(8)
                            .Text($"{section.Songs.Count} songs, numbered as in the book")
                            .FontSize(8.5f).FontColor(Muted).Italic();

                        col.Item().Table(table =>
                        {
                            table.ColumnsDefinition(c =>
                            {
                                c.ConstantColumn(30);   // the book's number
                                c.RelativeColumn(3);    // song
                                c.RelativeColumn(2);    // artist
                                c.ConstantColumn(34);   // year
                            });

                            static IContainer Cell(IContainer c) =>
                                c.BorderBottom(0.5f).BorderColor("#efe9e2").PaddingVertical(3);

                            foreach (var song in section.Songs)
                            {
                                table.Cell().Element(Cell).Text($"{song.Number}").FontColor(Muted).FontSize(8.5f);
                                table.Cell().Element(Cell).Text(song.Title).SemiBold();
                                table.Cell().Element(Cell).Text(song.Artist).FontColor("#4a423b");
                                table.Cell().Element(Cell).AlignRight()
                                    .Text(song.Year > 0 ? song.Year.ToString() : "").FontColor(Muted).FontSize(8.5f);
                            }
                        });
                    }
                });

                page.Footer().AlignCenter().Text(t =>
                {
                    t.DefaultTextStyle(s => s.FontSize(8.5f).FontColor(Muted));
                    t.CurrentPageNumber();
                    t.Span(" / ");
                    t.TotalPages();
                });
            });
        }).GeneratePdf(path);
    }
}
