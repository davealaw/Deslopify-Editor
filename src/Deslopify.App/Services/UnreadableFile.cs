namespace Deslopify.App.Services;

/// <summary>
/// A file that could not be read still holds whatever it held. Before the app writes in its
/// place, it is moved aside under a name that nothing else writes to.
/// </summary>
internal static class UnreadableFile
{
    public static void SetAside(string path)
    {
        if (!File.Exists(path))
            return;

        var aside = $"{path}.unreadable";
        for (var n = 2; File.Exists(aside); n++)
            aside = $"{path}.unreadable-{n}";

        File.Move(path, aside);
    }
}
