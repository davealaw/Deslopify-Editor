using CommunityToolkit.Mvvm.ComponentModel;

namespace Deslopify.App.ViewModels;

/// <summary>
/// One entry in the legend strip: a category this document contains, how many of its
/// findings are on screen, how many there are in all, and whether it is currently drawn.
///
/// It holds no enablement of its own. <see cref="IsEnabled"/> is read from the rule tree
/// every time the legend is rebuilt, and clicking writes back through the tree — so a filter
/// preset, a checkbox in Settings and a click here are three doors into one state rather
/// than three states that have to be kept agreeing.
/// </summary>
public sealed partial class CategoryLegendItemViewModel : ObservableObject
{
    public CategoryLegendItemViewModel(string category, int visible, int total, bool? isEnabled)
    {
        Category = category;
        Total = total;
        VisibleCount = visible;
        IsEnabled = isEnabled;
    }

    public string Category { get; }

    /// <summary>
    /// Everything this document holds in the category, whether or not it is drawn. Kept
    /// because hiding a category has to keep saying what hiding it cost.
    /// </summary>
    public int Total { get; }

    /// <summary>
    /// How many are on screen right now. These SUM to the finding count in the status bar —
    /// the property that lets a reader reconcile the two numbers instead of guessing which
    /// one is lying (asserted by CategoryLegendTests).
    /// </summary>
    [ObservableProperty]
    private int _visibleCount;

    /// <summary>Null when only some of the category's rules are on (the tree's tri-state).</summary>
    [ObservableProperty]
    private bool? _isEnabled;

    /// <summary>
    /// "narration 13" while everything is shown; "narration 0 of 13" once some of it is not.
    /// Only differentiated when the two numbers differ, so the common case stays quiet and
    /// the difference is what draws the eye.
    /// </summary>
    public string Label => VisibleCount == Total
        ? $"{Category} {Total}"
        : $"{Category} {VisibleCount} of {Total}";

    /// <summary>The category as a chip names it: "Chatbot residue".</summary>
    public string DisplayName => Display(Category);

    public static string Display(string category) => category.Length == 0
        ? category
        : char.ToUpperInvariant(category[0]) + category[1..].Replace('-', ' ');

    /// <summary><see cref="Label"/> without the name, so the chip can weight the number.</summary>
    public string CountText => VisibleCount == Total ? $"{Total}" : $"{VisibleCount} of {Total}";

    public string Hint => IsEnabled switch
    {
        true when VisibleCount == Total =>
            $"{Total} finding{(Total == 1 ? "" : "s")} in {Category}, all shown. Click to hide "
            + "them — the same switch as the rule tree in Settings.",
        true =>
            $"{VisibleCount} of {Total} {Category} findings shown; the rest are hidden by another "
            + "filter. Click to hide the category too.",
        false =>
            $"{Category} is hidden. Click to show its {Total} finding{(Total == 1 ? "" : "s")} again.",
        _ =>
            $"Some {Category} rules are switched off in Settings, so {VisibleCount} of {Total} "
            + "findings are shown. Click to turn the whole category on.",
    };

    /// <summary>Dimmed when part-way on. A fully hidden category is styled, not just faded.</summary>
    public double Dimming => IsEnabled switch { true => 1.0, false => 0.6, _ => 0.8 };

    /// <summary>Drives the struck-through, greyed treatment that reads as "off" at a glance.</summary>
    public bool IsHidden => IsEnabled == false;

    partial void OnIsEnabledChanged(bool? value)
    {
        OnPropertyChanged(nameof(Hint));
        OnPropertyChanged(nameof(Dimming));
        OnPropertyChanged(nameof(IsHidden));
    }

    partial void OnVisibleCountChanged(int value)
    {
        OnPropertyChanged(nameof(Label));
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(Hint));
    }
}
