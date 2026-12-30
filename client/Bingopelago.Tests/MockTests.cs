using Bingopelago.Archipelago;
using Bingopelago.Core;
using Bingopelago.Mock;
using Xunit;

namespace Bingopelago.Tests;

public sealed class MockTests
{
    internal static async Task Until(Func<bool> condition, string what, int seconds = 15)
    {
        for (var end = Environment.TickCount64 + seconds * 1000; !condition(); await Task.Delay(15))
            Assert.True(Environment.TickCount64 < end, $"Timed out waiting for: {what}");
    }

    private static T Get<T>(BingoController c, Func<BingoGame, T> read) => c.Read((game, _) => read(game));

    private static async Task<(MockRoom, MockLink[], BingoController[])> Open(MockOptions options)
    {
        var room = new MockRoom(options);
        var links = room.PlayerNames.Select(room.CreateLink).ToArray();
        var players = await Task.WhenAll(links.Select(l => BingoController.ConnectAsync(l)));
        foreach (var player in players) player.Start();
        return (room, links, players);
    }

    [Theory]
    [InlineData(1, GoalType.CompleteAll, 99, 1)]
    [InlineData(4, GoalType.CompleteAll, 100, 5)]
    [InlineData(3, GoalType.Lines, 55, 3)]
    public async Task EveryPlayerCanFinish(int count, GoalType goal, int max, int start)
    {
        var (_, _, players) = await Open(new MockOptions(count, max, goal, 6, StartingBalls: start, Seed: $"finish{count}"));
        foreach (var player in players) player.AutoCall = true;
        await Until(() =>
        {
            foreach (var player in players) player.MarkAllCalled();
            return players.All(p => p.Read((game, peers) => game.GoalReached && peers.Count == count - 1 && peers.All(x => x.Finished)));
        }, "everyone finishing");
        foreach (var player in players) await player.DisposeAsync();
    }

    [Fact]
    public async Task SlotsAreIndependent()
    {
        var (room, _, players) = await Open(new MockOptions(2));
        await Until(() => players.All(p => Get(p, g => g.AvailableBalls == 5)), "starting balls");
        room.GiveDraw("Ana");
        await Until(() => Get(players[0], g => g.AvailableBalls) == 6, "Ana's draw");
        players[0].CallNext();
        await Until(() => players[1].Read((_, peers) => peers.Single().Applied == 1), "Luis seeing Ana's ball");
        Assert.Equal(5, Get(players[1], g => g.AvailableBalls));
        Assert.Equal(0, Get(players[1], g => g.Applied));
        Assert.NotEqual(players[0].Login.Config.DrawOrder, players[1].Login.Config.DrawOrder);
        foreach (var player in players) await player.DisposeAsync();
    }

    [Fact]
    public async Task WorkDoneOfflineIsSentAfterReconnecting()
    {
        var (_, links, players) = await Open(new MockOptions(2));
        var ana = players[0];
        await Until(() => Get(ana, g => g.AvailableBalls == 5), "starting balls");
        var drop = links[0].DropConnectionAsync(TimeSpan.FromMilliseconds(300));
        await Until(() => ana.Status == LinkStatus.Reconnecting, "the drop");
        ana.CallAll();
        ana.MarkAllCalled();
        Assert.Equal(5, Get(ana, g => g.PendingChecks.Count));
        await drop;
        await Until(() => Get(ana, g => g.PendingChecks.Count) == 0, "confirmation");
        await Until(() => players[1].Read((_, peers) => peers.Single() is { Applied: 5, Marked: 5 }), "Luis seeing the progress");
        foreach (var player in players) await player.DisposeAsync();
    }

    [Fact]
    public async Task ReopeningTheSameSlotRestoresItsState()
    {
        var (room, _, players) = await Open(new MockOptions(1));
        await Until(() => Get(players[0], g => g.AvailableBalls == 5), "starting balls");
        players[0].CallNext();
        players[0].CallNext();
        players[0].Mark(Get(players[0], g => g.LastCalled!.Value));
        await Until(() => Get(players[0], g => g.PendingChecks.Count == 0), "confirmation");
        await players[0].DisposeAsync();

        var again = await BingoController.ConnectAsync(room.CreateLink("Ana"));
        again.Start();
        await Until(() => Get(again, g => g.Applied == 2 && g.MarkedNumbers == 1), "restored state");
        await again.DisposeAsync();
    }
}
