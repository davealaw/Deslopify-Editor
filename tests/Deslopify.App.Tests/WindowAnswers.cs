using Deslopify.App;

namespace Deslopify.App.Tests;

/// <summary>
/// Canned answers to the window's modal questions.
///
/// A headless test cannot press a button in a dialog, so a test that reaches one simply
/// stops — which is what a test run does when it hits the unsaved-work guard. Substituting
/// the answer is what makes close and switch-document testable at all, and their being
/// untestable is exactly why they shipped able to discard a manuscript.
/// </summary>
internal static class WindowAnswers
{
    /// <summary>Answers "discard" to everything, and counts how often it was asked.</summary>
    public static MainWindow Discarding(this MainWindow window, Counter? asked = null)
    {
        window.ConfirmUnsavedChanges = _ =>
        {
            asked?.Bump();
            return Task.FromResult(MainWindow.UnsavedChoice.Discard);
        };
        window.ConfirmDiscardDismissals = _ =>
        {
            asked?.Bump();
            return Task.FromResult(true);
        };
        return window;
    }

    /// <summary>Answers "cancel" to everything: nothing may replace the buffer.</summary>
    public static MainWindow Cancelling(this MainWindow window, Counter? asked = null)
    {
        window.ConfirmUnsavedChanges = _ =>
        {
            asked?.Bump();
            return Task.FromResult(MainWindow.UnsavedChoice.Cancel);
        };
        window.ConfirmDiscardDismissals = _ =>
        {
            asked?.Bump();
            return Task.FromResult(false);
        };
        return window;
    }

    /// <summary>Answers "save first", which sends the window down its real save path.</summary>
    public static MainWindow Saving(this MainWindow window, Counter? asked = null)
    {
        window.ConfirmUnsavedChanges = _ =>
        {
            asked?.Bump();
            return Task.FromResult(MainWindow.UnsavedChoice.Save);
        };
        window.ConfirmDiscardDismissals = _ => Task.FromResult(true);
        return window;
    }

    /// <summary>
    /// Fails the test if the window asks. Used to assert the guard stays out of the way when
    /// there is nothing at stake — a guard that always prompts gets clicked through blind.
    /// </summary>
    public static MainWindow NeverAsked(this MainWindow window)
    {
        window.ConfirmUnsavedChanges = action =>
            throw new Xunit.Sdk.XunitException($"The window asked about unsaved work during: {action}");
        window.ConfirmDiscardDismissals = action =>
            throw new Xunit.Sdk.XunitException($"The window asked about dismissals during: {action}");
        return window;
    }
}

internal sealed class Counter
{
    public int Count { get; private set; }

    public void Bump() => Count++;
}
