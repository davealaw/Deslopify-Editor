using Avalonia;

namespace Deslopify.App.Services;

/// <summary>
/// Decides whether a saved window position can still be used.
///
/// The failure this exists to prevent is specific and nasty: a writer docks a laptop, works
/// on the external monitor, quits, and comes back without the monitor. The saved position is
/// at x=2400 on a screen that no longer exists, so the window opens somewhere nobody can see
/// it. From the user's side that is indistinguishable from the app failing to launch — no
/// window, no error, no way to tell which. They reinstall, or they give up.
///
/// A pure function over rectangles on purpose: the interesting cases are all about screen
/// arrangements, and a test that has to attach a second monitor is a test nobody writes.
/// </summary>
public static class WindowPlacement
{
    /// <summary>
    /// How much of the window must be on some screen for the position to be worth keeping.
    /// Not "fully contained": a window deliberately nudged off the right-hand edge, or one
    /// straddling two monitors, is a normal thing a user has done on purpose and moving it
    /// would be the rude answer. Not "one pixel" either — a window showing a sliver cannot be
    /// grabbed to move it, so it is as good as lost.
    /// </summary>
    private const double RequiredVisibleFraction = 0.25;

    /// <summary>
    /// The saved rectangle if it is still usable, or null to say "place it yourself" — which
    /// the caller answers by centring on the primary screen.
    /// </summary>
    public static PixelRect? Validate(PixelRect saved, IReadOnlyList<PixelRect> screens)
    {
        ArgumentNullException.ThrowIfNull(screens);

        // A zero or negative size is not a window; it is a settings file written by an older
        // build, or one that has been hand-edited.
        if (saved.Width <= 0 || saved.Height <= 0 || screens.Count == 0)
            return null;

        var area = (double)saved.Width * saved.Height;
        var visible = screens.Sum(screen => Overlap(saved, screen));

        return visible / area >= RequiredVisibleFraction ? saved : null;
    }

    /// <summary>
    /// Centres a window of the given size on a screen, for when the saved position is refused
    /// or there was never one.
    /// </summary>
    public static PixelRect CenterOn(PixelSize size, PixelRect screen) => new(
        screen.X + ((screen.Width - size.Width) / 2),
        screen.Y + ((screen.Height - size.Height) / 2),
        size.Width,
        size.Height);

    private static double Overlap(PixelRect a, PixelRect b)
    {
        var width = Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X);
        var height = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y);
        return width <= 0 || height <= 0 ? 0 : (double)width * height;
    }
}
