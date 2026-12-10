using Avalonia.Headless.XUnit;
using Deslopify.App.Services;
using Deslopify.App.ViewModels;

namespace Deslopify.App.Tests;

/// <summary>Per-instance dismissal and its sidecar (SPEC §8.2, §10).</summary>
public class DismissalTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("deslopify-dismiss").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private const string SlopText =
        "As an AI language model, I cannot verify this. Let us delve into the myriad " +
        "factors. Her heart hammered as the door creaked open.";

    private string WriteDocument(string name = "chapter.txt")
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, SlopText);
        return path;
    }

    [AvaloniaFact]
    public async Task Dismissing_hides_the_finding_and_drops_it_from_the_score()
    {
        var window = new MainWindow(new MainViewModel());
        window.Show();
        await window.SetTextAndAnalyzeAsync(SlopText);
        var vm = window.ViewModel;

        var target = window.Renderer.Ranges[0].Finding;
        var sdiBefore = vm.Sdi;
        var visibleBefore = vm.VisibleFindings.Count;

        window.PlaceCaretAt(target.Start + 1);
        vm.DismissSelected();

        Assert.Equal(visibleBefore - 1, vm.VisibleFindings.Count);
        Assert.DoesNotContain(window.Renderer.Ranges, r => r.Finding == target);
        Assert.True(vm.Sdi < sdiBefore);
        Assert.Equal(1, vm.DismissedCount);
        Assert.Contains("1 dismissed", vm.StatusText);
        // The raw analysis is untouched — dismissal is a display and scoring decision.
        Assert.Contains(target, vm.Findings);
    }

    [AvaloniaFact]
    public async Task Dismissals_round_trip_through_the_sidecar()
    {
        var path = WriteDocument();

        var first = new MainWindow(new MainViewModel());
        first.Show();
        await first.OpenDocumentAsync(path);
        var target = first.Renderer.Ranges[0].Finding;
        first.PlaceCaretAt(target.Start + 1);
        await first.DismissSelectedAsync();

        Assert.True(File.Exists(DismissalStore.SidecarPathFor(path)));
        await first.QuitAsync();

        // A fresh session on the same file restores the dismissal.
        var second = new MainWindow(new MainViewModel());
        second.Show();
        await second.OpenDocumentAsync(path);

        Assert.Equal(1, second.ViewModel.DismissedCount);
        Assert.DoesNotContain(second.Renderer.Ranges, r => r.Finding == target);
    }

    [AvaloniaFact]
    public async Task Dismissal_survives_edits_that_shift_offsets()
    {
        var path = WriteDocument();
        var window = new MainWindow(new MainViewModel());
        window.Show();
        await window.OpenDocumentAsync(path);

        var target = window.Renderer.Ranges[0].Finding;
        window.PlaceCaretAt(target.Start + 1);
        await window.DismissSelectedAsync();

        // Insert text at the front, then re-analyze: every offset moves, the identity holds.
        await window.SetTextAndAnalyzeAsync("A brand new opening sentence. " + SlopText);
        window.ViewModel.LoadDismissals(await DismissalStore.LoadAsync(path));

        Assert.Equal(1, window.ViewModel.DismissedCount);
        Assert.DoesNotContain(window.ViewModel.VisibleFindings,
            v => v.Finding.RuleId == target.RuleId && v.Finding.MatchedText == target.MatchedText);
    }

    [AvaloniaFact]
    public async Task Restoring_brings_dismissed_findings_back()
    {
        var window = new MainWindow(new MainViewModel());
        window.Show();
        await window.SetTextAndAnalyzeAsync(SlopText);
        var vm = window.ViewModel;
        var before = vm.VisibleFindings.Count;
        var sdiBefore = vm.Sdi;

        window.PlaceCaretAt(window.Renderer.Ranges[0].Finding.Start + 1);
        vm.DismissSelected();
        vm.RestoreAllDismissed();

        Assert.Equal(0, vm.DismissedCount);
        Assert.Equal(before, vm.VisibleFindings.Count);
        Assert.Equal(sdiBefore, vm.Sdi, precision: 6);
    }

    [AvaloniaFact]
    public async Task A_missing_or_corrupt_sidecar_never_blocks_opening()
    {
        var path = WriteDocument();
        await File.WriteAllTextAsync(DismissalStore.SidecarPathFor(path), "{ this is not json",
            TestContext.Current.CancellationToken);

        var window = new MainWindow(new MainViewModel());
        window.Show();
        await window.OpenDocumentAsync(path);

        Assert.Equal(0, window.ViewModel.DismissedCount);
        Assert.NotEmpty(window.ViewModel.VisibleFindings);
    }

    [AvaloniaFact]
    public async Task Emptying_the_dismissal_set_removes_the_sidecar()
    {
        var path = WriteDocument();
        var window = new MainWindow(new MainViewModel());
        window.Show();
        await window.OpenDocumentAsync(path);

        window.PlaceCaretAt(window.Renderer.Ranges[0].Finding.Start + 1);
        await window.DismissSelectedAsync();
        Assert.True(File.Exists(DismissalStore.SidecarPathFor(path)));

        window.ViewModel.RestoreAllDismissed();
        await DismissalStore.SaveAsync(path, window.ViewModel.Dismissals, []);
        Assert.False(File.Exists(DismissalStore.SidecarPathFor(path)));
    }

    [Fact]
    public void Occurrence_index_distinguishes_repeats_of_identical_text()
    {
        var findings = new[]
        {
            new Core.Models.Finding("gen.x", 0, 5, "delve", null, Core.Models.Severity.Minor),
            new Core.Models.Finding("gen.x", 40, 5, "delve", null, Core.Models.Severity.Minor),
            new Core.Models.Finding("gen.y", 60, 5, "delve", null, Core.Models.Severity.Minor),
        };

        var keys = DismissalStore.BuildKeys(findings);
        Assert.Equal(0, keys[findings[0]].OccurrenceIndex);
        Assert.Equal(1, keys[findings[1]].OccurrenceIndex);
        Assert.Equal(0, keys[findings[2]].OccurrenceIndex);   // different rule, own counter
        Assert.Equal(3, keys.Values.Distinct().Count());
    }

    // ---- Concurrent and interrupted writes ----
    //
    // The same shape as the settings file, on data that is less replaceable: settings can be
    // reconfigured in a minute, whereas dismissals and kept marks are a pass over a chapter.
    // Dismissing a finding and marking an observation both write here, and both are ordinary
    // things to do a second apart.

    [Fact]
    public async Task Overlapping_sidecar_writes_never_leave_a_truncated_file()
    {
        var path = Path.Combine(_dir, "chapter.txt");
        await File.WriteAllTextAsync(path, "text", TestContext.Current.CancellationToken);

        var dismissed = Enumerable.Range(0, 300)
            .Select(i => new DismissalKey("gen.rule", $"matched text number {i:000}", 0))
            .ToList();

        await Task.WhenAll(Enumerable.Range(0, 24)
            .Select(_ => DismissalStore.SaveAsync(path, dismissed, [])));

        var reread = await DismissalStore.LoadDocumentAsync(path);
        Assert.Equal(300, reread.Dismissed.Count);
    }

    /// <summary>
    /// Loading a sidecar is optional by definition (SPEC §10: the app functions fine if it is
    /// deleted), so no failure to read one may abort the open. The catch used to enumerate
    /// JsonException and IOException, which reads as thorough and omits
    /// UnauthorizedAccessException — that does not derive from IOException, so a sidecar with
    /// the wrong permissions threw straight past a handler promising it could not.
    /// </summary>
    [Fact]
    public async Task An_unreadable_sidecar_loads_as_empty_rather_than_throwing()
    {
        // Denying read permission is how UnauthorizedAccessException is provoked, and it only
        // means anything on a POSIX filesystem run as an ordinary user. The behaviour under
        // test is platform-independent; only this way of triggering it is not.
        if (OperatingSystem.IsWindows())
            Assert.Skip("chmod has no equivalent here; the catch it exercises is platform-independent.");
        if (Environment.UserName == "root")
            Assert.Skip("root reads regardless of mode, so nothing would be unreadable.");

        var path = Path.Combine(_dir, "chapter.txt");
        await File.WriteAllTextAsync(path, "text", TestContext.Current.CancellationToken);
        await DismissalStore.SaveAsync(path, [new DismissalKey("gen.rule", "delve", 0)], []);
        var sidecar = DismissalStore.SidecarPathFor(path);

        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS() || OperatingSystem.IsFreeBSD())
        {
            File.SetUnixFileMode(sidecar, UnixFileMode.None);
            try
            {
                var loaded = await DismissalStore.LoadDocumentAsync(path);
                Assert.Empty(loaded.Dismissed);
                Assert.Empty(loaded.DiscourseKept);
            }
            finally
            {
                // Restored so the fixture's recursive delete can still remove it.
                File.SetUnixFileMode(sidecar, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }
    }

    [Fact]
    public async Task A_sidecar_of_nonsense_loads_as_empty_rather_than_throwing()
    {
        var path = Path.Combine(_dir, "chapter.txt");
        await File.WriteAllTextAsync(path, "text", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(DismissalStore.SidecarPathFor(path), "{ not json at all",
            TestContext.Current.CancellationToken);

        Assert.Empty((await DismissalStore.LoadDocumentAsync(path)).Dismissed);
    }

    [Fact]
    public async Task A_sidecar_write_leaves_no_temporary_file_behind()
    {
        var path = Path.Combine(_dir, "chapter.txt");
        await File.WriteAllTextAsync(path, "text", TestContext.Current.CancellationToken);

        await DismissalStore.SaveAsync(path, [new DismissalKey("gen.rule", "delve", 0)], []);

        Assert.False(File.Exists(DismissalStore.SidecarPathFor(path) + ".tmp"));
        Assert.Single((await DismissalStore.LoadDocumentAsync(path)).Dismissed);
    }

    // ---- A sidecar that cannot be read is not a sidecar with nothing in it ----

    private const string Conflicted = "<<<<<<< ours\n{ \"marker\": \"keep-me\" }\n>>>>>>> theirs\n";

    private IEnumerable<string> FilesContaining(string marker) =>
        Directory.GetFiles(_dir).Where(f => File.ReadAllText(f).Contains(marker, StringComparison.Ordinal));

    [AvaloniaFact]
    public async Task Saving_does_not_delete_a_sidecar_that_could_not_be_read()
    {
        var path = WriteDocument();
        var sidecar = DismissalStore.SidecarPathFor(path);
        await File.WriteAllTextAsync(sidecar, Conflicted, TestContext.Current.CancellationToken);
        var window = new MainWindow(new MainViewModel());
        window.Show();
        await window.OpenDocumentAsync(path);

        Assert.True(await window.SaveDocumentAsync());

        Assert.Equal(Conflicted, await File.ReadAllTextAsync(sidecar, TestContext.Current.CancellationToken));
    }

    [AvaloniaFact]
    public async Task Opening_says_that_the_dismissals_file_could_not_be_read()
    {
        var path = WriteDocument();
        await File.WriteAllTextAsync(DismissalStore.SidecarPathFor(path), Conflicted,
            TestContext.Current.CancellationToken);
        var window = new MainWindow(new MainViewModel());
        window.Show();

        await window.OpenDocumentAsync(path);

        Assert.Contains("could not be read", window.ViewModel.StatusText, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task A_new_dismissal_keeps_a_copy_of_the_unreadable_sidecar()
    {
        var path = WriteDocument();
        await File.WriteAllTextAsync(DismissalStore.SidecarPathFor(path), Conflicted,
            TestContext.Current.CancellationToken);
        var window = new MainWindow(new MainViewModel());
        window.Show();
        await window.OpenDocumentAsync(path);

        window.PlaceCaretAt(window.Renderer.Ranges[0].Finding.Start + 1);
        await window.DismissSelectedAsync();

        Assert.Single((await DismissalStore.LoadDocumentAsync(path)).Dismissed);
        Assert.Single(FilesContaining("keep-me"));
    }
}
