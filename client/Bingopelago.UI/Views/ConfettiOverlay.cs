using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Bingopelago.UI.Views;

/// <summary>Paper falling over the whole window. It never takes clicks and only draws while there is something to show.</summary>
public sealed class ConfettiOverlay : Control
{
    private const int PiecesPerBurst = 90;
    private const int MaxPieces = 360; // many checks at once must not slow the window down
    private const double Seconds = 3.2;
    private const double FadeSeconds = 0.7;
    private const double Gravity = 0.16; // window heights per second squared

    private static readonly IBrush[] Colors = new[] { "#f38ba8", "#fab387", "#f9e2af", "#a6e3a1", "#89b4fa", "#cba6f7", "#f5c2e7", "#94e2d5" }
        .Select(IBrush (c) => new SolidColorBrush(Color.Parse(c)).ToImmutable()).ToArray();

    private readonly List<Piece> _pieces = [];
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private bool _animating;

    public ConfettiOverlay()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
    }

    public int PieceCount => _pieces.Count;

    public void Burst()
    {
        var now = _clock.Elapsed.TotalSeconds;
        var random = Random.Shared;
        for (var i = 0; i < PiecesPerBurst && _pieces.Count < MaxPieces; i++)
        {
            _pieces.Add(new Piece(
                Start: now + random.NextDouble() * 0.5,
                X: random.NextDouble(),
                Speed: 0.22 + random.NextDouble() * 0.3,
                Sway: 8 + random.NextDouble() * 22,
                Phase: random.NextDouble() * Math.Tau,
                Spin: (random.NextDouble() - 0.5) * 9,
                Size: 6 + random.NextDouble() * 6,
                Brush: Colors[random.Next(Colors.Length)]));
        }
        if (!_animating) NextFrame();
    }

    public override void Render(DrawingContext context)
    {
        var now = _clock.Elapsed.TotalSeconds;
        foreach (var piece in _pieces)
        {
            var age = now - piece.Start;
            if (age < 0 || age > Seconds) continue;
            var x = piece.X * Bounds.Width + Math.Sin(age * 2.6 + piece.Phase) * piece.Sway;
            var y = -14 + (piece.Speed * age + Gravity * age * age / 2) * Bounds.Height;
            // Narrowing the paper as it turns makes it look like it flips in the air.
            var width = piece.Size * (0.25 + 0.75 * Math.Abs(Math.Cos(age * 4 + piece.Phase)));
            using (context.PushTransform(Matrix.CreateRotation(piece.Phase + age * piece.Spin) * Matrix.CreateTranslation(x, y)))
            using (context.PushOpacity(Math.Clamp((Seconds - age) / FadeSeconds, 0, 1)))
                context.FillRectangle(piece.Brush, new Rect(-width / 2, -piece.Size * 0.3, width, piece.Size * 0.6), 1);
        }
    }

    private void NextFrame()
    {
        _animating = TopLevel.GetTopLevel(this) is not null;
        if (!_animating)
        {
            _pieces.Clear();
            return;
        }
        TopLevel.GetTopLevel(this)!.RequestAnimationFrame(_ =>
        {
            var now = _clock.Elapsed.TotalSeconds;
            _pieces.RemoveAll(p => now - p.Start > Seconds);
            InvalidateVisual();
            if (_pieces.Count > 0) NextFrame();
            else _animating = false;
        });
    }

    private sealed record Piece(double Start, double X, double Speed, double Sway, double Phase, double Spin, double Size, IBrush Brush);
}
