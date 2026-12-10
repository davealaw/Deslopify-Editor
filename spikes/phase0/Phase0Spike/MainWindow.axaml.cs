using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using AvaloniaEdit;
using AvaloniaEdit.Document;

namespace Phase0Spike;

public partial class MainWindow : Window
{
    private TextEditor _editor = null!;
    private TextBlock _statusText = null!;
    private TextBlock _anchorStatusText = null!;
    private TextBlock _ruleNameText = null!;
    private TextBlock _ruleDocText = null!;
    private readonly HighlightRenderer _renderer = new();

    // Tiny demo rule set — real rules live in JSON packs later. Phase 0 only
    // needs *some* ranges to decorate.
    private static readonly (string Name, string Pattern, string Doc, Color Color)[] DemoRules =
    {
        ("AI vocabulary (Tier 1)",
         @"\b(delve\w*|tapestry|testament to|realm|myriad)\b",
         "Tier-1 slop lexeme. These words are statistically overrepresented in LLM output; clusters of them read as machine-written. Fix: use the plain word (dig into, mix, shows, area, many).",
         Color.FromArgb(70, 230, 60, 60)),

        ("Negative parallelism",
         @"\bnot (just|only|merely)\b[^.!?]{0,60}?\bbut\b",
         "'Not just X, but Y' — the single most identified AI rhetorical crutch. One can be effective; several is a tell. Fix: state the point directly.",
         Color.FromArgb(70, 240, 160, 40)),

        ("Em-dash usage",
         @"—|--",
         "Em-dashes (or the double-hyphen disguise) at high density are an AI-typography tell, especially space-surrounded. Fine in moderation — flag is density-based in the real tool.",
         Color.FromArgb(70, 70, 130, 240)),

        ("Body-part autonomy",
         @"\b(her|his|their|my) (heart|breath|stomach|hands?) (hammered|pounded|caught|clenched|tightened|hitched)\b",
         "Autonomous body parts ('her heart hammered'). StoryScope: AI conveys emotion via physical sensation in 81% of stories vs 38% for humans. Fix: character-specific action, dialogue, or decision.",
         Color.FromArgb(70, 160, 70, 220)),
    };

    private const string SampleText =
        "The old lighthouse stands as a testament to the town's enduring spirit — not just a building, " +
        "but a beacon of hope for generations. Sarah decided to delve into its rich tapestry of history.\n\n" +
        "Her heart hammered as she climbed the spiral stairs. The air was thick with salt and memory — " +
        "every step a journey into the realm of the past. It wasn't fear she felt, but anticipation.\n\n" +
        "At the top, a myriad of seabirds wheeled overhead. Her breath caught. The view — vast, wild, " +
        "indifferent — was not merely beautiful, but transformative.\n\n" +
        "EDIT ME: type before, inside, and after the highlights above, then check they still cover the right " +
        "words. Press Re-analyze to re-run the demo rules from scratch.";

    public MainWindow()
    {
        AvaloniaXamlLoader.Load(this);

        _editor = this.FindControl<TextEditor>("Editor")!;
        _statusText = this.FindControl<TextBlock>("StatusText")!;
        _anchorStatusText = this.FindControl<TextBlock>("AnchorStatusText")!;
        _ruleNameText = this.FindControl<TextBlock>("RuleNameText")!;
        _ruleDocText = this.FindControl<TextBlock>("RuleDocText")!;

        _editor.Text = SampleText;
        _editor.TextArea.TextView.BackgroundRenderers.Add(_renderer);

        this.FindControl<Button>("ReanalyzeButton")!.Click += (_, _) => Analyze();

        // Exit criterion (c): click — caret entering a range drives the panel.
        _editor.TextArea.Caret.PositionChanged += (_, _) =>
            ShowRangeAt(_editor.CaretOffset, fromHover: false);

        // Exit criterion (c): hover.
        _editor.PointerMoved += OnEditorPointerMoved;

        // Exit criterion (b): live proof that anchors track edits.
        _editor.Document.TextChanged += (_, _) => UpdateAnchorStatus();

        Analyze();
    }

    private void Analyze()
    {
        var doc = _editor.Document;
        _renderer.Ranges.Clear();

        foreach (var (name, pattern, docText, color) in DemoRules)
        {
            foreach (Match m in Regex.Matches(doc.Text, pattern, RegexOptions.IgnoreCase))
            {
                var start = doc.CreateAnchor(m.Index);
                start.MovementType = AnchorMovementType.AfterInsertion;
                var end = doc.CreateAnchor(m.Index + m.Length);
                end.MovementType = AnchorMovementType.BeforeInsertion;

                _renderer.Ranges.Add(new HighlightRange
                {
                    Start = start,
                    End = end,
                    RuleName = name,
                    Explanation = docText,
                    Brush = new SolidColorBrush(color)
                });
            }
        }

        _editor.TextArea.TextView.InvalidateLayer(_renderer.Layer);
        _statusText.Text = $"{_renderer.Ranges.Count} findings.";
        UpdateAnchorStatus();
    }

    private void OnEditorPointerMoved(object? sender, PointerEventArgs e)
    {
        var textView = _editor.TextArea.TextView;
        var point = e.GetPosition(textView) + textView.ScrollOffset;
        var position = textView.GetPosition(point);
        if (position is null)
            return;

        var offset = _editor.Document.GetOffset(position.Value.Location);
        ShowRangeAt(offset, fromHover: true);
    }

    private void ShowRangeAt(int offset, bool fromHover)
    {
        var range = _renderer.Ranges.FirstOrDefault(r => r.Contains(offset));
        if (range is not null)
        {
            _ruleNameText.Text = range.RuleName + (fromHover ? "  (hover)" : "  (caret)");
            _ruleDocText.Text = range.Explanation;
        }
        else if (!fromHover)
        {
            _ruleNameText.Text = "No rule here";
            _ruleDocText.Text = "Move the caret into a highlighted span.";
        }
    }

    private void UpdateAnchorStatus()
    {
        var valid = _renderer.Ranges.Count(r => r.IsValid);
        var dead = _renderer.Ranges.Count - valid;
        var spans = string.Join("  ", _renderer.Ranges.Where(r => r.IsValid)
            .Take(6).Select(r => $"[{r.Start.Offset}-{r.End.Offset}]"));
        _anchorStatusText.Text =
            $"Anchors: {valid} live, {dead} deleted-by-edit.  First spans: {spans}  " +
            "(offsets should shift as you type before them — that's TextAnchor tracking)";
    }
}
