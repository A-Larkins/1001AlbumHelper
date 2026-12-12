using Google.Apis.Auth.OAuth2;
using Google.Apis.Services;
using Google.Apis.Sheets.v4;
using Google.Apis.Sheets.v4.Data;

namespace _1001AlbumHelper;

/// <summary>
/// Reads and writes the album lists in the Google Sheet. Authenticates as the app's service
/// account — the same one the shortlist has always used — so there's no browser sign-in and no
/// cached token to go stale. (It used to sign in with OAuth as the user, which needed a browser the
/// first time and a refresh token that a Google project in "testing" expires after a week.)
/// </summary>
public sealed class GoogleSheetsWriter : ISheetsClient
{
    private readonly SheetsService _service;
    private readonly string _spreadsheetId;

    private GoogleSheetsWriter(SheetsService service, string spreadsheetId)
    {
        _service = service;
        _spreadsheetId = spreadsheetId;
    }

    /// <param name="serviceAccountKeyJson">The service account's JSON key. The account needs edit
    /// access to the spreadsheet — it already has it, since it writes the Potentials tab.</param>
    public static GoogleSheetsWriter CreateWithServiceAccount(string spreadsheetId, string serviceAccountKeyJson)
    {
        var credential = CredentialFactory.FromJson<ServiceAccountCredential>(serviceAccountKeyJson)
            .ToGoogleCredential()
            .CreateScoped(SheetsService.Scope.Spreadsheets);

        var service = new SheetsService(new BaseClientService.Initializer
        {
            HttpClientInitializer = credential,
            ApplicationName = "1001 Albums Helper",
        });

        return new GoogleSheetsWriter(service, spreadsheetId);
    }

    /// <summary>Returns the titles of every tab in the spreadsheet (read-only).</summary>
    public async Task<IReadOnlyList<string>> GetTabTitlesAsync()
    {
        var spreadsheet = await _service.Spreadsheets.Get(_spreadsheetId).ExecuteAsync();
        return spreadsheet.Sheets.Select(s => s.Properties.Title).ToList();
    }

    /// <summary>Replaces the entire contents of <paramref name="tabName"/> with <paramref name="rows"/>.</summary>
    public async Task WriteTabAsync(string tabName, IList<IList<object>> rows)
    {
        int sheetId = await EnsureTabExistsAsync(tabName);
        string range = QuoteTab(tabName); // A1 notation must quote names with spaces / '*' etc.

        // Clear every value currently in the tab.
        await _service.Spreadsheets.Values
            .Clear(new ClearValuesRequest(), _spreadsheetId, range)
            .ExecuteAsync();

        // Reset ALL cell formatting on the tab to a clean default (10pt font, no borders,
        // default alignment/background). "userEnteredFormat" in the field mask replaces the
        // whole format, so leftover formatting (a big-font row, stray borders, etc.) can't
        // make any row look different. A second request keeps the header row bold.
        var normalize = new BatchUpdateSpreadsheetRequest
        {
            Requests = new List<Request>
            {
                new Request
                {
                    RepeatCell = new RepeatCellRequest
                    {
                        Range = new GridRange { SheetId = sheetId },
                        Cell = new CellData
                        {
                            UserEnteredFormat = new CellFormat { TextFormat = new TextFormat { FontSize = 10 } }
                        },
                        Fields = "userEnteredFormat"
                    }
                },
                new Request
                {
                    RepeatCell = new RepeatCellRequest
                    {
                        Range = new GridRange { SheetId = sheetId, StartRowIndex = 0, EndRowIndex = 1 },
                        Cell = new CellData
                        {
                            UserEnteredFormat = new CellFormat { TextFormat = new TextFormat { Bold = true } }
                        },
                        Fields = "userEnteredFormat.textFormat.bold"
                    }
                }
            }
        };
        await _service.Spreadsheets.BatchUpdate(normalize, _spreadsheetId).ExecuteAsync();

        // Write the new values from A1. RAW — like every other writer here — so Google Sheets stores
        // each value literally instead of guessing its type: otherwise a year fragment like "1969-05"
        // is turned into a real date, and a title/artist starting with "="/"+"/"-" (e.g. the band
        // "+44") is parsed as a formula. That auto-parsing was corrupting the Must Hear list's dates
        // and styling on every rewrite.
        var update = _service.Spreadsheets.Values.Update(
            new ValueRange { Values = rows }, _spreadsheetId, $"{range}!A1");
        update.ValueInputOption =
            SpreadsheetsResource.ValuesResource.UpdateRequest.ValueInputOptionEnum.RAW;
        await update.ExecuteAsync();
    }

