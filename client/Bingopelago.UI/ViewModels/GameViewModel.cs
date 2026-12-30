using System.Collections.ObjectModel;
using Avalonia.Threading;
using Bingopelago.Archipelago;
using Bingopelago.Core;
using Bingopelago.Mock;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bingopelago.UI.ViewModels;

public sealed record MockControls(MockRoom Room, MockLink Link, string Player);

/// <summary>One slot on screen.</summary>
public sealed partial class GameViewModel : ObservableObject
{
    private const int MaxLogLines = 200;
    private static readonly TimeSpan SaveInterval = TimeSpan.FromSeconds(5);

    private readonly BingoController _controller;
    private readonly LocalStore _store;
    private readonly MockControls? _mock;
    private readonly string _boardKey;
    private int _refreshQueued;
    private bool _restored;
    private bool _started;
    private bool _loadingRewards;
    private IReadOnlyDictionary<int, Reward>? _rewards;
    private DateTime _lastSave;
    private HintState? _hints;
    private bool _askingHint;

    public GameViewModel(BingoController controller, LocalStore store, MockControls? mock)
    {
        (_controller, _store, _mock) = (controller, store, mock);
        var login = controller.Login;
        _boardKey = $"{login.Config.Seed}_{login.Team}_{login.Slot}";
        Numbers = Enumerable.Range(1, login.Config.MaxNumber).Select(n => new NumberViewModel(n, controller.Mark)).ToArray();
        AutoCall = store.Data.AutoCall;
        ShowRewards = store.Data.ShowRewards;
        controller.Changed += QueueRefresh;
        controller.Logged += text => Dispatcher.UIThread.Post(() => AddLog(text));
        controller.ConfettiReceived += () => Dispatcher.UIThread.Post(() => ConfettiReceived?.Invoke());
        Refresh();
    }

    public event Action? ConfettiReceived;

    public string PlayerName => _controller.Login.PlayerName;
    public IReadOnlyList<NumberViewModel> Numbers { get; }
    public ObservableCollection<PeerViewModel> Peers { get; } = [];
    public ObservableCollection<HintViewModel> Hints { get; } = [];
    public ObservableCollection<string> Log { get; } = [];
    public bool IsMock => _mock is not null;

