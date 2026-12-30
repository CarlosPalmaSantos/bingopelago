using Bingopelago.Archipelago;
using Bingopelago.Core;
using Bingopelago.Mock;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bingopelago.UI.ViewModels;

public sealed partial class ConnectionViewModel : ObservableObject
{
    private readonly LocalStore _store;
    private readonly Func<ConnectionSettings, CancellationToken, Task> _connect;
    private readonly Func<MockOptions, Task> _startMock;

    public ConnectionViewModel(LocalStore store, Func<ConnectionSettings, CancellationToken, Task> connect, Func<MockOptions, Task> startMock)
    {
        (_store, _connect, _startMock) = (store, connect, startMock);
        Host = store.Data.Host;
        Slot = store.Data.Slot;
        RefreshLastBoard();
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectCommand))]
    public partial string Host { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectCommand))]
    public partial string Slot { get; set; }

    [ObservableProperty] public partial string Password { get; set; } = "";
    [ObservableProperty] public partial string? Error { get; set; }
    [ObservableProperty] public partial string? LastBoard { get; set; }

    [ObservableProperty] public partial decimal? MockMaxNumber { get; set; } = 99;
    [ObservableProperty] public partial decimal? MockStartingBalls { get; set; } = 5;
    [ObservableProperty] public partial decimal? MockGoalLines { get; set; } = 5;
    [ObservableProperty] public partial bool MockCompleteAll { get; set; }

    [ObservableProperty] public partial string YamlName { get; set; } = "";
    [ObservableProperty] public partial decimal? YamlGoalLines { get; set; } = 5;
    [ObservableProperty] public partial bool YamlCompleteAll { get; set; }
    [ObservableProperty] public partial string? YamlError { get; set; }
    [ObservableProperty] public partial string? YamlMessage { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(YamlAvailableLines), nameof(YamlExtraRoom), nameof(YamlDrawsText))]
    public partial decimal? YamlMaxNumber { get; set; } = 99;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(YamlExtraRoom))]
    public partial decimal? YamlStartingBalls { get; set; } = 5;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(YamlExtraRoom))]
    public partial bool YamlLineChecks { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(YamlDrawsText))]
    public partial decimal? YamlExtraDraws { get; set; } = 0;

    public decimal YamlExtraRoom => PlayerYaml.MaxExtraDraws((int)Math.Clamp(YamlMaxNumber ?? 99, Ids.MinNumber, Ids.MaxNumber),
        YamlLineChecks, (int)Math.Clamp(YamlStartingBalls ?? 5, 1, 25));

    public string YamlDrawsText => $"{YamlMaxNumber ?? 99} numbers, {(YamlMaxNumber ?? 99) + (YamlExtraDraws ?? 0)} balls in total";

    /// <summary>Rows and columns of the chosen board, so that the form cannot ask for more lines than there are.</summary>
    public decimal YamlAvailableLines => BoardLine.ForBoard((int)Math.Clamp(YamlMaxNumber ?? 99, Ids.MinNumber, Ids.MaxNumber)).Count;

    partial void OnYamlMaxNumberChanged(decimal? value) => FitYamlOptions();
    partial void OnYamlStartingBallsChanged(decimal? value) => FitYamlOptions();
    partial void OnYamlLineChecksChanged(bool value) => FitYamlOptions();

    /// <summary>Changing one option can leave less room for others.</summary>
    private void FitYamlOptions()
    {
        if (YamlExtraDraws > YamlExtraRoom) YamlExtraDraws = YamlExtraRoom;
        if (YamlGoalLines > YamlAvailableLines) YamlGoalLines = YamlAvailableLines;
    }

    /// <summary>The text of the player file, or null (with <see cref="YamlError"/> set) when something is wrong.</summary>
    public string? CreateYaml()
    {
        (YamlError, YamlMessage) = (null, null);
        try
        {
            return PlayerYaml.Create(YamlName, (int)(YamlMaxNumber ?? 99), YamlCompleteAll ? GoalType.CompleteAll : GoalType.Lines,
                (int)(YamlGoalLines ?? 5), YamlLineChecks, (int)(YamlStartingBalls ?? 5), (int)(YamlExtraDraws ?? 0));
        }
        catch (FormatException e)
        {
            YamlError = e.Message;
            return null;
        }
    }

    public void YamlSaved(string fileName)
    {
        YamlMessage = $"Saved {fileName}. Put it in Archipelago's Players folder and generate the game.";
        Slot = YamlName.Trim(); // the name to connect with later
    }

    private bool CanConnect => !string.IsNullOrWhiteSpace(Host) && !string.IsNullOrWhiteSpace(Slot);

    public void RefreshLastBoard()
    {
        var last = _store.Data.Boards.Values.MaxBy(b => b.SavedAt);
        LastBoard = last is null ? null : $"Last game: {last.Slot}, {last.Marked} of {last.MaxNumber} marked";
    }

    [RelayCommand(CanExecute = nameof(CanConnect), IncludeCancelCommand = true)]
    private async Task ConnectAsync(CancellationToken cancellation)
    {
        Error = null;
        try
        {
            await _connect(new ConnectionSettings(Host, Slot, Password), cancellation);
            (_store.Data.Host, _store.Data.Slot) = (Host.Trim(), Slot.Trim());
            _store.Save();
            Password = "";
        }
        catch (OperationCanceledException)
        {
            // The player pressed Cancel.
        }
        catch (Exception e) when (e is LoginRefusedException or IOException)
        {
            Error = e.Message;
        }
    }

    [RelayCommand]
    private async Task StartMockAsync()
    {
        Error = null;
        try
        {
            await _startMock(new MockOptions(
                Players: 1, (int)(MockMaxNumber ?? 99),
                MockCompleteAll ? GoalType.CompleteAll : GoalType.Lines, (int)(MockGoalLines ?? 5),
                StartingBalls: (int)(MockStartingBalls ?? 5), Seed: $"MOCK{Random.Shared.Next(100000)}"));
        }
        catch (FormatException e)
        {
            Error = e.Message;
        }
    }
}
