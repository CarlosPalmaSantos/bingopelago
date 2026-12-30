using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Bingopelago.UI;
using Bingopelago.UI.ViewModels;
using Bingopelago.UI.Views;
using Xunit;

namespace Bingopelago.Tests;

public sealed class HeadlessApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia().WithInterFont().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

/// <summary>Drives the real windows without a screen. Set BINGO_SHOTS to a folder to keep the pictures.</summary>
public sealed class UiTests
{
    private static async Task Until(Func<bool> condition, string what)
    {
        for (var end = Environment.TickCount64 + 10000; !condition(); await Task.Delay(15))
            Assert.True(Environment.TickCount64 < end, $"Timed out waiting for: {what}");
    }

    private static void Shot(Window window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        if (Environment.GetEnvironmentVariable("BINGO_SHOTS") is { Length: > 0 } folder) frame.Save(Path.Combine(folder, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }

    [Fact]
    public async Task MockSessionFromStartToLeave()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(HeadlessApp));
        await session.Dispatch(async () =>
        {
            var main = new MainViewModel(LocalStore.InMemory());
            var window = new MainWindow { DataContext = main, Width = 980, Height = 720 };
            window.Show();
            Shot(window, "connection");
            Assert.False(main.Connection.ConnectCommand.CanExecute(null));
            window.GetVisualDescendants().OfType<Expander>().Single(e => e.Name == "YamlExpander").IsExpanded = true;
            Assert.Null(main.Connection.CreateYaml());
            (main.Connection.YamlMaxNumber, main.Connection.YamlExtraDraws) = (100, 10);
            await Task.Delay(400);
            Shot(window, "connection_yaml");
            main.Connection.YamlName = "Ana";
            Assert.Contains("name: 'Ana'", main.Connection.CreateYaml());
            Assert.Null(main.Connection.YamlError);
            Assert.Contains("extra_draws: 10", main.Connection.CreateYaml());
            main.Connection.YamlLineChecks = false; // less room: the form follows
            Assert.Equal(5, main.Connection.YamlExtraDraws);
            main.Connection.YamlGoalLines = 20;
            main.Connection.YamlMaxNumber = 50;
            Assert.Equal(15, main.Connection.YamlGoalLines);
            window.GetVisualDescendants().OfType<Expander>().Single(e => e.Name == "YamlExpander").IsExpanded = false;
            window.GetVisualDescendants().OfType<Expander>().Single(e => e.Name == "MockExpander").IsExpanded = true;
            await Task.Delay(400);
            Shot(window, "connection_mock");

            await main.Connection.StartMockCommand.ExecuteAsync(null);
            var board = main.Game!;
            await Until(() => board.AvailableBalls == 5 && !board.HasPeers, "the first state");

            board.CallAllCommand.Execute(null);
            await Until(() => board.WaitingMarks == 5, "five called balls");
            var buttons = window.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("number")).ToArray();
            Assert.Equal(99, buttons.Length);
            var called = buttons.First(b => b.Classes.Contains("called"));
            called.Command!.Execute(null);
            await Until(() => called.Classes.Contains("completed"), "the button showing its confirmed check");

            board.AutoCall = true;
            for (var round = 0; round < 6; round++)
            {
                board.MarkCalledCommand.Execute(null);
                await Task.Delay(60);
            }
            board.AutoCall = false;
            await Until(() => board.AskHintCommand.CanExecute(null), "enough points for a hint");
            board.AskHintCommand.Execute(null);
            Assert.False(board.AskHintCommand.CanExecute(null)); // a double click must not pay twice
            await Until(() => board.Hints.Count == 1, "the hint");
            var hinted = board.Numbers.Where(n => n.IsHinted).Select(n => n.Number).ToHashSet();
            if (board.Hints[0].Place.StartsWith("Number"))
                Assert.Equal(board.Hints[0].Place, $"Number {board.Numbers.Single(n => n.IsHinted).Number}");
            Shot(window, "game_wide");
            board.AutoCall = true;
            Assert.All(board.Numbers, n => Assert.Equal(hinted.Contains(n.Number) ? "Bingo Draw" : null, n.RewardText));
            board.ShowRewards = true;
            await Until(() => board.Numbers.All(n => n.RewardText is not null), "the rewards");
            Assert.Contains("Gives", board.Numbers[0].Description);
            Shot(window, "game_rewards");
            board.ShowRewards = false;
            Assert.All(board.Numbers, n => Assert.Equal(hinted.Contains(n.Number) ? "Bingo Draw" : null, n.RewardText));
            Assert.All(board.Numbers, n => Assert.DoesNotContain("Gives", n.Description));
            board.ShowRewards = true;
            (window.Width, window.Height) = (380, 640);
            Shot(window, "game_narrow");
            (window.Width, window.Height) = (340, 420);
            Shot(window, "game_minimum");

            (window.Width, window.Height) = (980, 720);
            await Until(() =>
            {
                board.MarkCalledCommand.Execute(null);
                return board.GoalText.StartsWith("Bingo!");
            }, "the goal");
            await Until(() => board.Hints.Count == 0 && !board.Numbers.Any(n => n.IsHinted), "the hint disappearing once found");
            Shot(window, "game_bingo");

            var confetti = window.GetVisualDescendants().OfType<ConfettiOverlay>().Single();
            Assert.False(confetti.IsHitTestVisible);
            Assert.True(confetti.PieceCount > 0, "The confetti found on the way should be falling");
            await Until(() =>
            {
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Dispatcher.UIThread.RunJobs();
                return confetti.PieceCount == 0;
            }, "the confetti to finish");
            confetti.Burst();
            await Task.Delay(1300);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Shot(window, "confetti");

            await main.LeaveCommand.ExecuteAsync(null);
            Assert.False(main.IsPlaying);
            window.Close();
            return 0;
        }, CancellationToken.None);
    }

    [Fact]
    public void PreferencesSurviveARestartAndDamage()
    {
        var path = Path.Combine(Path.GetTempPath(), $"bingo-{Guid.NewGuid():N}.json");
        try
        {
            var store = LocalStore.Open(path);
            store.Data.Host = "localhost:38281";
            store.Data.Boards["k"] = new SavedBoard("Ana", 3, 99, [7], DateTime.UtcNow);
            store.Save();
            var again = LocalStore.Open(path);
            Assert.Equal("localhost:38281", again.Data.Host);
            Assert.Equal([7], again.Data.Boards["k"].Unsent);
            File.WriteAllText(path, "{ broken");
            Assert.NotNull(LocalStore.Open(path).Data);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