    [ObservableProperty] public partial string LastBall { get; set; } = "–";
    [ObservableProperty] public partial string Progress { get; set; } = "";
    [ObservableProperty] public partial string GoalText { get; set; } = "";
    [ObservableProperty] public partial string StatusText { get; set; } = "";
    [ObservableProperty] public partial bool IsOnline { get; set; }
    [ObservableProperty] public partial bool IsOffline { get; set; }
    [ObservableProperty] public partial bool HasPeers { get; set; }
    [ObservableProperty] public partial bool AutoCall { get; set; }
    [ObservableProperty] public partial bool ShowRewards { get; set; }
    [ObservableProperty] public partial string HintText { get; set; } = "Get hint";
    [ObservableProperty] public partial bool HasHints { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CallText))]
    [NotifyCanExecuteChangedFor(nameof(CallBallCommand), nameof(CallAllCommand))]
    public partial int AvailableBalls { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MarkCalledCommand))]
    public partial int WaitingMarks { get; set; }

    public string CallText => AvailableBalls == 0 ? "No balls available" : $"Call ball ({AvailableBalls} available)";
    private bool CanCall => AvailableBalls > 0;
    private bool CanMark => WaitingMarks > 0;
    private bool CanAskHint => IsOnline && !_askingHint && _hints is { CanAsk: true };

    public void Start()
    {
        _controller.Start();
        _started = true;
        UpdateRewards();
    }

    public async Task CloseAsync()
    {
        SaveBoard();
        await _controller.DisposeAsync().ConfigureAwait(false);
    }

    public void SaveBoard()
    {
        if (!_restored) return; // nothing real to save yet, and it would erase the unsent marks
        _lastSave = DateTime.UtcNow;
        _store.Data.Boards[_boardKey] = _controller.Read((game, _) => new SavedBoard(PlayerName, game.MarkedNumbers, game.Config.MaxNumber,
            game.UnconfirmedNumbers.ToArray(), _lastSave));
        _store.Save();
    }

    [RelayCommand(CanExecute = nameof(CanCall))]
    private void CallBall() => _controller.CallNext();

    [RelayCommand(CanExecute = nameof(CanCall))]
    private void CallAll() => _controller.CallAll();

    [RelayCommand(CanExecute = nameof(CanMark))]
    private void MarkCalled() => _controller.MarkAllCalled();

    [RelayCommand(CanExecute = nameof(CanAskHint))]
    private async Task AskHintAsync()
    {
        // Wait for the answer, so that a double click does not pay for two hints.
        _askingHint = true;
        AskHintCommand.NotifyCanExecuteChanged();
        _controller.AskHint();
        await Task.Delay(TimeSpan.FromSeconds(1.5));
        _askingHint = false;
        AskHintCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void GiveDraw() => _mock?.Room.GiveDraw(_mock.Player);

    [RelayCommand]
    private Task DropConnectionAsync() => _mock?.Link.DropConnectionAsync(TimeSpan.FromSeconds(4)) ?? Task.CompletedTask;

    partial void OnAutoCallChanged(bool value)
    {
        _controller.AutoCall = value;
        if (_store.Data.AutoCall == value) return;
        _store.Data.AutoCall = value;
        _store.Save();
    }

    partial void OnShowRewardsChanged(bool value)
    {
        UpdateRewards();
        if (_store.Data.ShowRewards == value) return;
        _store.Data.ShowRewards = value;
        _store.Save();
    }

    /// <summary>Shows or hides the rewards. The server is only asked once, the first time they are wanted.</summary>
    private async void UpdateRewards()
    {
        if (ShowRewards && _rewards is null && _started && !_loadingRewards && _controller.Status == LinkStatus.Connected)
        {
            _loadingRewards = true;
            try
            {
                _rewards = await _controller.GetRewardsAsync();
            }
            catch (IOException e)
            {
                AddLog($"Could not read the rewards. {e.Message}");
            }
            finally
            {
                _loadingRewards = false;
            }
        }
        foreach (var number in Numbers) number.SetReward(ShowRewards ? _rewards?.GetValueOrDefault(number.Number) : null);
    }

    /// <summary>Joins bursts of changes into a single screen update.</summary>
    private void QueueRefresh()
    {
        if (Interlocked.Exchange(ref _refreshQueued, 1) == 0)
        {
            Dispatcher.UIThread.Post(() =>
            {
                Interlocked.Exchange(ref _refreshQueued, 0);
                Refresh();
            });
        }
    }

    private void Refresh()
    {
        var restore = false;
        _controller.Read((game, peers) =>
        {
            var inLine = game.Lines.Where(game.IsComplete).SelectMany(l => l.Numbers).ToHashSet();
            foreach (var number in Numbers) number.Update(game.StateOf(number.Number), inLine.Contains(number.Number));
            LastBall = game.LastCalled?.ToString() ?? "–";
            AvailableBalls = game.AvailableBalls;
            WaitingMarks = Numbers.Count(n => n.IsCalled);
            Progress = $"{game.MarkedNumbers} of {game.Config.MaxNumber} marked";
            GoalText = game.GoalReached ? "Bingo! Goal completed"
                : game.Config.Goal == GoalType.CompleteAll ? "Goal: mark the whole board"
                : $"Goal: {game.CompletedLines} of {game.Config.GoalLines} lines";
            UpdatePeers(peers);
            restore = !_restored && game.Applied > 0;
            return 0;
        });
        var wasOnline = IsOnline;
        IsOnline = _controller.Status == LinkStatus.Connected;
        if (IsOnline && !wasOnline && _rewards is null) UpdateRewards(); // it may have failed while offline
        IsOffline = _controller.Status == LinkStatus.Disconnected;
        UpdateHints();
        StatusText = _controller.Status switch
        {
            LinkStatus.Connected => _mock is null ? "Connected" : "Mock session",
            LinkStatus.Disconnected => "Disconnected",
            _ => "Reconnecting...",
        };

        if (restore)
        {
            _restored = true;
            if (_store.Data.Boards.TryGetValue(_boardKey, out var saved) && saved.Unsent.Length > 0) _controller.RestorePending(saved.Unsent);
        }
        if (_restored && DateTime.UtcNow - _lastSave > SaveInterval) SaveBoard();
    }

    private void UpdateHints()
    {
        AskHintCommand.NotifyCanExecuteChanged();
        var hints = _controller.Hints;
        if (hints is null || ReferenceEquals(hints, _hints)) return;
        _hints = hints;
        HintText = hints.Cost == 0 ? "Get hints (free)"
            : $"Get hint: costs {hints.Cost}, you have {hints.Points}";

        var open = hints.Hints.Where(h => !h.IsFound).ToArray();
        var rows = open.OrderByDescending(h => h.IsForMe).ThenBy(h => h.Finder).ThenBy(h => h.LocationId).Select(h => new HintViewModel(h)).ToArray();
        if (!rows.SequenceEqual(Hints))
        {
            Hints.Clear();
            foreach (var row in rows) Hints.Add(row);
        }
        HasHints = Hints.Count > 0;
        var mine = hints.Hints.Where(h => h.IsInMyChecks).ToLookup(h => h.LocationId);
        foreach (var number in Numbers) number.SetHint(mine[Ids.Number(number.Number)].FirstOrDefault());
    }

    private void UpdatePeers(IReadOnlyCollection<PeerProgress> peers)
    {
        foreach (var peer in peers)
        {
            var row = Peers.FirstOrDefault(p => p.Slot == peer.Slot);
            if (row is null) Peers.Add(row = new PeerViewModel(peer.Slot, peer.Name));
            row.Update(peer);
        }
        HasPeers = Peers.Count > 0;
    }

    private void AddLog(string text)
    {
        Log.Insert(0, $"{DateTime.Now:HH:mm}  {text}");
        if (Log.Count > MaxLogLines) Log.RemoveAt(MaxLogLines);
    }
}

