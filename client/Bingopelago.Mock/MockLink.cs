using System.Threading.Channels;
using Bingopelago.Archipelago;

namespace Bingopelago.Mock;

/// <summary>One slot's connection to a <see cref="MockRoom"/>. Can simulate losing the connection.</summary>
public sealed class MockLink : IBingoLink
{
    private readonly MockRoom _room;
    private readonly Channel<Action> _events = Channel.CreateUnbounded<Action>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Task _pump;
    private volatile bool _online;

    internal MockLink(MockRoom room, int slot)
    {
        _room = room;
        Slot = slot;
        // Events arrive later and from another thread, exactly like network packets.
        _pump = Task.Run(async () =>
        {
            await foreach (var raise in _events.Reader.ReadAllAsync().ConfigureAwait(false)) raise();
        });
    }

    public int Slot { get; }

    public event Action<LinkStatus, string?>? StatusChanged;
    public event Action<int>? DrawsChanged;
    public event Action<IReadOnlyCollection<long>>? ChecksConfirmed;
    public event Action<int>? AppliedChanged;
    public event Action<PeerProgress>? PeerChanged;
    public event Action<HintState>? HintsChanged;
    public event Action<string>? Message;
    public event Action? ConfettiReceived;

    public Task<LoginInfo> ConnectAsync(CancellationToken cancellation = default) => Task.FromResult(_room.Login(Slot));

    public void Start()
    {
        _online = true;
        _room.Attach(this);
    }

    /// <summary>Drops the connection for a while. Anything sent meanwhile is lost, as in a real outage.</summary>
    public async Task DropConnectionAsync(TimeSpan duration)
    {
        if (!_online) return;
        _online = false;
        _room.Detach(this);
        Raise(() => StatusChanged?.Invoke(LinkStatus.Reconnecting, "Connection lost. Reconnecting..."));
        await Task.Delay(duration).ConfigureAwait(false);
        _online = true;
        Raise(() => StatusChanged?.Invoke(LinkStatus.Connected, "Connected again."));
        _room.Attach(this);
    }

    public void SendChecks(IReadOnlyCollection<long> locations)
    {
        if (_online) _room.Check(Slot, locations);
    }

    public void PublishApplied(int applied)
    {
        if (_online) _room.SetApplied(Slot, applied);
    }

    public void PublishMarks(IReadOnlyCollection<long> locations)
    {
        if (_online) _room.AddMarks(Slot, locations);
    }

    public void SendGoal()
    {
        if (_online) _room.Finish(Slot);
    }

    public void AskHint()
    {
        if (_online) _room.AskHint(Slot);
    }

    public Task<IReadOnlyDictionary<long, Reward>> GetRewardsAsync(IReadOnlyCollection<long> locations) => _online
        ? Task.FromResult(_room.Scout(Slot, locations))
        : Task.FromException<IReadOnlyDictionary<long, Reward>>(new IOException("There is no connection."));

    public async ValueTask DisposeAsync()
    {
        _online = false;
        _room.Detach(this);
        _events.Writer.TryComplete();
        await _pump.ConfigureAwait(false);
    }

    internal void RaiseDraws(int draws) => Raise(() => DrawsChanged?.Invoke(draws));
    internal void RaiseChecks(IReadOnlyCollection<long> checks) => Raise(() => ChecksConfirmed?.Invoke(checks));
    internal void RaiseApplied(int applied) => Raise(() => AppliedChanged?.Invoke(applied));
    internal void RaisePeer(PeerProgress peer) => Raise(() => PeerChanged?.Invoke(peer));
    internal void RaiseMessage(string text) => Raise(() => Message?.Invoke(text));

    internal void RaiseHints(HintState hints) => Raise(() => HintsChanged?.Invoke(hints));
    internal void RaiseConfetti() => Raise(() => ConfettiReceived?.Invoke());

    private void Raise(Action raise) => _events.Writer.TryWrite(raise);
}
