// -----------------------------------------------------------------------
// <copyright file="MainWindow.ChartComparison.cs" company="MonzoManager">
// Copyright (c) MonzoManager. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.System;

namespace MonzoManager;

public sealed partial class MainWindow
{
    private int? _comparisonAnchor;
    private int? _comparisonEnd;
    private uint? _comparisonPointer;
    private Canvas? _comparisonOverlay;

    private int NearestChartPoint(double x)
    {
        int index = 0;
        for (int i = 1; i < _chartPoints.Count; i++)
        {
            if (Math.Abs(x - _chartPoints[i].X) < Math.Abs(x - _chartPoints[index].X))
            {
                index = i;
            }
        }
        return index;
    }

    private void NetWorthChartCanvas_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_chartPoints.Count == 0 || !e.GetCurrentPoint(NetWorthChartCanvas).Properties.IsLeftButtonPressed)
        {
            return;
        }
        NetWorthChartFocus.Focus(FocusState.Pointer);
        if (!NetWorthChartCanvas.CapturePointer(e.Pointer))
        {
            return;
        }
        _comparisonPointer = e.Pointer.PointerId;
        _comparisonAnchor = _comparisonEnd = NearestChartPoint(e.GetCurrentPoint(NetWorthChartCanvas).Position.X);
        UpdateChartComparison();
        e.Handled = true;
    }

    private void NetWorthChartCanvas_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_comparisonPointer != e.Pointer.PointerId)
        {
            return;
        }
        _comparisonEnd = NearestChartPoint(e.GetCurrentPoint(NetWorthChartCanvas).Position.X);
        UpdateChartComparison();
        _comparisonPointer = null;
        NetWorthChartCanvas.ReleasePointerCapture(e.Pointer);
        e.Handled = true;
    }

    private void NetWorthChartCanvas_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        _comparisonPointer = null;
    }

    private void ClearChartComparison_Click(object sender, RoutedEventArgs e) => ClearChartComparison();

    private void ClearChartComparison()
    {
        _comparisonPointer = null;
        NetWorthChartCanvas.ReleasePointerCaptures();
        _comparisonAnchor = _comparisonEnd = null;
        _comparisonOverlay?.Children.Clear();
        ChartComparison.Visibility = Visibility.Collapsed;
    }

    private bool CompareChartKey(VirtualKey key, bool extend)
    {
        if (key == VirtualKey.Escape)
        {
            ClearChartComparison();
            return true;
        }
        if (!extend || _chartPoints.Count == 0
            || key is not (VirtualKey.Left or VirtualKey.Right or VirtualKey.Home or VirtualKey.End))
        {
            return false;
        }
        _comparisonAnchor ??= _chartKeyboardIndex ?? 0;
        _chartKeyboardIndex = _comparisonEnd ?? _chartKeyboardIndex ?? _comparisonAnchor;
        TryNavigateChart(key);
        _comparisonEnd = _chartKeyboardIndex;
        UpdateChartComparison();
        return true;
    }

    private void UpdateChartComparison()
    {
        if (_comparisonAnchor is not int start || _comparisonEnd is not int end
            || start >= _chartPoints.Count || end >= _chartPoints.Count || _comparisonOverlay is null)
        {
            return;
        }
        MonthlyComparisonText(start, end);
        _comparisonOverlay.Children.Clear();
        Point first = _chartPoints[start];
        Point last = _chartPoints[end];
        double bottom = NetWorthChartCanvas.ActualHeight - 26;
        var band = new Rectangle
        {
            Width = Math.Abs(last.X - first.X),
            Height = Math.Max(0, bottom - 13),
            Fill = Brush("#F1CC86"),
            Opacity = 0.12,
        };
        Position(_comparisonOverlay, band, Math.Min(first.X, last.X), 13);
        foreach (Point point in new[] { first, last })
        {
            _comparisonOverlay.Children.Add(new Line
            {
                X1 = point.X,
                X2 = point.X,
                Y1 = 13,
                Y2 = bottom,
                Stroke = Brush("#F1CC86"),
                StrokeThickness = 1,
            });
            Position(_comparisonOverlay, new Ellipse
            {
                Width = 10,
                Height = 10,
                Fill = Brush("#F1CC86"),
                Stroke = Brush("#1B1E1E"),
                StrokeThickness = 2,
            }, point.X - 5, point.Y - 5);
        }
        ShowChartPoint(end);
    }

    private void MonthlyComparisonText(int start, int end)
    {
        var first = _chartHistory[start];
        var last = _chartHistory[end];
        decimal change = last.NetWorth - first.NetWorth;
        string percentage = first.NetWorth == 0 ? "Percentage unavailable from £0"
            : (change > 0 ? "+" : "") + ((double)change / Math.Abs((double)first.NetWorth)).ToString("P1", Uk);
        ChartComparisonText.Text = $"{first.Month:MMM yyyy} {Money(first.NetWorth)} → {last.Month:MMM yyyy} {Money(last.NetWorth)}"
            + $"   ·   {SignedMoney(change)}   ·   {percentage}";
        ChartComparisonText.Foreground = Brush(change < 0 ? "#F3A3A0" : change > 0 ? "#9CE6C1" : "#A6AFAD");
        ChartComparison.Visibility = Visibility.Visible;
    }
}