public sealed partial class NumberViewModel(int number, Action<int> mark) : ObservableObject
{
    public int Number { get; } = number;

    [ObservableProperty] public partial bool IsCalled { get; set; }
    [ObservableProperty] public partial bool IsSent { get; set; }
    [ObservableProperty] public partial bool IsCompleted { get; set; }
    [ObservableProperty] public partial bool IsInLine { get; set; }
    [ObservableProperty] public partial string Description { get; set; } = "";
    [ObservableProperty] public partial string? RewardText { get; set; }
    [ObservableProperty] public partial bool IsHinted { get; set; }

    private string _stateText = "";
    private Reward? _reward;
    private HintInfo? _hint;

    public void Update(NumberState state, bool inLine)
    {
        IsCalled = state == NumberState.Called;
        IsSent = state == NumberState.Sent;
        IsCompleted = state == NumberState.Completed;
        IsInLine = IsCompleted && inLine;
        _stateText = $"{Number}: " + state switch
        {
            NumberState.NotOut => "not out yet",
            NumberState.Called => "called, click to mark it",
            NumberState.Sent => "check sent",
            _ => "completed",
        };
        Describe();
    }

    public void SetReward(Reward? reward)
    {
        _reward = reward;
        Describe();
    }

    /// <summary>A hint makes public what this number gives. It is outlined until the item is found.</summary>
    public void SetHint(HintInfo? hint)
    {
        _hint = hint;
        IsHinted = hint is { IsFound: false };
        Describe();
    }

    private void Describe()
    {
        RewardText = _reward?.Item ?? _hint?.Item; // a hinted number shows it even with "Show rewards" off
        Description = _stateText
        + (_hint is not null ? $"\nHint: gives {_hint.Item} to {(_hint.IsForMe ? "you" : _hint.Receiver)}"
            : _reward is not null ? $"\nGives {_reward.Item} to {(_reward.IsMine ? "you" : _reward.Receiver)}" : "");
    }

    [RelayCommand]
    private void Mark() => mark(Number);
}

/// <summary>One line of the hint list. A record, so that equal lists are not drawn again.</summary>
public sealed record HintViewModel(string Place, string Detail)
{
    public HintViewModel(HintInfo hint) : this(
        hint.IsInMyChecks ? hint.Location : $"{hint.Finder}: {hint.Location}",
        hint.IsForMe ? hint.Item : $"{hint.Item} for {hint.Receiver}")
    {
    }
}

public sealed partial class PeerViewModel(int slot, string name) : ObservableObject
{
    public int Slot { get; } = slot;
    public string Name { get; } = name;

    [ObservableProperty] public partial string Detail { get; set; } = "";
    [ObservableProperty] public partial double Percent { get; set; }

    public void Update(PeerProgress peer)
    {
        Percent = 100.0 * peer.Marked / peer.MaxNumber;
        Detail = peer.Finished ? $"{peer.Marked}/{peer.MaxNumber}, goal done"
            : peer.LastNumber is { } last ? $"{peer.Marked}/{peer.MaxNumber}, last ball {last}"
            : $"{peer.Marked}/{peer.MaxNumber}";
    }
}
