using System.Diagnostics;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using AzStorageZilla.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace AzStorageZilla;

public sealed partial class MainWindow
{
    private static readonly HttpClient UpdateHttp = new() { Timeout = TimeSpan.FromSeconds(30) };
    private static readonly UpdateService Updates = new(UpdateHttp);
    private static Version CurrentVersion => typeof(App).Assembly.GetName().Version ?? new Version(1, 0, 0);
    private static string CurrentVersionText => $"{CurrentVersion.Major}.{CurrentVersion.Minor}.{Math.Max(CurrentVersion.Build, 0)}";
    private static string ArchitectureName => RuntimeInformation.ProcessArchitecture switch
    {
        Architecture.X64 => "x64",
        Architecture.X86 => "x86",
        Architecture.Arm64 => "arm64",
        _ => throw new PlatformNotSupportedException("No installer is available for this architecture.")
    };

    private async Task CheckForUpdatesOnStartupAsync()
    {
        try
        {
            var update = await Updates.CheckAsync(CurrentVersion, ArchitectureName, _lifetime.Token);
            if (update is null) return;
            while (VisualTreeHelper.GetOpenPopupsForXamlRoot(Root.XamlRoot).Any(p => p.Child is ContentDialog))
                await Task.Delay(250, _lifetime.Token);
            await OfferUpdateAsync(update);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or IOException or InvalidOperationException or PlatformNotSupportedException)
        {
            Debug.WriteLine($"Startup update check failed: {ex.Message}");
        }
    }

    private async void About_Click(object sender, RoutedEventArgs e)
    {
        var image = new Image
        {
            Source = new BitmapImage(new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "AboutArt.png"))),
            Width = 160, Height = 160, HorizontalAlignment = HorizontalAlignment.Center
        };
        var overview = new StackPanel { Width = 220, Spacing = 10 };
        var panel = new StackPanel { Spacing = 10 };
        overview.Children.Add(image);
        overview.Children.Add(new TextBlock
        {
            Text = "AzStorageZilla", Style = (Style)Application.Current.Resources["TitleTextBlockStyle"],
            HorizontalAlignment = HorizontalAlignment.Center
        });
        overview.Children.Add(new TextBlock { Text = $"Version {CurrentVersionText}", HorizontalAlignment = HorizontalAlignment.Center });
        overview.Children.Add(new TextBlock
        {
            Text = "A lightweight Azure storage explorer with colour-coded accounts, blob and table management, and cross-account copying.",
            TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap
        });
        panel.Children.Add(new TextBlock { Text = "Copyright (c) 2026 James West. Released under the MIT License.", TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new HyperlinkButton
        {
            Content = $"github.com/{UpdateService.Repo}", NavigateUri = new Uri($"https://github.com/{UpdateService.Repo}"), Padding = new Thickness(0)
        });
        var layout = new Grid { ColumnSpacing = 24, Width = Math.Min(900, Math.Max(0, Root.XamlRoot.Size.Width - 96)) };
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(panel, 1);
        layout.Children.Add(overview);
        layout.Children.Add(panel);
        var about = new ScrollViewer { Content = layout };
        var dialog = new ContentDialog { XamlRoot = Root.XamlRoot, Content = about, CloseButtonText = "Close" };
        dialog.Resources["ContentDialogMaxWidth"] = 1000.0;
        dialog.Resources["ContentDialogMaxHeight"] = Math.Max(0, Root.XamlRoot.Size.Height - 48);
        var result = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var check = new Button { Content = "Check for updates" };
        var notes = new Button { Content = "Release notes" };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        buttons.Children.Add(check); buttons.Children.Add(notes);
        panel.Children.Add(buttons); panel.Children.Add(result);
        notes.Click += (_, _) => dialog.Content = ReleaseNotesContent(() => dialog.Content = about, layout.Width);
        UpdateInfo? found = null;
        using var checkCancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        var open = true;
        dialog.Closed += (_, _) => { open = false; checkCancellation.Cancel(); };
        check.Click += async (_, _) =>
        {
            check.IsEnabled = false;
            result.Text = "Checking for updates...";
            try
            {
                var update = await Updates.CheckAsync(CurrentVersion, ArchitectureName, checkCancellation.Token);
                if (!open) return;
                if (update is null) result.Text = "You're up to date.";
                else { found = update; dialog.Hide(); }
            }
            catch (OperationCanceledException) when (checkCancellation.IsCancellationRequested) { }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or IOException or InvalidOperationException or PlatformNotSupportedException)
            {
                if (open) result.Text = $"Couldn't check for updates: {ex.Message}";
            }
            finally { check.IsEnabled = true; }
        };
        await dialog.ShowAsync();
        if (found is not null && !_lifetime.IsCancellationRequested) await OfferUpdateAsync(found);
    }

    private static ScrollViewer ReleaseNotesContent(Action back, double width)
    {
        var panel = new StackPanel { Width = width, Spacing = 8 };
        var backButton = new HyperlinkButton { Content = "Back to About", Padding = new Thickness(0) };
        backButton.Click += (_, _) => back();
        panel.Children.Add(backButton);
        panel.Children.Add(new TextBlock { Text = "Release notes", Style = (Style)Application.Current.Resources["SubtitleTextBlockStyle"] });
        try
        {
            var lines = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "CHANGELOG.md"));
            foreach (var line in lines)
            {
                if (line.StartsWith("## ", StringComparison.Ordinal))
                    panel.Children.Add(new TextBlock { Text = line[3..], Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"], Margin = new Thickness(0, 8, 0, 0) });
                else if (line.StartsWith("- ", StringComparison.Ordinal))
                    panel.Children.Add(new TextBlock { Text = "\u2022  " + line[2..], TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 0, 0, 0) });
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            panel.Children.Add(new TextBlock { Text = $"Couldn't read release notes: {ex.Message}", TextWrapping = TextWrapping.Wrap });
        }
        return new ScrollViewer { Content = panel };
    }

    private async Task OfferUpdateAsync(UpdateInfo update)
    {
        var message = new TextBlock
        {
            Text = $"AzStorageZilla {update.Version} is available (you have {CurrentVersionText}). Update now? The app will restart.",
            TextWrapping = TextWrapping.Wrap
        };
        var progress = new ProgressBar { IsIndeterminate = true, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 12, 0, 0) };
        var panel = new StackPanel(); panel.Children.Add(message); panel.Children.Add(progress);
        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot, Title = "Update available", Content = panel,
            PrimaryButtonText = "Update now", CloseButtonText = "Later", DefaultButton = ContentDialogButton.Close
        };
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            args.Cancel = true;
            var deferral = args.GetDeferral();
            dialog.IsPrimaryButtonEnabled = false;
            progress.Visibility = Visibility.Visible;
            message.Text = $"Downloading AzStorageZilla {update.Version}...";
            try
            {
                var path = await Updates.DownloadAsync(update, _lifetime.Token);
                if (Process.Start(new ProcessStartInfo(path, "/SILENT /SUPPRESSMSGBOXES /CLOSEAPPLICATIONS /RELAUNCH=1") { UseShellExecute = true }) is null)
                    throw new InvalidOperationException("The installer could not be started.");
                Application.Current.Exit();
            }
            catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
            catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                progress.Visibility = Visibility.Collapsed;
                message.Text = $"Update failed: {ex.Message}";
                dialog.IsPrimaryButtonEnabled = true;
            }
            finally { deferral.Complete(); }
        };
        await dialog.ShowAsync();
    }
}
