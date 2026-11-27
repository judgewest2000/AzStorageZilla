using System.Text.Json;
using AzStorageZilla.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;

namespace AzStorageZilla;

public static class CommandPreviewView
{
    public static Action AddTo(StackPanel parent, Func<CommandExampleSet?> generate)
    {
        var note = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var cli = CodeBox();
        var powerShell = CodeBox();
        var copyCli = new Button { Content = "Copy Azure CLI" };
        var copyPowerShell = new Button { Content = "Copy PowerShell" };
        copyCli.Click += (_, _) => Copy(cli.Text);
        copyPowerShell.Click += (_, _) => Copy(powerShell.Text);
        var contents = new StackPanel { Spacing = 6 };
        contents.Children.Add(note);
        contents.Children.Add(new TextBlock { Text = "Azure CLI", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        contents.Children.Add(cli);
        contents.Children.Add(copyCli);
        contents.Children.Add(new TextBlock { Text = "Az PowerShell", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 0) });
        contents.Children.Add(powerShell);
        contents.Children.Add(copyPowerShell);
        parent.Children.Add(new Expander { Header = "Command examples", HorizontalAlignment = HorizontalAlignment.Stretch, Content = contents });

        void Refresh()
        {
            try
            {
                var examples = generate();
                note.Text = examples?.Note ?? "Complete the required fields to see examples.";
                cli.Text = examples?.AzureCli ?? "";
                powerShell.Text = examples?.PowerShell ?? "";
                copyCli.IsEnabled = copyPowerShell.IsEnabled = examples is not null;
            }
            catch (Exception ex) when (ex is JsonException or FormatException or ArgumentException or OverflowException or InvalidOperationException)
            {
                note.Text = $"Complete the input to see examples: {ex.Message}";
                cli.Text = powerShell.Text = "";
                copyCli.IsEnabled = copyPowerShell.IsEnabled = false;
            }
        }
        Refresh();
        return Refresh;
    }

    private static TextBox CodeBox()
    {
        var box = new TextBox
        {
            IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap,
            FontFamily = new FontFamily("Consolas"), FontSize = 12, Height = 90,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(box, ScrollBarVisibility.Auto);
        ScrollViewer.SetVerticalScrollBarVisibility(box, ScrollBarVisibility.Auto);
        return box;
    }

    private static void Copy(string text)
    {
        var data = new DataPackage();
        data.SetText(text);
        Clipboard.SetContent(data);
    }
}
