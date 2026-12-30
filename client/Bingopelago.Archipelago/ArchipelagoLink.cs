using Archipelago.MultiClient.Net;
using Archipelago.MultiClient.Net.Enums;
using Archipelago.MultiClient.Net.Exceptions;
using Archipelago.MultiClient.Net.MessageLog.Messages;
using Archipelago.MultiClient.Net.Models;
using Archipelago.MultiClient.Net.Packets;
using Bingopelago.Core;
using Newtonsoft.Json.Linq;

namespace Bingopelago.Archipelago;

/// <summary>
/// Real connection of one slot to the Archipelago server: a single outgoing WebSocket, with automatic reconnection.
/// </summary>
public sealed class ArchipelagoLink(ConnectionSettings settings) : IBingoLink
{
    private static readonly TimeSpan LoginTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan SilenceLimit = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(30);

    private readonly object _gate = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly HashSet<long> _checks = [];
    private readonly Dictionary<int, Peer> _peers = [];
    private long[] _missingOnServer = [];
    private ArchipelagoSession? _session;
    private LoginInfo? _login;
    private int _draws;
    private Hint[]? _hints;
    private int? _applied;
    private long _lastPacket;
    private bool _started;
    private Task _monitor = Task.CompletedTask;

    public event Action<LinkStatus, string?>? StatusChanged;
    public event Action<int>? DrawsChanged;
    public event Action<IReadOnlyCollection<long>>? ChecksConfirmed;
    public event Action<int>? AppliedChanged;
    public event Action<PeerProgress>? PeerChanged;
    public event Action<HintState>? HintsChanged;
    public event Action<string>? Message;
    public event Action? ConfettiReceived;

