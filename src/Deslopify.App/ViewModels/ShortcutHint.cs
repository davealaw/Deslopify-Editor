using Avalonia.Input;

namespace Deslopify.App.ViewModels;

/// <summary>
/// The platform's command modifier, as a key test and as a string for UI copy.
///
/// Both halves live here because they drifted apart: the toolbar tooltips were written with
/// a hard-coded ⌘, which is wrong on Windows and Linux, and the shortcuts themselves were
/// never bound at all — so the app promised a Mac gesture everywhere and honoured it nowhere.
/// One source keeps the label and the binding describing the same key.
/// </summary>
public static class ShortcutHint
{
    public static KeyModifiers CommandModifier =>
        OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;

    /// <summary>"⌘" or "Ctrl+", matching what the platform actually listens for.</summary>
    public static string Prefix => OperatingSystem.IsMacOS() ? "⌘" : "Ctrl+";

    public static string Open => $"{Prefix}O";

    public static string Save => $"{Prefix}S";

    public static string Reanalyze => $"{Prefix}R";
}
