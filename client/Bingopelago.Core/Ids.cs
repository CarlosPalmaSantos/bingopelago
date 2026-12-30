namespace Bingopelago.Core;

/// <summary>ID contract shared with the APWorld (Items.py and Locations.py). Never renumber it.</summary>
public static class Ids
{
    public const string GameName = "Bingopelago";
    public const int BoardWidth = 10;
    public const int MinNumber = 50;
    public const int MaxNumber = 100;

    public const long BingoDraw = 1;
    public const long Confetti = 2;

    private const long NumberBase = 1000;
    private const long RowBase = 1200;
    private const long ColumnBase = 1220;

    public static long Number(int number) => NumberBase + number;
    public static long Row(int row) => RowBase + row;
    public static long Column(int column) => ColumnBase + column;

    public static bool TryGetNumber(long locationId, out int number)
    {
        number = (int)(locationId - NumberBase);
        return locationId is > NumberBase and <= NumberBase + MaxNumber;
    }

    public static string LocationName(long id) => id switch
    {
        > NumberBase and <= NumberBase + MaxNumber => $"Number {id - NumberBase}",
        > RowBase and <= RowBase + MaxNumber / BoardWidth => $"Row {id - RowBase} Complete",
        > ColumnBase and <= ColumnBase + BoardWidth => $"Column {id - ColumnBase} Complete",
        _ => $"Location {id}",
    };
}
