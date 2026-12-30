using Bingopelago.Archipelago;
using Bingopelago.Core;

namespace Bingopelago.Mock;

public sealed record MockOptions(
    int Players = 1, int MaxNumber = 99, GoalType Goal = GoalType.Lines, int GoalLines = 5, bool LineChecks = true,
    int StartingBalls = 5, string Seed = "MOCK");

/// <summary>
/// An Archipelago room in memory: independent slots, items hidden in each other's checks, and a data storage with
/// notifications. It opens no sockets.
/// </summary>
public sealed class MockRoom
{
    private static readonly string[] Names = ["Ana", "Luis", "Marta", "Pau", "Noa", "Iker"];

    private readonly object _gate = new();
    private readonly List<Slot> _slots = [];
    /// <summary>Checks with a draw, from the easiest to reach to the hardest.</summary>
    private readonly List<(int Slot, long Location)> _drawLocations = [];
    private readonly List<(int Slot, long Location)> _hinted = [];
    private readonly Dictionary<(int Slot, long Location), (int Receiver, long Item)> _placements = [];

    public MockRoom(MockOptions options)
    {
        if (options.Players < 1 || options.Players > Names.Length)
            throw new ArgumentOutOfRangeException(nameof(options), $"Players must be between 1 and {Names.Length}.");
        for (var number = 1; number <= options.Players; number++)
        {
            var config = new GameConfig(options.Seed, options.MaxNumber, options.Goal, options.GoalLines, options.LineChecks,
                options.StartingBalls, DrawOrder.Create($"{options.Seed}:{number}:0", options.MaxNumber)).Validated();
            _slots.Add(new Slot(number, Names[number - 1], config));
        }
        PlaceItems(options.Seed);
    }

    public IReadOnlyList<string> PlayerNames => _slots.Select(s => s.Name).ToArray();

    public MockLink CreateLink(string playerName) =>
        new(this, _slots.Find(s => s.Name == playerName)?.Number
                  ?? throw new LoginRefusedException("The slot name did not match any slot on the server."));

    /// <summary>Gives a slot one more Bingo Draw, like a server admin sending an item.</summary>
    public void GiveDraw(string playerName)
    {
        lock (_gate) Deliver(_slots.Find(s => s.Name == playerName)!, "Server");
    }

    internal LoginInfo Login(int slot)
    {
        var s = _slots[slot - 1];
        return new LoginInfo(0, slot, s.Name, s.Config);
    }

    internal void Attach(MockLink link)
    {
        lock (_gate)
        {
            var slot = _slots[link.Slot - 1];
            if (!slot.Links.Contains(link)) slot.Links.Add(link);
            link.RaiseChecks(slot.Checks.ToArray());
            link.RaiseDraws(slot.Draws);
            link.RaiseApplied(slot.Applied);
            foreach (var peer in _slots.Where(s => s != slot)) link.RaisePeer(Progress(peer));
            link.RaiseHints(Hints(slot));
        }
    }

    internal void Detach(MockLink link)
    {
        lock (_gate) _slots[link.Slot - 1].Links.Remove(link);
    }

    internal void Check(int number, IReadOnlyCollection<long> locations)
    {
        lock (_gate)
        {
            var slot = _slots[number - 1];
            var added = locations.Where(id => _placements.ContainsKey((number, id)) && slot.Checks.Add(id)).ToArray();
            if (added.Length == 0) return;
            foreach (var link in slot.Links) link.RaiseChecks(slot.Checks.ToArray());
            foreach (var id in added)
            {
                var (receiver, item) = _placements[(number, id)];
                if (item == Ids.BingoDraw)
                {
                    Deliver(_slots[receiver - 1], slot.Name);
                    continue;
                }
                foreach (var link in _slots[receiver - 1].Links) link.RaiseConfetti();
                Broadcast($"{slot.Name} found their Confetti"); // the mock always leaves confetti with its finder
            }
            NotifyHints();
        }
    }

    internal IReadOnlyDictionary<long, Reward> Scout(int number, IReadOnlyCollection<long> locations) =>
        locations.Where(id => _placements.ContainsKey((number, id))).ToDictionary(id => id, id =>
        {
            var (receiver, item) = _placements[(number, id)];
            return new Reward(item == Ids.BingoDraw ? "Bingo Draw" : "Confetti", _slots[receiver - 1].Name, receiver == number);
        });

    /// <summary>Like the server: one point per check, a cost of 10% of the checks, and the easiest draws first.</summary>
    internal void AskHint(int number)
    {
        lock (_gate)
        {
            var slot = _slots[number - 1];
            var state = Hints(slot);
            if (!state.CanAsk)
            {
                foreach (var link in slot.Links) link.RaiseMessage($"You can't afford the hint. You have {state.Points} points and need at least {state.Cost}.");
                return;
            }
            var hidden = _drawLocations.Where(d => _placements[d].Receiver == number && !_hinted.Contains(d) && !_slots[d.Slot - 1].Checks.Contains(d.Location)).ToArray();
            if (hidden.Length == 0) return;
            _hinted.Add(hidden[0]);
            slot.HintsUsed++;
            Broadcast($"[Hint]: {slot.Name}'s Bingo Draw is at {Ids.LocationName(hidden[0].Location)} in {_slots[hidden[0].Slot - 1].Name}'s World.");
            NotifyHints();
        }
    }

