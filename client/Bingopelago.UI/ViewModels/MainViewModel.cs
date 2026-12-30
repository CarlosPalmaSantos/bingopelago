using Bingopelago.Archipelago;
using Bingopelago.Mock;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bingopelago.UI.ViewModels;

/// <summary>Shows the connection screen, or the board of the one player using the app.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly LocalStore _store;

    public MainViewModel(LocalStore store)
    {
        _store = store;
        Connection = new ConnectionViewModel(store, ConnectAsync, StartMockAsync);
    }

    public ConnectionViewModel Connection { get; }
    public event Action? ConfettiReceived;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPlaying))]
    public partial GameViewModel? Game { get; set; }

    public bool IsPlaying => Game is not null;

    [RelayCommand]
    private async Task LeaveAsync()
    {
        if (Game is not { } game) return;
        Game = null;
        await game.CloseAsync();
        Connection.RefreshLastBoard();
    }

    public void Shutdown()
    {
        _store.Save();
        if (Game is { } game) Task.Run(game.CloseAsync).Wait(TimeSpan.FromSeconds(3));
    }

    private async Task ConnectAsync(ConnectionSettings settings, CancellationToken cancellation)
    {
        var link = new ArchipelagoLink(settings);
        try
        {
            var controller = await BingoController.ConnectAsync(link, cancellation);
            Open(new GameViewModel(controller, _store, mock: null));
        }
        catch
        {
            await link.DisposeAsync();
            throw;
        }
    }

    private async Task StartMockAsync(MockOptions options)
    {
        var room = new MockRoom(options);
        var player = room.PlayerNames[0];
        var link = room.CreateLink(player);
        Open(new GameViewModel(await BingoController.ConnectAsync(link), LocalStore.InMemory(), new MockControls(room, link, player)));
    }

    private void Open(GameViewModel game)
    {
        game.ConfettiReceived += () => ConfettiReceived?.Invoke();
        Game = game;
        game.Start();
    }
}
