using Bingopelago.Core;

namespace Bingopelago.Archipelago;

/// <summary>Joins one slot's game rules with its connection. Thread safe.</summary>
public sealed class BingoController : IAsyncDisposable
{
    private static readonly TimeSpan ResendInterval = TimeSpan.FromSeconds(5);

    private readonly object _gate = new();
    private readonly IBingoLink _link;
    private readonly BingoGame _game;
    private readonly SortedDictionary<int, PeerProgress> _peers = [];
    private readonly Timer _resend;
    private bool _autoCall;
    private bool _appliedKnown;
    private bool _goalAnnounced;
    private HintState? _hints;

    private BingoController(IBingoLink link, LoginInfo login)
    {
        _link = link;
        Login = login;
        _game = new BingoGame(login.Config);
        link.StatusChanged += OnStatus;
        link.DrawsChanged += draws => Update(() => _game.SetDraws(draws));
        link.AppliedChanged += applied => Update(() =>
        {
            _appliedKnown = true;
            _game.MergeApplied(applied);
        });
        link.ChecksConfirmed += OnConfirmed;
        link.PeerChanged += peer => Update(() => _peers[peer.Slot] = peer);
        link.HintsChanged += hints => Update(() => _hints = hints);
        link.Message += text => Logged?.Invoke(text);
        link.ConfettiReceived += () => ConfettiReceived?.Invoke();
        _resend = new Timer(_ => ResendPending(), null, ResendInterval, ResendInterval);
    }

    public LoginInfo Login { get; }
    public LinkStatus Status { get; private set; } = LinkStatus.Connected;

    /// <summary>Something in the state changed. Raised from a background thread.</summary>
    public event Action? Changed;
    public event Action<string>? Logged;
    /// <summary>A Confetti has just arrived. Raised from a background thread.</summary>
    public event Action? ConfettiReceived;

    /// <summary>Logs in and builds the game. Subscribe to the events and then call <see cref="Start"/>.</summary>
    public static async Task<BingoController> ConnectAsync(IBingoLink link, CancellationToken cancellation = default) =>
        new(link, await link.ConnectAsync(cancellation).ConfigureAwait(false));

    public void Start() => _link.Start();

    /// <summary>Reads the game state safely. Do not keep the game outside the callback.</summary>
    public T Read<T>(Func<BingoGame, IReadOnlyCollection<PeerProgress>, T> read)
    {
        lock (_gate) return read(_game, _peers.Values);
    }

    /// <summary>When on, every ball is called as soon as it is available.</summary>
    public bool AutoCall
    {
        get { lock (_gate) return _autoCall; }
        set => Update(() => _autoCall = value);
    }

    /// <summary>Null until the server has sent them.</summary>
    public HintState? Hints
    {
        get { lock (_gate) return _hints; }
    }

    public void AskHint() => _link.AskHint();

    public void CallNext() => Update(() => Call(1));

    public void CallAll() => Update(() => Call(int.MaxValue));

    public void Mark(int number) => Update(() =>
    {
        var checks = _game.Mark(number);
        if (checks.Count == 0) return;
        Send(checks);
        foreach (var id in checks) Logged?.Invoke($"Check sent: {Ids.LocationName(id)}");
    });

    public void MarkAllCalled()
    {
        foreach (var number in Read((game, _) => game.CalledNumbers.Where(n => !game.IsMarked(n)).ToArray())) Mark(number);
    }

    /// <summary>What marking each number gives. Throws <see cref="IOException"/> when the server cannot be asked now.</summary>
    public async Task<IReadOnlyDictionary<int, Reward>> GetRewardsAsync()
    {
        var numbers = Enumerable.Range(1, Login.Config.MaxNumber).ToArray();
        var rewards = await _link.GetRewardsAsync(numbers.Select(Ids.Number).ToArray()).ConfigureAwait(false);
        return numbers.Where(n => rewards.ContainsKey(Ids.Number(n))).ToDictionary(n => n, n => rewards[Ids.Number(n)]);
    }

    /// <summary>Marks saved locally that never reached the server. Only numbers that have been called are used.</summary>
    public void RestorePending(IEnumerable<int> numbers)
    {
        foreach (var number in numbers) Mark(number);
    }

    public async ValueTask DisposeAsync()
    {
        await _resend.DisposeAsync().ConfigureAwait(false);
        await _link.DisposeAsync().ConfigureAwait(false);
    }

    private void Update(Action change)
    {
        lock (_gate)
        {
            change();
            // Wait for the stored counter, so that connecting never calls balls based on a stale zero.
            if (_autoCall && _appliedKnown) Call(int.MaxValue);
            AnnounceGoal();
        }
        Changed?.Invoke();
    }

    private void Call(int count)
    {
        if (!_appliedKnown) return;
        var called = new List<int>();
        while (called.Count < count && _game.CallNext() is { } number) called.Add(number);
        if (called.Count == 0) return;
        _link.PublishApplied(_game.Applied);
        Logged?.Invoke(called.Count == 1 ? $"Ball {called[0]}" : $"Balls {string.Join(", ", called)}");
    }

    private void Send(IReadOnlyCollection<long> checks)
    {
        _link.SendChecks(checks);
        _link.PublishMarks(checks);
    }

    private void OnConfirmed(IReadOnlyCollection<long> checks) => Update(() =>
    {
        var due = _game.Confirm(checks);
        if (due.Count > 0) Send(due);
    });

    private void AnnounceGoal()
    {
        if (_goalAnnounced || !_game.GoalReached) return;
        _goalAnnounced = true;
        _link.SendGoal();
        Logged?.Invoke("BINGO! Goal completed.");
    }

    private void OnStatus(LinkStatus status, string? message)
    {
        Update(() =>
        {
            Status = status;
            if (status != LinkStatus.Connected) return;
            // Every one of these can be repeated safely.
            if (_game.PendingChecks.Count > 0) Send(_game.PendingChecks.ToArray());
            if (_appliedKnown) _link.PublishApplied(_game.Applied);
            if (_goalAnnounced) _link.SendGoal();
        });
        if (message is not null) Logged?.Invoke(message);
    }

    private void ResendPending()
    {
        lock (_gate)
        {
            if (Status == LinkStatus.Connected && _game.PendingChecks.Count > 0) _link.SendChecks(_game.PendingChecks.ToArray());
        }
    }
}
