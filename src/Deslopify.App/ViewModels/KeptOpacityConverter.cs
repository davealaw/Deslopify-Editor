using System.Globalization;
using Avalonia.Data.Converters;

namespace Deslopify.App.ViewModels;

/// <summary>
/// Dims an observation the writer has marked "considered — keeping". Dimmed, not hidden:
/// the decision was to keep the choice, not to pretend the note was never made.
/// </summary>
public sealed class KeptOpacityConverter : IValueConverter
{
    public static KeptOpacityConverter Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? 0.55 : 1.0;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>
/// Dims an LLM tab's label while no provider is configured (SPEC §8.5). The tab stays
/// selectable: a greyed-out tab you cannot open is a dead end that never says why, which is
/// worse than the error it replaced. Dimming makes the state legible at a glance; the empty
/// state inside makes it actionable.
/// </summary>
public sealed class AvailableOpacityConverter : IValueConverter
{
    public static AvailableOpacityConverter Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? 1.0 : 0.45;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
