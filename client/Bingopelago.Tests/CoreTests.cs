using System.Text.Json;
using Bingopelago.Core;
using Xunit;

namespace Bingopelago.Tests;

public sealed class CoreTests
{
    private static GameConfig Config(int max = 99, GoalType goal = GoalType.Lines, int lines = 5, bool checks = true, int start = 5) =>
        new("TEST", max, goal, lines, checks, start, DrawOrder.Create("TEST:1:0", max));

    /// <summary>The APWorld's own tests check this same file.</summary>
    [Fact]
    public void MatchesTheApworld()
    {
        using var file = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "test_vectors.json")));
        var root = file.RootElement;
        Assert.Equal(Ids.BingoDraw, root.GetProperty("items").GetProperty("Bingo Draw").GetInt64());
        Assert.Equal(Ids.Confetti, root.GetProperty("items").GetProperty("Confetti").GetInt64());

        var locations = root.GetProperty("locations").EnumerateObject().ToDictionary(p => p.Value.GetInt64(), p => p.Name);
        var ours = Enumerable.Range(1, 100).Select(Ids.Number).Concat(BoardLine.ForBoard(100).Select(l => l.LocationId)).ToArray();
        Assert.Equal(locations.Keys.Order(), ours.Order());
        Assert.All(locations, l => Assert.Equal(l.Value, Ids.LocationName(l.Key)));

        foreach (var item in root.GetProperty("draw_orders").EnumerateArray())
        {
            var max = item.GetProperty("max_number").GetInt32();
            var order = DrawOrder.Create(item.GetProperty("seed_text").GetString()!, max);
            Assert.Equal(item.GetProperty("order").EnumerateArray().Select(n => n.GetInt32()), order);

            var needed = BoardLine.ForBoard(max).ToDictionary(l => Ids.LocationName(l.LocationId), l => l.Numbers.Max(n => Array.IndexOf(order, n) + 1));
            Assert.Equal(item.GetProperty("line_balls").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt32()), needed);
            // The goal is reached with exactly as many balls as the APWorld's logic says.
            foreach (var goal in item.GetProperty("goal_balls").EnumerateObject())
            {
                var game = new BingoGame(new GameConfig("s", max, GoalType.Lines, int.Parse(goal.Name), true, max, order));
                while (!game.GoalReached) game.Mark(game.CallNext()!.Value);
                Assert.Equal(goal.Value.GetInt32(), game.Applied);
            }
        }
    }

    [Fact]
    public void OnlyCalledNumbersCanBeMarkedAndOnlyOnce()
    {
        var game = new BingoGame(Config());
        var first = game.Config.DrawOrder[0];
        Assert.Empty(game.Mark(first));
        Assert.Equal(first, game.CallNext());
        Assert.Equal(NumberState.Called, game.StateOf(first));
        Assert.Equal([Ids.Number(first)], game.Mark(first));
        Assert.Empty(game.Mark(first));
        Assert.Equal(NumberState.Sent, game.StateOf(first));
        game.Confirm([Ids.Number(first)]);
        Assert.Equal(NumberState.Completed, game.StateOf(first));
    }

    [Fact]
    public void BallsRunOutUntilADrawArrives()
    {
        var game = new BingoGame(Config(start: 2));
        Assert.NotNull(game.CallNext());
        Assert.NotNull(game.CallNext());
        Assert.Null(game.CallNext());
        game.SetDraws(1);
        game.SetDraws(1);
        Assert.Equal(1, game.AvailableBalls);
        game.SetDraws(500);
        Assert.Equal(99, game.TotalBalls);
    }

    [Fact]
    public void StoredCounterBeforeItsDrawsDoesNotShowUnownedBalls()
    {
        var game = new BingoGame(Config(start: 5));
        game.MergeApplied(20);
        Assert.Equal(5, game.Applied);
        game.SetDraws(30);
        Assert.Equal(20, game.Applied);
        game.MergeApplied(3);
        Assert.Equal(20, game.Applied);
    }

    [Fact]
    public void LineCheckIsSentOnceEvenWhenTheServerCompletesTheLine()
    {
        var game = new BingoGame(Config());
        Assert.Empty(game.Confirm(Enumerable.Range(1, 9).Select(Ids.Number)));
        Assert.Equal([Ids.Row(1)], game.Confirm([Ids.Number(10)]));
        Assert.Empty(game.Confirm([Ids.Number(10)]));
        var quiet = new BingoGame(Config(checks: false));
        Assert.Empty(quiet.Confirm(Enumerable.Range(1, 10).Select(Ids.Number)));
        Assert.Equal(1, quiet.CompletedLines);
    }

    /// <summary>Set BINGO_YAMLS to a folder to keep the files and generate a game with them.</summary>
    [Fact]
    public void WritesPlayerFiles()
    {
        string[] names = ["Ana", "O'Neil: #1", "yes", "123", "Ñandú {x}", "- a\"b\\c"];
        for (var i = 0; i < names.Length; i++)
        {
            var yaml = PlayerYaml.Create(names[i], 50 + i * 10, i % 2 == 0 ? GoalType.Lines : GoalType.CompleteAll, 15, i % 3 == 0, 1 + i, 1 + i);
            Assert.Contains($"  max_number: {50 + i * 10}\n", yaml);
            if (Environment.GetEnvironmentVariable("BINGO_YAMLS") is { Length: > 0 } folder)
                File.WriteAllText(Path.Combine(folder, PlayerYaml.FileName(names[i])), yaml);
        }
        Assert.Contains("  extra_draws: 10\n", PlayerYaml.Create("Ana", 100, GoalType.CompleteAll, 5, true, 5, 10));
        Assert.Equal(25, PlayerYaml.MaxExtraDraws(100, true, 5));
        Assert.Throws<FormatException>(() => PlayerYaml.Create("Ana", 100, GoalType.Lines, 5, false, 5, 6));
        Assert.Equal("a_b.yaml", PlayerYaml.FileName(" a/b. "));
        Assert.Throws<FormatException>(() => PlayerYaml.Create(" ", 99, GoalType.Lines, 5, true, 5));
        Assert.Throws<FormatException>(() => PlayerYaml.Create("Ana", 50, GoalType.Lines, 16, true, 5));
    }

    [Fact]
    public void RejectsBrokenConfigurations()
    {
        Assert.Throws<FormatException>(() => new BingoGame(Config() with { DrawOrder = Enumerable.Repeat(1, 99).ToArray() }));
        Assert.Throws<FormatException>(() => new BingoGame(Config(max: 50, lines: 16)));
        Assert.Throws<FormatException>(() => new BingoGame(Config() with { MaxNumber = 101 }));
    }
}
