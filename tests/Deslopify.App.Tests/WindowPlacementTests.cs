using Avalonia;
using Deslopify.App.Services;

namespace Deslopify.App.Tests;

/// <summary>
/// Restoring a window position onto hardware that is no longer attached.
///
/// The scenario is ordinary and the symptom is not: a laptop docked to an external monitor,
/// the window saved at x=2400, then the same laptop opened on a train. Restoring that
/// position blindly puts the window entirely outside every screen — no window, no error, and
/// nothing to distinguish it from the app failing to launch. It is a pure function over
/// rectangles precisely so this case can be tested without a second monitor.
/// </summary>
public class WindowPlacementTests
{
    private static readonly PixelRect Laptop = new(0, 0, 1440, 900);

    private static readonly PixelRect External = new(1440, 0, 2560, 1440);

    [Fact]
    public void A_position_on_the_only_screen_is_kept()
    {
        var saved = new PixelRect(100, 80, 1200, 700);
        Assert.Equal(saved, WindowPlacement.Validate(saved, [Laptop]));
    }

    /// <summary>The reported case: the monitor it was saved on has gone.</summary>
    [Fact]
    public void A_position_on_a_disconnected_monitor_is_refused()
    {
        var onExternal = new PixelRect(1800, 200, 1200, 800);

        Assert.Equal(onExternal, WindowPlacement.Validate(onExternal, [Laptop, External]));
        Assert.Null(WindowPlacement.Validate(onExternal, [Laptop]));
    }

    [Fact]
    public void A_window_entirely_above_or_left_of_every_screen_is_refused()
    {
        Assert.Null(WindowPlacement.Validate(new PixelRect(-3000, 0, 800, 600), [Laptop]));
        Assert.Null(WindowPlacement.Validate(new PixelRect(0, -3000, 800, 600), [Laptop]));
    }

    /// <summary>
    /// A window deliberately nudged past an edge is something the user did on purpose, and
    /// moving it back would be the rude answer. Only a window that has become ungrabbable
    /// counts as lost.
    /// </summary>
    [Fact]
    public void A_window_mostly_on_screen_is_left_where_the_user_put_it()
    {
        var nudgedOffTheRight = new PixelRect(1200, 100, 400, 300);   // 240 of 400 still visible
        Assert.Equal(nudgedOffTheRight, WindowPlacement.Validate(nudgedOffTheRight, [Laptop]));
    }

    [Fact]
    public void A_window_showing_only_a_sliver_is_refused()
    {
        // 20 pixels of 400 on screen: not enough left to grab and drag back.
        Assert.Null(WindowPlacement.Validate(new PixelRect(1420, 100, 400, 300), [Laptop]));
    }

    [Fact]
    public void A_window_straddling_two_screens_is_kept()
    {
        var across = new PixelRect(1200, 100, 800, 600);
        Assert.Equal(across, WindowPlacement.Validate(across, [Laptop, External]));
    }

    [Fact]
    public void Nonsense_geometry_is_refused_rather_than_applied()
    {
        Assert.Null(WindowPlacement.Validate(new PixelRect(0, 0, 0, 0), [Laptop]));
        Assert.Null(WindowPlacement.Validate(new PixelRect(0, 0, -100, -100), [Laptop]));
    }

    /// <summary>With no screens reported there is nothing to validate against; do not guess.</summary>
    [Fact]
    public void No_screens_means_no_restored_position()
    {
        Assert.Null(WindowPlacement.Validate(new PixelRect(0, 0, 800, 600), []));
    }

    [Fact]
    public void Centering_puts_the_window_in_the_middle_of_the_screen()
    {
        var centered = WindowPlacement.CenterOn(new PixelSize(800, 600), Laptop);

        Assert.Equal(new PixelRect(320, 150, 800, 600), centered);
        // And, self-evidently, somewhere the validator would accept.
        Assert.Equal(centered, WindowPlacement.Validate(centered, [Laptop]));
    }

    /// <summary>A window larger than the screen still lands somewhere reachable.</summary>
    [Fact]
    public void Centering_a_window_bigger_than_the_screen_still_overlaps_it()
    {
        var centered = WindowPlacement.CenterOn(new PixelSize(2000, 1400), Laptop);
        Assert.NotNull(WindowPlacement.Validate(centered, [Laptop]));
    }
}
