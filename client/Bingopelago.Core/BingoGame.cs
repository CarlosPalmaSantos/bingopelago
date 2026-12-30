namespace Bingopelago.Core;

public enum NumberState
{
    /// <summary>The ball has not come out yet.</summary>
    NotOut,
    /// <summary>The ball has been called and can be marked.</summary>
    Called,
    /// <summary>Marked; the check is on its way to the server.</summary>
    Sent,
    /// <summary>The server has confirmed the check.</summary>
    Completed,
}

/// <summary>
/// State of one slot. Everything is derived from three values that only grow (draws received, balls called and
/// checks), so applying the same update twice or out of order always ends in the same state. Not thread safe.
/// </summary>
public sealed class BingoGame
{
    private readonly HashSet<long> _confirmed = [];
    private readonly HashSet<long> _pending = [];
    private readonly Dictionary<int, int> _position;
    private int _applied;

    public BingoGame(GameConfig config)
    {
        Config = config.Validated();
        Lines = BoardLine.ForBoard(config.MaxNumber);
        _position = config.DrawOrder.Select((number, index) => (number, index)).ToDictionary(p => p.number, p => p.index);
    }

    public GameConfig Config { get; }
    public IReadOnlyList<BoardLine> Lines { get; }

    public int DrawsReceived { get; private set; }
    public int TotalBalls => Math.Min(Config.MaxNumber, Config.StartingBalls + DrawsReceived);

    /// <summary>Balls called. Never more than the balls owned, even if draws arrive after the stored counter.</summary>
    public int Applied => Math.Min(_applied, TotalBalls);
    public int AvailableBalls => TotalBalls - Applied;
    public IEnumerable<int> CalledNumbers => Config.DrawOrder.Take(Applied);
    public int? LastCalled => Applied > 0 ? Config.DrawOrder[Applied - 1] : null;

    public IReadOnlyCollection<long> PendingChecks => _pending;
    public IEnumerable<int> UnconfirmedNumbers => Enumerable.Range(1, Config.MaxNumber).Where(n => StateOf(n) == NumberState.Sent);
    public int MarkedNumbers => Enumerable.Range(1, Config.MaxNumber).Count(IsMarked);
    public int CompletedLines => Lines.Count(IsComplete);
    public bool GoalReached => Config.Goal == GoalType.CompleteAll
        ? MarkedNumbers == Config.MaxNumber
        : CompletedLines >= Config.GoalLines;

    public bool IsComplete(BoardLine line) => line.Numbers.All(IsMarked);
    public bool IsMarked(int number) => _confirmed.Contains(Ids.Number(number)) || _pending.Contains(Ids.Number(number));

    public NumberState StateOf(int number)
    {
        if (_confirmed.Contains(Ids.Number(number))) return NumberState.Completed;
        if (_pending.Contains(Ids.Number(number))) return NumberState.Sent;
        return _position[number] < Applied ? NumberState.Called : NumberState.NotOut;
    }

    /// <summary>Sets the total number of draws received since the start of the game.</summary>
    public void SetDraws(int total) => DrawsReceived = Math.Max(DrawsReceived, total);

    public void MergeApplied(int applied) => _applied = Math.Max(_applied, applied);

    /// <summary>Calls the next ball. Returns its number, or null when there are no balls left.</summary>
    public int? CallNext()
    {
        if (AvailableBalls == 0) return null;
        _applied = Applied + 1;
        return LastCalled;
    }

    /// <summary>Marks a called number. Returns the checks to send: the number and any line it completes.</summary>
    public IReadOnlyList<long> Mark(int number)
    {
        if (number < 1 || number > Config.MaxNumber || StateOf(number) != NumberState.Called) return [];
        _pending.Add(Ids.Number(number));
        return [Ids.Number(number), .. QueueCompletedLines()];
    }

    /// <summary>Records checks the server already has. Returns line checks that became due because of them.</summary>
    public IReadOnlyList<long> Confirm(IEnumerable<long> locations)
    {
        foreach (var id in locations)
        {
            _confirmed.Add(id);
            _pending.Remove(id);
        }
        return QueueCompletedLines();
    }

    private List<long> QueueCompletedLines()
    {
        if (!Config.LineChecks) return [];
        var due = Lines.Where(l => !_confirmed.Contains(l.LocationId) && !_pending.Contains(l.LocationId) && IsComplete(l))
            .Select(l => l.LocationId).ToList();
        _pending.UnionWith(due);
        return due;
    }
}
