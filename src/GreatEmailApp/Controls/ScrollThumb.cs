// FILE: src/GreatEmailApp/Controls/ScrollThumb.cs
// Created: 2026-12-30 | Revised: 2026-12-30 | Rev: 1
// Changed by: Claude Opus 5.6 on behalf of James Reed
//
// Minimum length for a vertical scrollbar's handle (FIX-2026-12-30-004). In a long
// list WPF shrinks it to half the system arrow-button height, about 8 px. WPF's
// Track reads that height as a resource, so giving only the Track a bigger value
// raises the minimum; the arrow buttons and the bar's look stay as they were.

using System.Windows;
using System.Windows.Controls.Primitives;

namespace GreatEmailApp.Controls;

public static class ScrollThumb
{
    public static readonly DependencyProperty MinLengthProperty = DependencyProperty.RegisterAttached(
        "MinLength", typeof(double), typeof(ScrollThumb), new PropertyMetadata(0d, OnChanged));

    public static double GetMinLength(DependencyObject d) => (double)d.GetValue(MinLengthProperty);
    public static void SetMinLength(DependencyObject d, double value) => d.SetValue(MinLengthProperty, value);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ScrollBar bar) return;
        bar.Loaded -= Apply; // the Track exists once the template is applied
        bar.Loaded += Apply;
        if (bar.IsLoaded) Apply(bar, new RoutedEventArgs());
    }

    private static void Apply(object sender, RoutedEventArgs e)
    {
        if (sender is not ScrollBar { Track: { } track } bar) return;
        track.Resources[SystemParameters.VerticalScrollBarButtonHeightKey] = GetMinLength(bar) * 2; // WPF halves it
        track.InvalidateMeasure();
        track.InvalidateArrange();
    }
}
