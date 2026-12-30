using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using Bingopelago.Core;
using Bingopelago.UI.ViewModels;

namespace Bingopelago.UI.Views;

public sealed partial class MainWindow : Window
{
    public MainWindow() => AvaloniaXamlLoader.Load(this);

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is MainViewModel main) main.ConfettiReceived += this.FindControl<ConfettiOverlay>("Confetti")!.Burst;
    }
}

public sealed partial class ConnectionView : UserControl
{
    public ConnectionView() => AvaloniaXamlLoader.Load(this);

    private async void SaveYaml(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (DataContext is not ConnectionViewModel model || model.CreateYaml() is not { } yaml) return;
        try
        {
            var file = await TopLevel.GetTopLevel(this)!.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save the player file",
                SuggestedFileName = PlayerYaml.FileName(model.YamlName),
                DefaultExtension = "yaml",
                FileTypeChoices = [new FilePickerFileType("Archipelago player file") { Patterns = ["*.yaml"] }],
            });
            if (file is null) return;
            await using (var stream = await file.OpenWriteAsync())
            {
                stream.SetLength(0);
                await stream.WriteAsync(System.Text.Encoding.UTF8.GetBytes(yaml));
            }
            model.YamlSaved(file.Name);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            model.YamlError = $"The file could not be saved. {error.Message}";
        }
    }
}

public sealed partial class GameView : UserControl
{
    private const double NarrowWidth = 640;
    private const double ShortHeight = 560;
    private readonly Grid _root;
    private readonly ScrollViewer _side;
    private readonly Control _log;
    private (bool Narrow, bool Scroll)? _layout;

    public GameView()
    {
        AvaloniaXamlLoader.Load(this);
        _root = this.FindControl<Grid>("Root")!;
        _side = this.FindControl<ScrollViewer>("Side")!;
        _log = this.FindControl<Control>("LogList")!;
        Arrange(false, false);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        var narrow = e.NewSize.Width < NarrowWidth;
        Arrange(narrow, narrow || e.NewSize.Height < ShortHeight);
    }

    private void Arrange(bool narrow, bool scroll)
    {
        if (_layout == (narrow, scroll)) return;
        _layout = (narrow, scroll);
        _root.ColumnDefinitions = new ColumnDefinitions(narrow ? "*" : "*,270");
        _root.RowDefinitions = new RowDefinitions(narrow ? "3*,2*" : "*");
        Grid.SetColumn(_side, narrow ? 0 : 1);
        Grid.SetRow(_side, narrow ? 1 : 0);
        // Without scrolling the log fills the space left. With it, the log needs a size of its own.
        _side.VerticalScrollBarVisibility = scroll ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        _log.Height = scroll ? 160 : double.NaN;
    }
}

/// <summary>The board: ten columns that fill the space available, with text sized to the cells.</summary>
public sealed class BoardPanel : UniformGrid
{
    public BoardPanel() => Columns = Ids.BoardWidth;

    protected override Type StyleKeyOverride => typeof(UniformGrid);

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Children.Clear();
        if (DataContext is not GameViewModel game) return;
        foreach (var number in game.Numbers)
        {
            var button = new Button { DataContext = number, Content = new NumberFace(number), Command = number.MarkCommand };
            button.Classes.Add("number");
            button.BindClass("called", new Binding(nameof(NumberViewModel.IsCalled)), number);
            button.BindClass("sent", new Binding(nameof(NumberViewModel.IsSent)), number);
            button.BindClass("completed", new Binding(nameof(NumberViewModel.IsCompleted)), number);
            button.BindClass("line", new Binding(nameof(NumberViewModel.IsInLine)), number);
            button.BindClass("hinted", new Binding(nameof(NumberViewModel.IsHinted)), number);
            button.Bind(ToolTip.TipProperty, new Binding(nameof(NumberViewModel.Description)));
            button.Bind(Avalonia.Automation.AutomationProperties.NameProperty, new Binding(nameof(NumberViewModel.Description)));
            Children.Add(button);
        }
        ResizeText(Bounds.Size);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        ResizeText(e.NewSize);
    }

    private void ResizeText(Size size)
    {
        if (Children.Count == 0) return;
        var rows = Math.Ceiling(Children.Count / (double)Ids.BoardWidth);
        var cell = Math.Min(size.Width / Ids.BoardWidth, size.Height / rows);
        foreach (var button in Children.OfType<Button>()) ((NumberFace)button.Content!).Resize(cell);
    }
}

/// <summary>A number and, when asked for and there is room, what it gives. The tooltip always has the full text.</summary>
public sealed class NumberFace : StackPanel
{
    private const double MinCellForReward = 46;
    private readonly TextBlock _number;
    private readonly TextBlock _reward;
    private readonly NumberViewModel _model;
    private double _cell;

    public NumberFace(NumberViewModel model)
    {
        _model = model;
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        _number = new TextBlock { Text = model.Number.ToString(), TextAlignment = Avalonia.Media.TextAlignment.Center };
        _reward = new TextBlock
        {
            TextAlignment = Avalonia.Media.TextAlignment.Center, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxLines = 2, FontWeight = Avalonia.Media.FontWeight.Normal, IsVisible = false,
        };
        Children.Add(_number);
        Children.Add(_reward);
        model.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(NumberViewModel.RewardText)) Resize(_cell); };
    }

    public void Resize(double cell)
    {
        _cell = cell;
        var show = _model.RewardText is not null && cell >= MinCellForReward;
        _reward.Text = _model.RewardText;
        _reward.IsVisible = show;
        _reward.FontSize = Math.Clamp(cell * 0.16, 9, 13);
        _reward.MaxWidth = Math.Max(1, cell - 10);
        _number.FontSize = Math.Clamp(cell * (show ? 0.3 : 0.4), 9, 30);
    }
}
