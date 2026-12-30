using System.Diagnostics;
using System.Net.Sockets;
using Bingopelago.Archipelago;
using Xunit;

namespace Bingopelago.Tests;

/// <summary>
/// Plays a generated seed on a real Archipelago server on this machine. Skipped unless these are set:
/// BINGO_AP_DIR (Archipelago source), BINGO_AP_PYTHON, BINGO_AP_SEED (the generated zip) and BINGO_AP_SLOTS (a,b,c).
/// </summary>
public sealed class RealServerTests
{
    private const int Port = 38399;

    private static Process StartServer(string seed)
    {
        var info = new ProcessStartInfo(Env("BINGO_AP_PYTHON")!)
        {
            WorkingDirectory = Env("BINGO_AP_DIR"), RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (var argument in new[] { "MultiServer.py", "--host", "127.0.0.1", "--port", $"{Port}", seed })
            info.ArgumentList.Add(argument);
        info.Environment["SKIP_REQUIREMENTS_UPDATE"] = "1";
        var process = Process.Start(info)!;
        process.OutputDataReceived += (_, _) => { };
        process.ErrorDataReceived += (_, e) => { if (e.Data?.Contains("Error") == true) Console.WriteLine(e.Data); };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return process;
    }

    private static string? Env(string name) => Environment.GetEnvironmentVariable(name);

    private static async Task WaitForPort(Process server)
    {
        for (var end = Environment.TickCount64 + 40000; ; await Task.Delay(100))
        {
            Assert.False(server.HasExited, "The server closed while starting");
            Assert.True(Environment.TickCount64 < end, "The server did not start");
            try
            {
                using var client = new TcpClient();
                await client.ConnectAsync("127.0.0.1", Port);
                return;
            }
            catch (SocketException)
            {
                // Not listening yet.
            }
        }
    }

    [Fact]
    public async Task EverySlotFinishesEvenIfTheServerCrashes()
    {
        if (Env("BINGO_AP_DIR") is null) return;
        var host = $"ws://127.0.0.1:{Port}";
        // Archipelago keeps the save next to the seed, so a fresh copy is what makes this a new game.
        var folder = Directory.CreateTempSubdirectory("bingo-");
        var seed = Path.Combine(folder.FullName, "seed.zip");
        File.Copy(Env("BINGO_AP_SEED")!, seed);
        var server = StartServer(seed);
        var players = new List<BingoController>();
        var confetti = 0;
        try
        {
            await WaitForPort(server);
            await using (var wrong = new ArchipelagoLink(new ConnectionSettings(host, "Nobody", null)))
                await Assert.ThrowsAsync<LoginRefusedException>(() => wrong.ConnectAsync());

            foreach (var slot in Env("BINGO_AP_SLOTS")!.Split(','))
            {
                var player = await BingoController.ConnectAsync(new ArchipelagoLink(new ConnectionSettings(host, slot, null)));
                Assert.Equal(slot, player.Login.PlayerName);
                player.ConfettiReceived += () => Interlocked.Increment(ref confetti);
                player.Start();
                players.Add(player);
            }
            await MockTests.Until(() => players.All(p => p.Read((g, peers) => g.AvailableBalls > 0 && peers.Count == players.Count - 1)), "first state");

            Assert.All(players, p => Assert.Equal(0, p.Read((g, _) => g.MarkedNumbers + g.Applied)));

            // Asking for the rewards must not check, hint or give anything.
            foreach (var player in players)
            {
                var rewards = await player.GetRewardsAsync();
                Assert.Equal(player.Login.Config.MaxNumber, rewards.Count);
                Assert.All(rewards.Values, r => Assert.True(r.Item is "Bingo Draw" or "Confetti"));
                Assert.All(rewards.Values, r => Assert.Equal(r.Receiver == player.Login.PlayerName, r.IsMine));
            }
            Assert.All(players, p => Assert.Equal(0, p.Read((g, _) => g.MarkedNumbers + g.DrawsReceived)));

            // Play a little, then kill the server without letting it save.
            players[0].CallAll();
            players[0].MarkAllCalled();
            var marked = players[0].Read((g, _) => g.MarkedNumbers);
            await MockTests.Until(() => players[0].Read((g, _) => g.PendingChecks.Count == 0), "checks confirmed");
            await MockTests.Until(() => players[1].Read((_, peers) => peers.Any(p => p.Name == players[0].Login.PlayerName && p.Marked == marked)), "progress seen live by another slot");
            server.Kill(entireProcessTree: true);
            await server.WaitForExitAsync();
            await MockTests.Until(() => players.All(p => p.Status == LinkStatus.Reconnecting), "everyone noticing");
            players[1].CallAll();
            players[1].MarkAllCalled();
            server = StartServer(seed);
            await MockTests.Until(() => players.All(p => p.Status == LinkStatus.Connected), "everyone reconnecting", 60);
            await MockTests.Until(() => players[1].Read((g, _) => g.PendingChecks.Count == 0), "offline marks confirmed");

            // Close one slot and open it again: everything comes back from the server.
            var before = players[0].Read((g, _) => (g.Applied, g.MarkedNumbers));
            var name = players[0].Login.PlayerName;
            await players[0].DisposeAsync();
            players[0] = await BingoController.ConnectAsync(new ArchipelagoLink(new ConnectionSettings(host, name, null)));
            var replayed = 0;
            players[0].ConfettiReceived += () => Interlocked.Increment(ref replayed);
            players[0].Start();
            await MockTests.Until(() => players[0].Read((g, _) => (g.Applied, g.MarkedNumbers)) == before, "state restored");
            await Task.Delay(300);
            Assert.Equal(0, replayed); // old confetti is not celebrated again

            foreach (var player in players) player.AutoCall = true;
            await MockTests.Until(() =>
            {
                foreach (var player in players) player.MarkAllCalled();
                return players.All(p => p.Read((g, peers) => g.GoalReached && peers.All(x => x.Finished)));
            }, "everyone finishing", 60);
            Assert.True(confetti + replayed > 0, "Some confetti should have been celebrated");
        }
        finally
        {
            foreach (var player in players) await player.DisposeAsync();
            if (!server.HasExited) server.Kill(entireProcessTree: true);
            folder.Delete(recursive: true);
        }
    }
}
