using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Deslopify.App;

/// <summary>
/// What the app menu's About item opens. Built in code like the app's other dialogs rather
/// than in XAML, so every string in it comes from <see cref="AppInfo"/> and can be asserted.
/// </summary>
public class AboutWindow : Window
{
    public AboutWindow()
    {
        Title = $"About {AppInfo.DisplayName}";
        Width = 420;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var close = new Button
        {
            Content = "Close",
            IsDefault = true,
            IsCancel = true,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        close.Click += (_, _) => Close();

        Content = new StackPanel
        {
            Margin = new Avalonia.Thickness(22),
            Spacing = 10,
            Children =
            {
                new TextBlock
                {
                    Text = AppInfo.DisplayName,
                    FontSize = 20,
                    FontWeight = FontWeight.SemiBold,
                },
                new TextBlock
                {
                    Text = $"Version {AppInfo.VersionLine}",
                    FontSize = 12,
                    Opacity = 0.75,
                },
                new TextBlock
                {
                    Text = AppInfo.Tagline,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Avalonia.Thickness(0, 6, 0, 0),
                },
                new TextBlock
                {
                    // The same promise §9.4 makes everywhere else. The About box is where a
                    // cautious writer looks first, so it is worth repeating here.
                    Text = "Analysis runs entirely on this machine. The AI features are "
                           + "opt-in and only ever call out when you press their button.",
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 12,
                    Opacity = 0.75,
                },
                new HyperlinkButton
                {
                    Content = AppInfo.RepositoryUrl,
                    NavigateUri = new Uri(AppInfo.RepositoryUrl),
                    Padding = new Avalonia.Thickness(0),
                    HorizontalAlignment = HorizontalAlignment.Left,
                },
                close,
            },
        };
    }
}
