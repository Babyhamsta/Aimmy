using InputLogic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Aimmy2.UILibrary;

public partial class SensitivityCurveEditor : UserControl
{
    private const double Inset = 9;
    private const string Hint = "Click to add · Drag to move · Right-click to remove";
    private SensitivityCurve _curve = SensitivityCurve.Flat;
    private int _selectedIndex;
    private bool _distanceEdited, _sensitivityEdited;
    private Vector _grabOffset;

    internal event Action<SensitivityCurve>? CurveEdited;
    internal SensitivityCurve Curve => _curve;
    internal Func<float> GetFovRadius { get; set; } = () => 1;
    internal double FlatSensitivity { get; set; } = SensitivityCurve.DefaultSensitivity;

    public SensitivityCurveEditor()
    {
        InitializeComponent();
        SelectPoint(0);
        Readout.Text = Hint;
    }

    internal void LoadCurve(SensitivityCurve curve)
    {
        EndDrag();
        _curve = curve;
        DrawCurve();
        SelectPoint(0);
        Readout.Text = Hint;
    }

    private double PlotWidth => Math.Max(1, Graph.ActualWidth - 2 * Inset);
    private double PlotHeight => Math.Max(1, Graph.ActualHeight - 2 * Inset);
    private const double Range = SensitivityCurve.Maximum - SensitivityCurve.Minimum;

    private Point ToScreen(CurvePoint p) =>
        new(Inset + p.X * PlotWidth, Inset + (SensitivityCurve.Maximum - p.Y) / Range * PlotHeight);