    private void NotifyHints()
    {
        foreach (var slot in _slots)
            foreach (var link in slot.Links) link.RaiseHints(Hints(slot));
    }

    private HintState Hints(Slot slot)
    {
        var cost = Math.Max(1, _placements.Keys.Count(k => k.Slot == slot.Number) / 10);
        var hints = _hinted.Where(h => h.Slot == slot.Number || _placements[h].Receiver == slot.Number).Select(h =>
        {
            var (receiver, finder) = (_slots[_placements[h].Receiver - 1], _slots[h.Slot - 1]);
            return new HintInfo("Bingo Draw", receiver.Name, receiver == slot, finder.Name, finder == slot, h.Location,
                Ids.LocationName(h.Location), finder.Checks.Contains(h.Location));
        }).ToArray();
        return new HintState(hints, slot.Checks.Count - cost * slot.HintsUsed, cost);
    }

    internal void SetApplied(int number, int applied)
    {
        lock (_gate)
        {
            var slot = _slots[number - 1];
            slot.Applied = Math.Max(slot.Applied, applied);
            foreach (var link in slot.Links) link.RaiseApplied(slot.Applied);
            NotifyPeers(slot);
        }
    }

    internal void AddMarks(int number, IReadOnlyCollection<long> locations)
    {
        lock (_gate)
        {
            _slots[number - 1].Marks.UnionWith(locations);
            NotifyPeers(_slots[number - 1]);
        }
    }

    internal void Finish(int number)
    {
        lock (_gate)
        {
            var slot = _slots[number - 1];
            if (slot.Finished) return;
            slot.Finished = true;
            NotifyPeers(slot);
            Broadcast($"{slot.Name} has completed their goal.");
        }
    }

    private void Deliver(Slot receiver, string sender)
    {
        receiver.Draws++;
        foreach (var link in receiver.Links) link.RaiseDraws(receiver.Draws);
        Broadcast(sender == receiver.Name ? $"{sender} found their Bingo Draw" : $"{sender} sent Bingo Draw to {receiver.Name}");
    }

    private void Broadcast(string text)
    {
        foreach (var link in _slots.SelectMany(s => s.Links)) link.RaiseMessage(text);
    }

    private void NotifyPeers(Slot slot)
    {
        foreach (var link in _slots.Where(s => s != slot).SelectMany(s => s.Links)) link.RaisePeer(Progress(slot));
    }

    private static PeerProgress Progress(Slot slot) => new(slot.Number, slot.Name,
        slot.Marks.Count(id => Ids.TryGetNumber(id, out _)), slot.Config.MaxNumber, slot.Applied,
        slot.Applied > 0 ? slot.Config.DrawOrder[slot.Applied - 1] : null, slot.Finished);

    /// <summary>
    /// Hides each draw in a check its owner can already reach. Every draw opens at least one new number, so there is
    /// always a free check for the next one and the room can always be finished.
    /// </summary>
    private void PlaceItems(string seed)
    {
        var random = new Random(BitConverter.ToInt32(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(seed))));
        var balls = _slots.ToDictionary(s => s.Number, s => s.Config.StartingBalls);
        var open = new List<(int, long)>();
        var reached = new HashSet<(int, long)>();
        foreach (var slot in _slots) Open(slot);

        while (_slots.Where(s => balls[s.Number] < s.Config.MaxNumber).ToArray() is { Length: > 0 } waiting)
        {
            var receiver = waiting[random.Next(waiting.Length)];
            var index = random.Next(open.Count);
            _placements[open[index]] = (receiver.Number, Ids.BingoDraw);
            _drawLocations.Add(open[index]);
            open.RemoveAt(index);
            balls[receiver.Number]++;
            Open(receiver);
        }
        foreach (var (slot, location) in open) _placements[(slot, location)] = (slot, Ids.Confetti);

        void Open(Slot slot)
        {
            var called = slot.Config.DrawOrder.Take(balls[slot.Number]).ToHashSet();
            var ids = called.Select(Ids.Number);
            if (slot.Config.LineChecks)
                ids = ids.Concat(BoardLine.ForBoard(slot.Config.MaxNumber).Where(l => l.Numbers.All(called.Contains)).Select(l => l.LocationId));
            foreach (var id in ids)
            {
                if (reached.Add((slot.Number, id))) open.Add((slot.Number, id));
            }
        }
    }

    private sealed class Slot(int number, string name, GameConfig config)
    {
        public int Number { get; } = number;
        public string Name { get; } = name;
        public GameConfig Config { get; } = config;
        public List<MockLink> Links { get; } = [];
        public HashSet<long> Checks { get; } = [];
        public HashSet<long> Marks { get; } = [];
        public int Draws { get; set; }
        public int HintsUsed { get; set; }
        public int Applied { get; set; }
        public bool Finished { get; set; }
    }
}