    public async Task<LoginInfo> ConnectAsync(CancellationToken cancellation = default)
    {
        var (session, login) = await OpenAsync(cancellation).ConfigureAwait(false);
        lock (_gate) (_session, _login) = (session, login);
        return login;
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_started || _login is null) return;
            _started = true;
            RaiseCurrentState();
            RequestStorage();
        }
        _monitor = Task.Run(() => MonitorAsync(_stop.Token));
    }

    public void SendChecks(IReadOnlyCollection<long> locations) =>
        Send(new LocationChecksPacket { Locations = locations.ToArray() });

    public void PublishApplied(int applied) =>
        Set(StorageKeys.Applied, 0, new OperationSpecification { OperationType = OperationType.Max, Value = applied });

    public void PublishMarks(IReadOnlyCollection<long> locations) =>
        Set(StorageKeys.Marks, new JArray(),
            new OperationSpecification { OperationType = OperationType.Update, Value = new JArray(locations) });

    public void SendGoal() => Send(new StatusUpdatePacket { Status = ArchipelagoClientState.ClientGoal });

    public void AskHint() => Send(new SayPacket { Text = "!hint Bingo Draw" });

    public async Task<IReadOnlyDictionary<long, Reward>> GetRewardsAsync(IReadOnlyCollection<long> locations)
    {
        var (session, login) = (_session, _login);
        if (session is null || login is null || !session.Socket.Connected) throw new IOException("There is no connection.");
        try
        {
            var found = await session.Locations.ScoutLocationsAsync(HintCreationPolicy.None, locations.ToArray())
                .WaitAsync(LoginTimeout, _stop.Token).ConfigureAwait(false);
            await Task.Yield(); // leave the library's receive thread
            return found.ToDictionary(f => f.Key,
                f => new Reward(f.Value.ItemDisplayName, f.Value.Player.Name ?? $"Player {f.Value.Player.Slot}", f.Value.Player.Slot == login.Slot));
        }
        catch (Exception e) when (e is TimeoutException or OperationCanceledException or ArchipelagoServerRejectedPacketException)
        {
            throw new IOException("The server did not answer.", e);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        await _monitor.ConfigureAwait(false);
        ArchipelagoSession? session;
        lock (_gate) (session, _session) = (_session, null);
        if (session is not null) await CloseAsync(session).ConfigureAwait(false);
    }

    private async Task<(ArchipelagoSession, LoginInfo)> OpenAsync(CancellationToken cancellation)
    {
        ArchipelagoSession session;
        try
        {
            session = ArchipelagoSessionFactory.CreateSession(settings.Host.Trim());
        }
        catch (UriFormatException)
        {
            throw new LoginRefusedException("The server address is not valid. Use host:port, for example archipelago.gg:38281.");
        }

        // Subscribed before connecting, so that nothing sent right after the login is missed.
        session.Socket.PacketReceived += packet => OnPacket(session, packet);
        session.Socket.ErrorReceived += (_, _) => { }; // the monitor notices closed sockets and reconnects
        session.MessageLog.OnMessageReceived += message =>
        {
            Message?.Invoke(message.ToString());
            // Announcements are only sent when an item is found, unlike the item list, which comes whole on every login.
            if (message is ItemSendLogMessage { IsReceiverTheActivePlayer: true } sent and not HintItemSendLogMessage
                && sent.Item.ItemId == Ids.Confetti)
                ConfettiReceived?.Invoke();
        };
        try
        {
            await session.ConnectAsync().WaitAsync(LoginTimeout, cancellation).ConfigureAwait(false);
            // The library completes these tasks on its receive thread. Leave it at once so it can keep reading.
            await Task.Yield();
            var result = await session.LoginAsync(Ids.GameName, settings.Slot.Trim(), ItemsHandlingFlags.AllItems,
                    new Version(0, 6, 4), password: string.IsNullOrEmpty(settings.Password) ? null : settings.Password)
                .WaitAsync(LoginTimeout, cancellation).ConfigureAwait(false);
            await Task.Yield();

            if (result is LoginFailure failure)
            {
                var reason = string.Join(" ", failure.Errors);
                if (failure.ErrorCodes.Length > 0) throw new LoginRefusedException(reason);
                throw new IOException(reason);
            }

            var success = (LoginSuccessful)result;
            GameConfig config;
            try
            {
                config = SlotDataReader.Read(JObject.FromObject(success.SlotData));
            }
            catch (FormatException e)
            {
                throw new LoginRefusedException($"The server's data for this slot cannot be used: {e.Message}");
            }
            var name = session.Players.GetPlayerName(success.Slot) ?? settings.Slot;
            return (session, new LoginInfo(success.Team, success.Slot, name, config));
        }
        catch (Exception e)
        {
            await CloseAsync(session).ConfigureAwait(false);
            if (e is LoginRefusedException || cancellation.IsCancellationRequested) throw;
            throw new IOException(e is TimeoutException or OperationCanceledException
                ? "The server did not answer. Check the address and that the room is running."
                : e.Message, e);
        }
    }

    private static async Task CloseAsync(ArchipelagoSession session)
    {
        try
        {
            if (session.Socket.Connected)
                await session.Socket.DisconnectAsync().WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // The socket was already broken, which is what we wanted.
        }
        // Wakes up the library's send loop, which otherwise waits forever on a closed socket.
        _ = session.Socket.SendPacketAsync(new SyncPacket());
    }

    private async Task MonitorAsync(CancellationToken stop)
    {
        try
        {
            var lastHeartbeat = Environment.TickCount64;
            while (true)
            {
                await Task.Delay(500, stop).ConfigureAwait(false);
                var now = Environment.TickCount64;
                var silent = now - Interlocked.Read(ref _lastPacket) > SilenceLimit.TotalMilliseconds;
                if (!_session!.Socket.Connected || silent)
                {
                    if (!await ReconnectAsync(stop).ConfigureAwait(false)) return;
                    lastHeartbeat = Environment.TickCount64;
                }
                else if (now - lastHeartbeat > HeartbeatInterval.TotalMilliseconds)
                {
                    // Any answer proves the connection is alive. Detects links that die without closing.
                    lastHeartbeat = now;
                    Send(new GetPacket { Keys = [StorageKeys.Applied(_login!.Config.Seed, _login.Team, _login.Slot)] });
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Closing.
        }
    }

    private async Task<bool> ReconnectAsync(CancellationToken stop)
    {
        ArchipelagoSession old;
        lock (_gate)
        {
            old = _session!;
            StatusChanged?.Invoke(LinkStatus.Reconnecting, "Connection lost. Reconnecting...");
        }
        await CloseAsync(old).ConfigureAwait(false);

        for (var wait = TimeSpan.FromSeconds(1); ; wait = TimeSpan.FromTicks(Math.Min(wait.Ticks * 2, MaxBackoff.Ticks)))
        {
            await Task.Delay(wait, stop).ConfigureAwait(false);
            try
            {
                var (session, login) = await OpenAsync(stop).ConfigureAwait(false);
                if (!login.Config.IsSameGame(_login!.Config) || login.Slot != _login.Slot)
                {
                    await CloseAsync(session).ConfigureAwait(false);
                    throw new LoginRefusedException("The server is now hosting a different game.");
                }
                lock (_gate)
                {
                    _session = session;
                    StatusChanged?.Invoke(LinkStatus.Connected, "Connected again.");
                    if (_missingOnServer.Length > 0) SendChecks(_missingOnServer);
                    RaiseCurrentState();
                    RequestStorage();
                }
                return true;
            }
            catch (LoginRefusedException e)
            {
                lock (_gate) StatusChanged?.Invoke(LinkStatus.Disconnected, e.Message);
                return false;
            }
            catch (IOException)
            {
                // Still down. Wait longer and try again.
            }
        }
    }

    private void OnPacket(ArchipelagoSession session, ArchipelagoPacketBase packet)
    {
        Interlocked.Exchange(ref _lastPacket, Environment.TickCount64);
        lock (_gate)
        {
            switch (packet)
            {
                case ConnectedPacket connected:
                    // A server that crashed comes back from its last save, which may lack confirmed checks.
                    _missingOnServer = _checks.Except(connected.LocationsChecked).ToArray();
                    _checks.UnionWith(connected.LocationsChecked);
                    break;
                case RoomUpdatePacket update:
                    if (update.CheckedLocations is { } locations)
                    {
                        _checks.UnionWith(locations);
                        if (_started) ChecksConfirmed?.Invoke(_checks.ToArray());
                    }
                    if (update.HintPoints.HasValue || update.HintCostPercentage.HasValue) RaiseHints(session);
                    break;
                case ReceivedItemsPacket:
                    // The library has already merged this packet into its list, including full resynchronisations.
                    _draws = Math.Max(_draws, session.Items.AllItemsReceived.Count(i => i.ItemId == Ids.BingoDraw));
                    if (_started) DrawsChanged?.Invoke(_draws);
                    break;
                case RetrievedPacket retrieved:
                    foreach (var (key, value) in retrieved.Data) OnStored(session, key, value);
                    break;
                case SetReplyPacket reply:
                    OnStored(session, reply.Key, reply.Value);
                    break;
            }
        }
    }

    private void OnStored(ArchipelagoSession session, string key, JToken? value)
    {
        if (_login is null) return;
        var (seed, team) = (_login.Config.Seed, _login.Team);
        if (key == StorageKeys.Applied(seed, team, _login.Slot))
        {
            _applied = Math.Max(_applied ?? 0, ToInt(value));
            AppliedChanged?.Invoke(_applied.Value);
            return;
        }

        if (key == StorageKeys.Hints(team, _login.Slot))
        {
            _hints = value is JArray list ? list.ToObject<Hint[]>() ?? [] : [];
            RaiseHints(session);
            return;
        }

        foreach (var peer in _peers.Values)
        {
            if (key == StorageKeys.Applied(seed, team, peer.Slot)) peer.Applied = ToInt(value);
            else if (key == StorageKeys.Marks(seed, team, peer.Slot)) peer.Marked = CountNumbers(value);
            else if (key == StorageKeys.ClientStatus(team, peer.Slot)) peer.Finished = ToInt(value) == (int)ArchipelagoClientState.ClientGoal;
            else if (key == StorageKeys.SlotData(peer.Slot) && value is JObject data)
            {
                try
                {
                    peer.Config = SlotDataReader.Read(data);
                }
                catch (FormatException)
                {
                    return; // made with an incompatible APWorld: leave it out of the list
                }
            }
            else continue;

            if (peer.ToProgress() is { } progress) PeerChanged?.Invoke(progress);
            return;
        }
    }

    private void RaiseHints(ArchipelagoSession session)
    {
        if (!_started || _login is null || _hints is null) return;
        var own = _login.Slot;
        var hints = _hints.Select(h => new HintInfo(
            session.Items.GetItemName(h.ItemId, Game(h.ReceivingPlayer)) ?? $"Item {h.ItemId}",
            Name(h.ReceivingPlayer), h.ReceivingPlayer == own, Name(h.FindingPlayer), h.FindingPlayer == own, h.LocationId,
            session.Locations.GetLocationNameFromId(h.LocationId, Game(h.FindingPlayer)) ?? $"Location {h.LocationId}", h.Found)).ToArray();
        // Same formula as the server. The library's own HintCost lacks the minimum of one point.
        var percentage = session.RoomState.HintCostPercentage;
        var cost = percentage == 0 ? 0 : Math.Max(1, (int)(percentage * 0.01 * session.Locations.AllLocations.Count));
        HintsChanged?.Invoke(new HintState(hints, session.RoomState.HintPoints, cost));

        string Name(int slot) => session.Players.GetPlayerName(slot) ?? $"Player {slot}";
        string? Game(int slot) => session.Players.GetPlayerInfo(_login.Team, slot)?.Game;
    }

    private void RaiseCurrentState()
    {
        ChecksConfirmed?.Invoke(_checks.ToArray());
        DrawsChanged?.Invoke(_draws);
        if (_applied is { } applied) AppliedChanged?.Invoke(applied);
    }

    /// <summary>Subscribes first and reads afterwards, so that no change can fall between the two.</summary>
    private void RequestStorage()
    {
        var (seed, team, own) = (_login!.Config.Seed, _login.Team, _login.Slot);
        foreach (var player in _session!.Players.AllPlayers)
        {
            if (player.Team == team && player.Slot != own && player.Slot > 0 && player.Game == Ids.GameName && !player.IsGroup)
                _peers.TryAdd(player.Slot, new Peer(player.Slot, player.Name));
        }

        var live = _peers.Keys.SelectMany(slot => new[]
        {
            StorageKeys.Applied(seed, team, slot), StorageKeys.Marks(seed, team, slot), StorageKeys.ClientStatus(team, slot),
        }).Append(StorageKeys.Applied(seed, team, own)).Append(StorageKeys.Hints(team, own)).ToArray();
        Send(new SetNotifyPacket { Keys = live });
        Send(new GetPacket { Keys = [.. live, .. _peers.Keys.Select(StorageKeys.SlotData)] });
        // Rebuilds this slot's public marks from the server's own list, in case an update was lost.
        if (_checks.Count > 0) PublishMarks(_checks);
    }

    private void Set(Func<string, int, int, string> key, JToken defaultValue, OperationSpecification operation)
    {
        if (_login is not { } login) return;
        // The default is required: the server fails if it applies "update" to a missing key.
        Send(new SetPacket
        {
            Key = key(login.Config.Seed, login.Team, login.Slot), DefaultValue = defaultValue, Operations = [operation],
        });
    }

    private void Send(ArchipelagoPacketBase packet)
    {
        var session = _session;
        if (session is null || !session.Socket.Connected) return;
        _ = session.Socket.SendPacketAsync(packet);
    }

    private static int ToInt(JToken? value) => value is { Type: JTokenType.Integer } ? (int)value : 0;

    private static int CountNumbers(JToken? value) =>
        value is JArray list ? list.Values<long>().Distinct().Count(id => Ids.TryGetNumber(id, out _)) : 0;

    private sealed class Peer(int slot, string name)
    {
        public int Slot { get; } = slot;
        public int Applied { get; set; }
        public int Marked { get; set; }
        public bool Finished { get; set; }
        public GameConfig? Config { get; set; }

        public PeerProgress? ToProgress() => Config is null ? null : new PeerProgress(Slot, name, Marked, Config.MaxNumber, Applied,
            Applied > 0 && Applied <= Config.MaxNumber ? Config.DrawOrder[Applied - 1] : null, Finished);
    }
}
