namespace Bingopelago.Core;

public enum GoalType { Lines, CompleteAll }

/// <summary>Configuration of one slot, as sent by the APWorld in slot_data.</summary>
public sealed record GameConfig(
    string Seed, int MaxNumber, GoalType Goal, int GoalLines, bool LineChecks, int StartingBalls,
    IReadOnlyList<int> DrawOrder)
{
    /// <summary>Throws <see cref="FormatException"/> when the values cannot describe a playable board.</summary>
    public GameConfig Validated()
    {
        if (MaxNumber is < Ids.MinNumber or > Ids.MaxNumber)
            throw new FormatException($"max_number {MaxNumber} is out of range.");
        if (DrawOrder.Count != MaxNumber || !DrawOrder.Order().SequenceEqual(Enumerable.Range(1, MaxNumber)))
            throw new FormatException("draw_order does not contain every number exactly once.");
        if (StartingBalls < 0)
            throw new FormatException("starting_balls cannot be negative.");
        if (Goal == GoalType.Lines && (GoalLines < 1 || GoalLines > BoardLine.ForBoard(MaxNumber).Count))
            throw new FormatException($"The board does not have {GoalLines} lines.");
        return this;
    }

    public bool IsSameGame(GameConfig other) => Seed == other.Seed && DrawOrder.SequenceEqual(other.DrawOrder);
}

/// <summary>A row or a column of the board.</summary>
public sealed record BoardLine(long LocationId, IReadOnlyList<int> Numbers)
{
    public static IReadOnlyList<BoardLine> ForBoard(int maxNumber)
    {
        const int width = Ids.BoardWidth;
        var all = Enumerable.Range(1, maxNumber).ToArray();
        var rows = all.GroupBy(n => (n - 1) / width).Select(g => new BoardLine(Ids.Row(g.Key + 1), g.ToArray()));
        var columns = all.GroupBy(n => (n - 1) % width).Select(g => new BoardLine(Ids.Column(g.Key + 1), g.ToArray()));
        return rows.Concat(columns).ToArray();
    }
}
