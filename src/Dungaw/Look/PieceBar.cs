using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Dungaw.Transfers;

namespace Dungaw.Look;

/// A download's progress as its pieces: a quiet groove the length of the file,
/// and in it each connection's piece filling from where it starts, so the
/// connections show working side by side. Each fill grows smoothly on the
/// composition thread between updates; a paused download's fills dim.
public sealed partial class PieceBar : Grid
{
    const double Thickness = 3;
    static readonly TimeSpan Glide = TimeSpan.FromMilliseconds(300);

    readonly Rectangle _groove = new() { RadiusX = Thickness / 2, RadiusY = Thickness / 2 };
    readonly Canvas _fills = new() { IsHitTestVisible = false };
    // By where each piece starts, which never changes while it runs.
    readonly Dictionary<long, Rectangle> _shown = [];
    IReadOnlyList<PieceView>? _pieces;

    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(PieceBar), new PropertyMetadata(null, (o, _) => ((PieceBar)o).Paint()));
    public static readonly DependencyProperty GrooveProperty = DependencyProperty.Register(
        nameof(Groove), typeof(Brush), typeof(PieceBar), new PropertyMetadata(null, (o, _) => ((PieceBar)o).Paint()));
    public static readonly DependencyProperty IsPausedProperty = DependencyProperty.Register(
        nameof(IsPaused), typeof(bool), typeof(PieceBar), new PropertyMetadata(false, (o, _) => ((PieceBar)o).Dim()));

    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush? Groove { get => (Brush?)GetValue(GrooveProperty); set => SetValue(GrooveProperty, value); }
    public bool IsPaused { get => (bool)GetValue(IsPausedProperty); set => SetValue(IsPausedProperty, value); }

    public IReadOnlyList<PieceView>? Pieces
    {
        get => _pieces;
        set { _pieces = value; Place(); }
    }

    public PieceBar()
    {
        Height = Thickness;
        Children.Add(_groove);
        Children.Add(_fills);
        if (Motion.On) _fills.OpacityTransition = new ScalarTransition { Duration = Glide };
        // Nothing outside the groove, and its rounded ends kept.
        CornerRadius = new CornerRadius(Thickness / 2);
        SizeChanged += (_, _) =>
        {
            Clip = new RectangleGeometry { Rect = new(0, 0, ActualWidth, ActualHeight) };
            Place();
        };
    }

    void Paint()
    {
        _groove.Fill = Groove;
        foreach (var fill in _shown.Values) fill.Fill = Fill;
    }

    void Dim() => _fills.Opacity = IsPaused ? 0.4 : 1;

    /// Each piece's fill as wide as the bar, at the piece's start, scaled to what's
    /// written: a split, which moves a piece's end, leaves its fill as it was.
    void Place()
    {
        double width = ActualWidth;
        if (_pieces is not { Count: > 0 } pieces || width <= 0)
        {
            if (_pieces is null or { Count: 0 }) Clear();
            return;
        }
        long size = pieces[^1].End;
        if (size <= 0) return;
        double perByte = width / size;
        var seen = new HashSet<long>();
        foreach (var piece in pieces)
        {
            seen.Add(piece.Start);
            if (!_shown.TryGetValue(piece.Start, out var fill))
            {
                fill = new Rectangle
                {
                    Height = Thickness, Fill = Fill,
                    Scale = new Vector3(0, 1, 1),
                };
                if (Motion.On) fill.ScaleTransition = new Vector3Transition { Duration = Glide };
                _shown[piece.Start] = fill;
                _fills.Children.Add(fill);
            }
            fill.Width = width;
            Canvas.SetLeft(fill, piece.Start * perByte);
            float part = (float)Math.Clamp((piece.Written - piece.Start) * perByte / width, 0, 1);
            fill.Scale = new Vector3(part, 1, 1);
        }
        foreach (var gone in _shown.Keys.Where(k => !seen.Contains(k)).ToList())
        {
            _fills.Children.Remove(_shown[gone]);
            _shown.Remove(gone);
        }
    }

    void Clear()
    {
        _fills.Children.Clear();
        _shown.Clear();
    }
}