    /// <summary>
    /// Reads a tab's cells as raw strings. Short rows are returned as-is, so callers must
    /// index defensively. Read-only — nothing is created or modified.
    /// </summary>
    public async Task<IReadOnlyList<IReadOnlyList<string>>> ReadTabAsync(string tabName, string a1Range)
    {
        var request = _service.Spreadsheets.Values.Get(_spreadsheetId, $"{QuoteTab(tabName)}!{a1Range}");
        // Keep trailing empty cells so column positions stay meaningful.
        request.ValueRenderOption = SpreadsheetsResource.ValuesResource.GetRequest.ValueRenderOptionEnum.FORMATTEDVALUE;
        var response = await request.ExecuteAsync();

        var result = new List<IReadOnlyList<string>>();
        foreach (var row in response.Values ?? new List<IList<object>>())
            result.Add(row.Select(c => c?.ToString() ?? "").ToList());
        return result;
    }

    /// <summary>
    /// Writes a single cell, leaving every other cell — and all formatting — untouched.
    /// This is the only safe way to touch the master album list, which
    /// <see cref="WriteTabAsync"/> would otherwise clear and reformat wholesale.
    /// </summary>
    public async Task UpdateCellAsync(string tabName, string cellA1, string value)
    {
        var update = _service.Spreadsheets.Values.Update(
            new ValueRange { Values = new List<IList<object>> { new List<object> { value } } },
            _spreadsheetId,
            $"{QuoteTab(tabName)}!{cellA1}");
        // RAW so an emoji or a leading "+"/"=" is stored literally rather than parsed as a formula.
        update.ValueInputOption =
            SpreadsheetsResource.ValuesResource.UpdateRequest.ValueInputOptionEnum.RAW;
        await update.ExecuteAsync();
    }

    /// <summary>Looks up a tab's numeric id, throwing if it doesn't exist (never creates it).</summary>
    public async Task<int> GetSheetIdAsync(string tabName)
    {
        var spreadsheet = await _service.Spreadsheets.Get(_spreadsheetId).ExecuteAsync();
        var sheet = spreadsheet.Sheets.FirstOrDefault(
            s => string.Equals(s.Properties.Title, tabName, StringComparison.Ordinal));
        if (sheet is null)
            throw new InvalidOperationException($"Tab \"{tabName}\" doesn't exist in this spreadsheet.");
        return sheet.Properties.SheetId ?? 0;
    }

    /// <summary>
    /// Inserts a blank row above <paramref name="rowNumber"/> (1-indexed) and fills it in.
    /// Everything below shifts down — so unlike <see cref="WriteTabAsync"/> this preserves the
    /// rest of the tab.
    /// <para>
    /// <paramref name="formatSourceRow"/> is an existing data row (numbered as it is *after* the
    /// insert) whose formatting the new row should copy. Row inheritance alone isn't enough: a row
    /// inserted directly under the header would inherit the header's bold, and one appended at the
    /// end inherits whatever the final row happened to look like. Copying from a known-good
    /// neighbor makes the new row match the list instead.
    /// </para>
    /// </summary>
    public async Task InsertRowAsync(
        string tabName, int rowNumber, IList<object> values, int? formatSourceRow = null)
    {
        int sheetId = await GetSheetIdAsync(tabName);

        var requests = new List<Request>
        {
            new Request
            {
                InsertDimension = new InsertDimensionRequest
                {
                    Range = new DimensionRange
                    {
                        SheetId = sheetId,
                        Dimension = "ROWS",
                        StartIndex = rowNumber - 1, // API is 0-indexed and end-exclusive
                        EndIndex = rowNumber,
                    },
                    // Inherit from below when inserting at the very top of the data, so the
                    // header's formatting is never picked up.
                    InheritFromBefore = formatSourceRow is null || formatSourceRow > rowNumber
                        ? false
                        : true,
                }
            }
        };

        if (formatSourceRow is int src)
        {
            requests.Add(new Request
            {
                CopyPaste = new CopyPasteRequest
                {
                    Source = new GridRange
                    {
                        SheetId = sheetId,
                        StartRowIndex = src - 1,
                        EndRowIndex = src,
                    },
                    Destination = new GridRange
                    {
                        SheetId = sheetId,
                        StartRowIndex = rowNumber - 1,
                        EndRowIndex = rowNumber,
                    },
                    PasteType = "PASTE_FORMAT",
                }
            });
        }

        await _service.Spreadsheets.BatchUpdate(
            new BatchUpdateSpreadsheetRequest { Requests = requests }, _spreadsheetId).ExecuteAsync();

        var update = _service.Spreadsheets.Values.Update(
            new ValueRange { Values = new List<IList<object>> { values } },
            _spreadsheetId,
            $"{QuoteTab(tabName)}!A{rowNumber}");
        update.ValueInputOption =
            SpreadsheetsResource.ValuesResource.UpdateRequest.ValueInputOptionEnum.RAW;
        await update.ExecuteAsync();
    }

