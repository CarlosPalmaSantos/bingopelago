using Bingopelago.Core;

namespace Bingopelago.Archipelago;

public enum LinkStatus { Disconnected, Connecting, Connected, Reconnecting }

public sealed record ConnectionSettings(string Host, string Slot, string? Password);

public sealed record LoginInfo(int Team, int Slot, string PlayerName, GameConfig Config);

/// <summary>Public progress of another Bingopelago slot, read from DataStorage.</summary>
public sealed record PeerProgress(int Slot, string Name, int Marked, int MaxNumber, int Applied, int? LastNumber, bool Finished);

/// <summary>What a check gives, and to whom.</summary>
public sealed record Reward(string Item, string Receiver, bool IsMine);

/// <summary>An Archipelago hint about this slot: an item it needs, or an item someone needs from its checks.</summary>
public sealed record HintInfo(
    string Item, string Receiver, bool IsForMe, string Finder, bool IsInMyChecks, long LocationId, string Location, bool IsFound);

/// <summary>Hints known for this slot, and the points it has to ask for more.</summary>
public sealed record HintState(IReadOnlyList<HintInfo> Hints, int Points, int Cost)
{
    public bool CanAsk => Points >= Cost;
}

/// <summary>The server refused the login or sent data this client cannot use. Retrying will not help.</summary>
public sealed class LoginRefusedException(string message) : Exception(message);

/// <summary>
/// One slot's connection. Implemented by the real Archipelago connection and by the in-memory mock.
/// Every event carries the full current value (not a difference), so repeated or late events are harmless.
/// Events are raised one at a time from a background thread.
/// </summary>
public interface IBingoLink : IAsyncDisposable
{
    /// <summary>The status and an optional message for the player.</summary>
    event Action<LinkStatus, string?>? StatusChanged;
    /// <summary>Total number of Bingo Draws received.</summary>
    event Action<int>? DrawsChanged;
    /// <summary>All of this slot's checks known to the server.</summary>
    event Action<IReadOnlyCollection<long>>? ChecksConfirmed;
    /// <summary>Balls called by this slot, from DataStorage.</summary>
    event Action<int>? AppliedChanged;
    event Action<PeerProgress>? PeerChanged;
    event Action<HintState>? HintsChanged;
    event Action<string>? Message;
    /// <summary>A Confetti has just arrived. The only event about a moment: the ones from past sessions are not repeated.</summary>
    event Action? ConfettiReceived;

    /// <summary>Logs in. No other event is raised until <see cref="Start"/>.</summary>
    Task<LoginInfo> ConnectAsync(CancellationToken cancellation = default);

    /// <summary>Starts raising events, beginning with the current state. Reconnects by itself from then on.</summary>
    void Start();

    // None of these throw while disconnected: whatever is lost is sent again after reconnecting.
    void SendChecks(IReadOnlyCollection<long> locations);
    void PublishApplied(int applied);
    void PublishMarks(IReadOnlyCollection<long> locations);
    void SendGoal();

    /// <summary>Spends points to learn where one of this slot's Bingo Draws is. The server chooses which one.</summary>
    void AskHint();

    /// <summary>
    /// Asks what the given checks contain. It creates no hints and sends no checks.
    /// Throws <see cref="IOException"/> when the server cannot be asked now.
    /// </summary>
    Task<IReadOnlyDictionary<long, Reward>> GetRewardsAsync(IReadOnlyCollection<long> locations);
}