    private CurvePoint FromScreen(Point p) => new(Math.Clamp((p.X - Inset) / PlotWidth, 0, 1),
        SensitivityCurve.Maximum - Math.Clamp((p.Y - Inset) / PlotHeight, 0, 1) * Range);

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        GridLines.Children.Clear();
        for (int i = 0; i <= 4; i++)
        {
            double x = Inset + PlotWidth * i / 4, y = Inset + PlotHeight * i / 4;
            AddLine(x, Inset, x, Inset + PlotHeight);
            AddLine(Inset, y, Inset + PlotWidth, y);
        }
        DrawCurve();
        PositionRing();
    }

    private void AddLine(double x1, double y1, double x2, double y2) =>
        GridLines.Children.Add(new Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2,
            Stroke = Brushes.White, Opacity = .10 });

    private void DrawCurve()
    {
        var line = new PointCollection(SensitivityCurve.Intervals + 1);
        for (int i = 0; i <= SensitivityCurve.Intervals; i++)
        {
            float x = (float)i / SensitivityCurve.Intervals;
            line.Add(ToScreen(new(x, _curve.Evaluate(x))));
        }
        ResponseLine.Points = line;
        var area = new PointCollection(line) { ToScreen(new(1, SensitivityCurve.Minimum)), ToScreen(new(0, SensitivityCurve.Minimum)) };
        Area.Points = area;

        Handles.Children.Clear();
        foreach (var point in _curve.Points)
        {
            var center = ToScreen(point);
            var handle = new Ellipse { Width = 9, Height = 9, Stroke = Brushes.White, StrokeThickness = 1.5 };
            handle.SetResourceReference(Shape.FillProperty, "ThemeColor");
            Canvas.SetLeft(handle, center.X - 4.5);
            Canvas.SetTop(handle, center.Y - 4.5);
            Handles.Children.Add(handle);
        }
    }

    private int HitHandle(Point mouse)
    {
        double nearest = 9 * 9;
        int hit = -1;
        for (int i = 0; i < _curve.Points.Length; i++)
        {
            double distance = (ToScreen(_curve.Points[i]) - mouse).LengthSquared;
            if (distance <= nearest) { nearest = distance; hit = i; }
        }
        return hit;
    }

    internal void SelectPoint(int index)
    {
        _selectedIndex = index;
        PositionRing();
        RefreshInputs();
    }

    private void PositionRing()
    {
        var center = ToScreen(_curve.Points[_selectedIndex]);
        Canvas.SetLeft(SelectionRing, center.X - SelectionRing.Width / 2);
        Canvas.SetTop(SelectionRing, center.Y - SelectionRing.Height / 2);
    }

    private void RefreshInputs()
    {
        var points = _curve.Points;
        var point = points[_selectedIndex];
        PointNumber.Text = $"Pt {_selectedIndex + 1}/{points.Length}";
        DistanceInput.IsReadOnly = _selectedIndex == 0 || _selectedIndex == points.Length - 1;
        DistanceInput.Text = (point.X * 100).ToString("0.####", CultureInfo.CurrentCulture);
        SensitivityInput.Text = point.Y.ToString("F2", CultureInfo.CurrentCulture);
        _distanceEdited = _sensitivityEdited = false;
    }

    private void OnLeftDown(object sender, MouseButtonEventArgs e)
    {
        Graph.Focus(); // Commit the previous point's pending text before changing selection.
        var mouse = e.GetPosition(Graph);
        int index = HitHandle(mouse);
        if (index < 0)
        {
            var point = FromScreen(mouse);
            var points = _curve.Points;
            if (points.Length >= SensitivityCurve.MaxPoints || point.X <= 0 || point.X >= 1) return;
            index = 1;
            while (points[index].X < point.X) index++;
            if (points[index].X == point.X) return;
            Commit(new(points.Insert(index, point)), index);
        }
        else SelectPoint(index);
        if (Graph.CaptureMouse())
            _grabOffset = mouse - ToScreen(_curve.Points[index]);
        ShowPoint(_curve.Points[index]);
        e.Handled = true;
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        var mouse = e.GetPosition(Graph);
        if (Graph.IsMouseCaptured)
        {
            if (e.LeftButton != MouseButtonState.Pressed) { EndDrag(); return; }
            UpdateSelectedPoint(FromScreen(mouse - _grabOffset));
            return;
        }
        int hit = HitHandle(mouse);
        Graph.Cursor = hit >= 0 ? Cursors.Hand : Cursors.Cross;
        double distance = FromScreen(mouse).X;
        ShowPoint(hit >= 0 ? _curve.Points[hit] : new(distance, _curve.Evaluate((float)distance)));
    }

    private void OnRightDown(object sender, MouseButtonEventArgs e)
    {
        int index = HitHandle(e.GetPosition(Graph));
        if (index < 0) return;
        Graph.Focus();
        EndDrag();
        if (index == 0 || index == _curve.Points.Length - 1)
            SelectPoint(index);
        else
            Commit(new(_curve.Points.RemoveAt(index)), index);
        Readout.Text = Hint;
        e.Handled = true;
    }

    private void ShowPoint(CurvePoint point) =>
        Readout.Text = $"Distance {point.X:P0} (≈{point.X * GetFovRadius():F0} px) · Effective Sens {point.Y:0.###}";

    private void Commit(SensitivityCurve curve, int selectedIndex)
    {
        _curve = curve;
        DrawCurve();
        SelectPoint(selectedIndex);
        CurveEdited?.Invoke(curve);
    }

    private void UpdateSelectedPoint(CurvePoint requested)
    {
        var points = _curve.Points;
        var current = points[_selectedIndex];
        double x = current.X;
        if (_selectedIndex > 0 && _selectedIndex < points.Length - 1)
        {
            double left = points[_selectedIndex - 1].X, right = points[_selectedIndex + 1].X;
            // Keep a visible 0.0001% separation when an edit crosses a neighbor.
            double gap = Math.Min(.000001, (right - left) / 2);
            x = requested.X <= left ? Math.Max(Math.BitIncrement(left), left + gap)
                : requested.X >= right ? Math.Min(Math.BitDecrement(right), right - gap) : requested.X;
        }
        var updated = new CurvePoint(x, Math.Clamp(requested.Y, SensitivityCurve.Minimum, SensitivityCurve.Maximum));
        if (updated != current) Commit(new(points.SetItem(_selectedIndex, updated)), _selectedIndex);
        else RefreshInputs();
        ShowPoint(updated);
    }

    private void OnManualTextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender == DistanceInput) _distanceEdited = true;
        else _sensitivityEdited = true;
    }

    private static bool TryNumber(string text, out double value) =>
        (double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value) ||
         double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) && double.IsFinite(value);

    private void CommitInputs()
    {
        if (!IsHitTestVisible || (!_distanceEdited && !_sensitivityEdited)) return;
        var point = _curve.Points[_selectedIndex];
        if (_distanceEdited && !DistanceInput.IsReadOnly && TryNumber(DistanceInput.Text, out double percent))
            point = point with { X = percent / 100 };
        if (_sensitivityEdited && TryNumber(SensitivityInput.Text, out double sensitivity))
            point = point with { Y = sensitivity };
        UpdateSelectedPoint(point);
    }

    private void OnManualKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        CommitInputs();
        e.Handled = true;
    }

    private void OnManualLostFocus(object sender, KeyboardFocusChangedEventArgs e) => CommitInputs();
    private void OnSetPoint(object sender, RoutedEventArgs e) => CommitInputs();

    private void OnPreset(object sender, RoutedEventArgs e)
    {
        if (!IsHitTestVisible || e.Source is not Button button) return;
        EndDrag();
        Commit(button.Content switch
        {
            "Flat" => new([new(0, FlatSensitivity), new(1, FlatSensitivity)]),
            "Precision" => SensitivityCurve.PrecisionClose,
            "Snappy" => SensitivityCurve.SnappyClose,
            "S-Curve" => SensitivityCurve.SCurve,
            "Deadzone" => SensitivityCurve.DeadzoneRamp,
            _ => SensitivityCurve.Flat
        }, 0);
        Readout.Text = Hint;
    }

    private void EndDrag()
    {
        if (Graph.IsMouseCaptured) Graph.ReleaseMouseCapture();
    }

    private void OnLeftUp(object sender, MouseButtonEventArgs e) => EndDrag();
    private void OnLeave(object sender, MouseEventArgs e) { if (!Graph.IsMouseCaptured) Readout.Text = Hint; }
    private void OnInteractionStateChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!IsVisible || !IsEnabled || !IsHitTestVisible)
        {
            EndDrag();
            if (!IsHitTestVisible) RefreshInputs();
            Readout.Text = Hint;
        }
    }
}