    /// <summary>
    /// Overwrites a rectangular block of values starting at <paramref name="topLeft"/> (e.g. "A2").
    /// Only values change — formatting, and anything outside the block, is left alone.
    /// </summary>
    public async Task WriteRangeAsync(string tabName, string topLeft, IList<IList<object>> rows)
    {
        if (rows.Count == 0) return;

        var update = _service.Spreadsheets.Values.Update(
            new ValueRange { Values = rows }, _spreadsheetId, $"{QuoteTab(tabName)}!{topLeft}");
        update.ValueInputOption =
            SpreadsheetsResource.ValuesResource.UpdateRequest.ValueInputOptionEnum.RAW;
        await update.ExecuteAsync();
    }

    /// <summary>Blanks a range's values (used to clear rows left over after a compaction).</summary>
    public async Task ClearRangeAsync(string tabName, string a1Range)
    {
        await _service.Spreadsheets.Values
            .Clear(new ClearValuesRequest(), _spreadsheetId, $"{QuoteTab(tabName)}!{a1Range}")
            .ExecuteAsync();
    }

    /// <summary>Overwrites a single column from <paramref name="startRow"/> down. Other columns are untouched.</summary>
    public async Task WriteColumnAsync(string tabName, string column, int startRow, IReadOnlyList<string> values)
    {
        if (values.Count == 0) return;

        var cells = values.Select(v => (IList<object>)new List<object> { v }).ToList();
        int endRow = startRow + values.Count - 1;

        var update = _service.Spreadsheets.Values.Update(
            new ValueRange { Values = cells },
            _spreadsheetId,
            $"{QuoteTab(tabName)}!{column}{startRow}:{column}{endRow}");
        update.ValueInputOption =
            SpreadsheetsResource.ValuesResource.UpdateRequest.ValueInputOptionEnum.RAW;
        await update.ExecuteAsync();
    }

    // Wrap a tab name in single quotes for A1 notation, escaping any embedded quotes.
    private static string QuoteTab(string tabName) => "'" + tabName.Replace("'", "''") + "'";

    public async Task<bool> EnsureTabAsync(string tabName)
    {
        if ((await GetTabTitlesAsync()).Contains(tabName, StringComparer.Ordinal)) return false;
        await EnsureTabExistsAsync(tabName);
        return true;
    }

    /// <summary>Ensures the tab exists and returns its numeric sheet id.</summary>
    private async Task<int> EnsureTabExistsAsync(string tabName)
    {
        var spreadsheet = await _service.Spreadsheets.Get(_spreadsheetId).ExecuteAsync();
        var existing = spreadsheet.Sheets.FirstOrDefault(
            s => string.Equals(s.Properties.Title, tabName, StringComparison.Ordinal));
        if (existing != null) return existing.Properties.SheetId ?? 0;

        var request = new BatchUpdateSpreadsheetRequest
        {
            Requests = new List<Request>
            {
                new Request
                {
                    AddSheet = new AddSheetRequest { Properties = new SheetProperties { Title = tabName } }
                }
            }
        };
        var response = await _service.Spreadsheets.BatchUpdate(request, _spreadsheetId).ExecuteAsync();
        return response.Replies[0].AddSheet.Properties.SheetId ?? 0;
    }
}
