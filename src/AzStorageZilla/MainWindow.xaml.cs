using System.Globalization;
using Azure.Data.Tables;
using Azure.Storage.Blobs.Models;
using AzStorageZilla.Core;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Pickers;
using Windows.System;

namespace AzStorageZilla;

public sealed class BlobRow
{
    public required BlobItem Blob { get; init; }
    public string Name => Blob.Name;
    public string Size => $"{Blob.Properties.ContentLength ?? 0:N0} B";
    public string Modified => Blob.Properties.LastModified?.LocalDateTime.ToString("g") ?? "";
    public override string ToString() => Name;
}

public sealed class EntityRow
{
    public required TableEntity Entity { get; init; }
    public string PartitionKey => Entity.PartitionKey;
    public string RowKey => Entity.RowKey;
    public string Modified => Entity.Timestamp?.LocalDateTime.ToString("g") ?? "";
    public override string ToString() => $"{PartitionKey} / {RowKey}";
}

internal enum ExplorerKind { Group, Account, BlobFolder, TableFolder, BlobContainer, Table }

internal sealed class ExplorerEntry
{
    public required ExplorerKind Kind { get; init; }
    public required ConnectionGroup Group { get; init; }
    public StorageConnection? Connection { get; init; }
    public string? Name { get; init; }
}

public sealed partial class MainWindow : Window
{
    private readonly ConnectionStore _store = new(Environment.GetEnvironmentVariable("AZSTORAGEZILLA_DATA_DIR"));
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Dictionary<TreeViewNode, ExplorerEntry> _entries = new();
    private List<ConnectionGroup> _groups = [];
    private StorageOperations? _operations;
    private string? _continuation;
    private string? _pageFilter;
    private bool _initializing = true;
    private ExplorerEntry? _selectedEntry;
    private TreeViewNode? _folderNode;
    private bool IsBlobs => _selectedEntry?.Kind is ExplorerKind.BlobFolder or ExplorerKind.BlobContainer;
    private ConnectionGroup? Group => _selectedEntry?.Group;
    private StorageConnection? Connection => _selectedEntry?.Connection;
    private string? Resource => _selectedEntry?.Kind is ExplorerKind.BlobContainer or ExplorerKind.Table ? _selectedEntry.Name : null;
    private IntPtr Handle => WinRT.Interop.WindowNative.GetWindowHandle(this);

    public MainWindow()
    {
        InitializeComponent();
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));
        TitleBarIcon.Source = new BitmapImage(new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.png")));
        WelcomeArt.Source = new BitmapImage(new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "AboutArt.png")));
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        var area = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(AppWindow.Id, Microsoft.UI.Windowing.DisplayAreaFallback.Primary).WorkArea;
        var width = (int)(area.Width * 0.8);
        var height = (int)(area.Height * 0.85);
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height));
        Root.Loaded += Root_Loaded;
        AppWindow.Closing += (_, _) => _lifetime.Cancel();
    }

    private async void Root_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            _groups = _store.Load();
            RebuildExplorer();
            _ = CheckForUpdatesOnStartupAsync();
        }
        catch (Exception ex)
        {
            _initializing = false;
            await ErrorAsync("Could not load connections. The existing file has not been changed.", ex);
            Surface.IsEnabled = false;
        }
    }

    private TreeViewNode MakeNode(ExplorerEntry entry, string label, string glyph)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Tag = label };
        if (entry.Kind == ExplorerKind.Group)
            row.Children.Add(new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(GroupColor(entry.Group)), VerticalAlignment = VerticalAlignment.Center });
        else
            row.Children.Add(new FontIcon { Glyph = glyph, FontSize = 14, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        var node = new TreeViewNode { Content = row };
        if (entry.Kind is ExplorerKind.Group or ExplorerKind.Account)
        {
            var menu = new MenuFlyout();
            if (entry.Kind == ExplorerKind.Group)
            {
                var add = new MenuFlyoutItem { Text = "Add storage account..." };
                add.Click += AddConnection_Click;
                menu.Items.Add(add);
            }
            var edit = new MenuFlyoutItem { Text = entry.Kind == ExplorerKind.Group ? "Edit group..." : "Edit account..." };
            var remove = new MenuFlyoutItem { Text = entry.Kind == ExplorerKind.Group ? "Remove group" : "Remove account" };
            if (entry.Kind == ExplorerKind.Group) { edit.Click += EditGroup_Click; remove.Click += RemoveGroup_Click; }
            else { edit.Click += EditConnection_Click; remove.Click += RemoveConnection_Click; }
            menu.Items.Add(edit);
            menu.Items.Add(remove);
            row.ContextRequested += (_, _) => Explorer.SelectedNode = node;
            row.ContextFlyout = menu;
        }
        _entries.Add(node, entry);
        return node;
    }

    private void RebuildExplorer(ConnectionGroup? selectedGroup = null, StorageConnection? selectedConnection = null)
    {
        _initializing = true;
        Explorer.RootNodes.Clear();
        _entries.Clear();
        TreeViewNode? selected = null;
        foreach (var group in _groups)
        {
            var groupNode = MakeNode(new ExplorerEntry { Kind = ExplorerKind.Group, Group = group }, group.ToString(), "");
            Explorer.RootNodes.Add(groupNode);
            groupNode.IsExpanded = true;
            if (group == selectedGroup && selectedConnection is null) selected = groupNode;
            foreach (var connection in group.Connections)
            {
                var accountNode = MakeNode(new ExplorerEntry { Kind = ExplorerKind.Account, Group = group, Connection = connection }, connection.Name, "\uE753");
                groupNode.Children.Add(accountNode);
                accountNode.IsExpanded = true;
                if (group == selectedGroup && connection == selectedConnection) selected = accountNode;
                var blobFolder = MakeNode(new ExplorerEntry { Kind = ExplorerKind.BlobFolder, Group = group, Connection = connection }, "Blob containers", "\uE8B7");
                var tableFolder = MakeNode(new ExplorerEntry { Kind = ExplorerKind.TableFolder, Group = group, Connection = connection }, "Tables", "\uE80A");
                blobFolder.HasUnrealizedChildren = true;
                tableFolder.HasUnrealizedChildren = true;
                accountNode.Children.Add(blobFolder);
                accountNode.Children.Add(tableFolder);
            }
        }
        _selectedEntry = null;
        _folderNode = null;
        _operations = null;
        _initializing = false;
        Explorer.SelectedNode = selected ?? Explorer.RootNodes.FirstOrDefault();
        if (Explorer.SelectedNode is null) UpdateWorkspace();
    }

    private async void Explorer_SelectionChanged(TreeView sender, TreeViewSelectionChangedEventArgs args)
    {
        if (_initializing || sender.SelectedNode is not { } node || !_entries.TryGetValue(node, out var entry)) return;
        _selectedEntry = entry;
        _folderNode = entry.Kind switch
        {
            ExplorerKind.BlobFolder or ExplorerKind.TableFolder => node,
            ExplorerKind.BlobContainer or ExplorerKind.Table => node.Parent,
            _ => null
        };
        _operations = entry.Connection is null ? null : new StorageOperations(entry.Group, entry.Connection, Handle);
        ClearItems();
        UpdateWorkspace();
        if (entry.Kind is ExplorerKind.BlobFolder or ExplorerKind.TableFolder)
        {
            if (!node.IsExpanded) node.IsExpanded = true;
        }
        else if (Resource is not null) await LoadPageAsync(false);
    }

    private async void Explorer_Expanding(TreeView sender, TreeViewExpandingEventArgs args)
    {
        if (_initializing || !args.Node.HasUnrealizedChildren || !_entries.TryGetValue(args.Node, out var entry)) return;
        if (entry.Kind is ExplorerKind.BlobFolder or ExplorerKind.TableFolder)
            await LoadFolderAsync(args.Node, entry);
    }

    private async Task LoadFolderAsync(TreeViewNode node, ExplorerEntry entry)
    {
        node.HasUnrealizedChildren = false;
        var operations = new StorageOperations(entry.Group, entry.Connection!, Handle);
        var success = await RunAsync(async () =>
        {
            var names = entry.Kind == ExplorerKind.BlobFolder ? await operations.ContainersAsync() : await operations.TablesAsync();
            foreach (var child in node.Children) _entries.Remove(child);
            node.Children.Clear();
            foreach (var name in names)
            {
                var kind = entry.Kind == ExplorerKind.BlobFolder ? ExplorerKind.BlobContainer : ExplorerKind.Table;
                node.Children.Add(MakeNode(new ExplorerEntry { Kind = kind, Group = entry.Group, Connection = entry.Connection, Name = name }, name, kind == ExplorerKind.BlobContainer ? "\uE8B7" : "\uE80A"));
            }
            node.IsExpanded = true;
        });
        if (!success) node.HasUnrealizedChildren = true;
    }

    private static Windows.UI.Color GroupColor(ConnectionGroup group)
    {
        var value = group.Color;
        if (value.Length == 7 && uint.TryParse(value[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
            return ColorHelper.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        return ColorHelper.FromArgb(255, 122, 117, 116);
    }

    private void UpdateWorkspace()
    {
        var inFolder = _selectedEntry?.Kind is ExplorerKind.BlobFolder or ExplorerKind.TableFolder or ExplorerKind.BlobContainer or ExplorerKind.Table;
        Welcome.Visibility = inFolder ? Visibility.Collapsed : Visibility.Visible;
        Workspace.Visibility = inFolder ? Visibility.Visible : Visibility.Collapsed;
        if (Group is null)
        {
            TitleGroupBadge.Visibility = Visibility.Collapsed;
            AppTitleBar.Background = null;
            StatusBar.Background = null;
            StatusContext.Text = "";
            Status.Text = "Create a group to get started.";
            return;
        }
        var color = GroupColor(Group);
        var foreground = (0.2126 * color.R + 0.7152 * color.G + 0.0722 * color.B) > 160 ? Colors.Black : Colors.White;
        var brush = new SolidColorBrush(color);
        var textBrush = new SolidColorBrush(foreground);
        AppTitleBar.Background = new SolidColorBrush(ColorHelper.FromArgb(70, color.R, color.G, color.B));
        TitleGroupBadge.Background = brush;
        TitleGroupText.Foreground = textBrush;
        TitleGroupText.Text = Group.ToString().ToUpperInvariant();
        TitleGroupBadge.Visibility = Visibility.Visible;
        TitleContext.Text = Connection?.Name ?? "";
        Toolbar.BorderBrush = brush;
        AddItem.Background = brush;
        AddItem.Foreground = textBrush;
        StatusBar.Background = brush;
        Status.Foreground = StatusContext.Foreground = textBrush;
        StatusContext.Text = Connection is null ? Group.ToString() : $"{Group}  |  {Connection.Name}";
        ReadOnlyBadge.Background = brush;
        ReadOnlyText.Foreground = textBrush;
        ReadOnlyBadge.Visibility = Group.IsReadOnly ? Visibility.Visible : Visibility.Collapsed;
        Status.Text = Connection is null ? "Select an account or add one to this group." : "Select a container or table in the explorer.";
        if (!inFolder) return;
        WorkspaceTitle.Text = Resource ?? (IsBlobs ? "Blob containers" : "Tables");
        WorkspaceSubtitle.Text = $"{Connection?.Name}  /  {(IsBlobs ? "Blob storage" : "Table storage")}";
        AddText.Text = IsBlobs ? "Upload" : "Add entity";
        OpenText.Text = IsBlobs ? "Download" : "Edit entity";
        AutomationProperties.SetName(AddItem, AddText.Text);
        AutomationProperties.SetName(OpenItem, OpenText.Text);
        CopyItem.Visibility = IsBlobs ? Visibility.Visible : Visibility.Collapsed;
        FilterPanel.Visibility = IsBlobs ? Visibility.Collapsed : Visibility.Visible;
        CreateResource.Content = IsBlobs ? "Create container" : "Create table";
        DeleteResource.Content = IsBlobs ? "Delete container" : "Delete table";
        Items.ItemTemplate = (DataTemplate)Root.Resources[IsBlobs ? "BlobTemplate" : "EntityTemplate"];
        ColumnHeaders.ColumnDefinitions[0].Width = new GridLength(IsBlobs ? 3 : 1, GridUnitType.Star);
        ColumnHeaders.ColumnDefinitions[1].Width = IsBlobs ? new GridLength(100) : new GridLength(1, GridUnitType.Star);
        ColumnOne.Text = IsBlobs ? "Name" : "Partition key";
        ColumnTwo.Text = IsBlobs ? "Size" : "Row key";
        ItemHint.Text = Resource is null ? $"Select a {(IsBlobs ? "container" : "table")} in the explorer." : "No items on this page.";
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        var selected = Items.SelectedItems.Count > 0;
        var writable = Group?.IsReadOnly == false;
        AddItem.IsEnabled = Resource is not null && writable;
        OpenItem.IsEnabled = Resource is not null && selected && (IsBlobs || writable);
        CopyItem.IsEnabled = Resource is not null && selected;
        DeleteItem.IsEnabled = Resource is not null && selected && writable;
        CreateResource.IsEnabled = _operations is not null && writable;
        DeleteResource.IsEnabled = Resource is not null && writable;
    }

    private void Items_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    private ContentDialog Dialog(string title, object content, string primary = "Save") => new()
    {
        XamlRoot = Root.XamlRoot, Title = title, Content = content,
        PrimaryButtonText = primary, CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Primary
    };

    private async Task ErrorAsync(string message, Exception ex)
    {
        Status.Text = message;
        await new ContentDialog { XamlRoot = Root.XamlRoot, Title = "AzStorageZilla", Content = $"{message}\n\n{ex.Message}", CloseButtonText = "OK" }.ShowAsync();
    }

    private async Task<bool> ConfirmAsync(string title, string message, CommandExampleSet? examples = null, string primary = "Delete")
    {
        var panel = new StackPanel { Width = 440, Spacing = 10 };
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap });
        if (examples is not null) CommandPreviewView.AddTo(panel, () => examples);
        return await Dialog(title, new ScrollViewer { Content = panel, MaxHeight = 620 }, primary).ShowAsync() == ContentDialogResult.Primary;
    }

    private async Task<bool> RunAsync(Func<Task> action)
    {
        try
        {
            Surface.IsEnabled = false;
            Status.Text = "Working...";
            await action();
            Status.Text = "Ready.";
            return true;
        }
        catch (Exception ex)
        {
            Surface.IsEnabled = true;
            await ErrorAsync("Operation failed.", ex);
            return false;
        }
        finally { Surface.IsEnabled = true; }
    }

    private async void AddGroup_Click(object sender, RoutedEventArgs e) => await EditGroupAsync(null);
    private async void EditGroup_Click(object sender, RoutedEventArgs e) { if (Group is not null) await EditGroupAsync(Group); }

    private async void RemoveGroup_Click(object sender, RoutedEventArgs e)
    {
        if (Group is null || !await ConfirmAsync("Remove group", $"Remove {Group.Name} and its saved accounts from this app? Azure data is not deleted.")) return;
        var group = Group;
        var index = _groups.IndexOf(group);
        _groups.Remove(group);
        try
        {
            _store.Save(_groups);
            RebuildExplorer();
        }
        catch (Exception ex) { _groups.Insert(index, group); _initializing = false; await ErrorAsync("Could not save groups.", ex); }
    }

    private async Task EditGroupAsync(ConnectionGroup? group)
    {
        var name = new TextBox { Header = "Name", Text = group?.Name ?? "" };
        var color = new TextBox { Header = "Colour (#RRGGBB)", Text = group?.Color ?? "#2EA043" };
        var readOnly = new CheckBox { Content = "Read-only (blocks writes in this app)", IsChecked = group?.IsReadOnly ?? false };
        var panel = new StackPanel { Spacing = 8, Width = 380 };
        panel.Children.Add(name); panel.Children.Add(color); panel.Children.Add(readOnly);
        if (await Dialog(group is null ? "Add group" : "Edit group", panel).ShowAsync() != ContentDialogResult.Primary) return;
        if (string.IsNullOrWhiteSpace(name.Text) || color.Text.Length != 7 || color.Text[0] != '#' || !uint.TryParse(color.Text[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _))
        {
            await ErrorAsync("Enter a group name and a colour in #RRGGBB format.", new ArgumentException("Invalid group."));
            return;
        }
        var isNew = group is null;
        group ??= new ConnectionGroup();
        var previousName = group.Name;
        var previousColor = group.Color;
        var previousReadOnly = group.IsReadOnly;
        group.Name = name.Text.Trim(); group.Color = color.Text; group.IsReadOnly = readOnly.IsChecked == true;
        if (!_groups.Contains(group)) _groups.Add(group);
        try
        {
            _store.Save(_groups);
            RebuildExplorer(group);
        }
        catch (Exception ex)
        {
            if (isNew) _groups.Remove(group);
            else { group.Name = previousName; group.Color = previousColor; group.IsReadOnly = previousReadOnly; }
            _initializing = false;
            await ErrorAsync("Could not save groups.", ex);
        }
    }

    private async void AddConnection_Click(object sender, RoutedEventArgs e) { if (Group is not null) await EditConnectionAsync(null); }
    private async void EditConnection_Click(object sender, RoutedEventArgs e) { if (Connection is not null) await EditConnectionAsync(Connection); }

    private async Task EditConnectionAsync(StorageConnection? existing)
    {
        var group = Group!;
        var name = new TextBox { Header = "Display name", Text = existing?.Name ?? "" };
        var auth = new ComboBox { Header = "Authentication", ItemsSource = Enum.GetValues<AuthenticationMode>(), SelectedItem = existing?.Authentication ?? AuthenticationMode.ConnectionString, HorizontalAlignment = HorizontalAlignment.Stretch };
        var account = new TextBox { Header = "Storage account name (Entra)", Text = existing?.AccountName ?? "" };
        var secret = new PasswordBox { Header = "Connection string", Password = existing?.Secret ?? "" };
        var blob = new PasswordBox { Header = "Blob service SAS URL", Password = existing?.BlobEndpoint ?? "" };
        var table = new PasswordBox { Header = "Table service SAS URL", Password = existing?.TableEndpoint ?? "" };
        var panel = new StackPanel { Spacing = 8, Width = 420 };
        panel.Children.Add(name); panel.Children.Add(auth); panel.Children.Add(account); panel.Children.Add(secret); panel.Children.Add(blob); panel.Children.Add(table);
        void UpdateFields()
        {
            var mode = (AuthenticationMode)auth.SelectedItem;
            account.Visibility = mode is AuthenticationMode.Interactive or AuthenticationMode.Default ? Visibility.Visible : Visibility.Collapsed;
            secret.Visibility = mode == AuthenticationMode.ConnectionString ? Visibility.Visible : Visibility.Collapsed;
            blob.Visibility = table.Visibility = mode == AuthenticationMode.SasEndpoints ? Visibility.Visible : Visibility.Collapsed;
        }
        auth.SelectionChanged += (_, _) => UpdateFields();
        UpdateFields();
        if (await Dialog(existing is null ? "Add storage account" : "Edit storage account", panel).ShowAsync() != ContentDialogResult.Primary) return;
        if (string.IsNullOrWhiteSpace(name.Text)) { await ErrorAsync("Enter a display name.", new ArgumentException("Name is required.")); return; }
        var connection = existing ?? new StorageConnection();
        var previous = new StorageConnection { Name = connection.Name, Authentication = connection.Authentication, AccountName = connection.AccountName, Secret = connection.Secret, BlobEndpoint = connection.BlobEndpoint, TableEndpoint = connection.TableEndpoint };
        connection.Name = name.Text.Trim(); connection.Authentication = (AuthenticationMode)auth.SelectedItem;
        connection.AccountName = account.Text.Trim(); connection.Secret = secret.Password.Trim();
        connection.BlobEndpoint = blob.Password.Trim(); connection.TableEndpoint = table.Password.Trim();
        if (existing is null) group.Connections.Add(connection);
        try
        {
            _store.Save(_groups);
            RebuildExplorer(group, connection);
        }
        catch (Exception ex)
        {
            if (existing is null) group.Connections.Remove(connection);
            else
            {
                connection.Name = previous.Name; connection.Authentication = previous.Authentication; connection.AccountName = previous.AccountName;
                connection.Secret = previous.Secret; connection.BlobEndpoint = previous.BlobEndpoint; connection.TableEndpoint = previous.TableEndpoint;
            }
            _initializing = false;
            await ErrorAsync("Could not save the connection.", ex);
        }
    }

    private async void RemoveConnection_Click(object sender, RoutedEventArgs e)
    {
        if (Group is null || Connection is null || !await ConfirmAsync("Remove account", $"Remove {Connection.Name} from this app? Azure data is not deleted.")) return;
        var group = Group;
        var connection = Connection;
        var index = group.Connections.IndexOf(connection);
        group.Connections.Remove(connection);
        try { _store.Save(_groups); RebuildExplorer(group); }
        catch (Exception ex) { group.Connections.Insert(index, connection); await ErrorAsync("Could not save connections.", ex); }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (Resource is not null) await LoadPageAsync(false);
        else await RefreshResourcesAsync();
    }

    private async Task RefreshResourcesAsync()
    {
        if (_folderNode is null || !_entries.TryGetValue(_folderNode, out var entry)) return;
        Explorer.SelectedNode = _folderNode;
        ClearItems();
        await LoadFolderAsync(_folderNode, entry);
    }

    private void ClearItems()
    {
        Items.ItemsSource = null; _continuation = null; _pageFilter = null; Next.IsEnabled = false;
        PageSummary.Text = "";
        ItemHint.Visibility = Visibility.Visible;
    }

    private async Task LoadPageAsync(bool next)
    {
        if (_operations is null || Resource is null) return;
        var filter = next ? _pageFilter : Filter.Text;
        await RunAsync(async () =>
        {
            if (IsBlobs)
            {
                var page = await _operations.BlobsAsync(Resource, next ? _continuation : null);
                Items.ItemsSource = page.Values.Select(x => new BlobRow { Blob = x }).ToList();
                _continuation = page.ContinuationToken;
            }
            else
            {
                var page = await _operations.EntitiesAsync(Resource, filter, next ? _continuation : null);
                Items.ItemsSource = page.Values.Select(x => new EntityRow { Entity = x }).ToList();
                _continuation = page.ContinuationToken;
                _pageFilter = filter;
            }
            Next.IsEnabled = !string.IsNullOrEmpty(_continuation);
            ItemHint.Text = "No items on this page.";
            ItemHint.Visibility = Items.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            PageSummary.Text = $"{Items.Items.Count:N0} shown" + (Next.IsEnabled ? "  ·  more available" : "");
            UpdateButtons();
        });
    }

    private async void Next_Click(object sender, RoutedEventArgs e) => await LoadPageAsync(true);
    private async void ApplyFilter_Click(object sender, RoutedEventArgs e) { if (!IsBlobs) await LoadPageAsync(false); }
    private async void Filter_KeyDown(object sender, KeyRoutedEventArgs e) { if (e.Key == VirtualKey.Enter && !IsBlobs) await LoadPageAsync(false); }

    private async Task<string?> PromptAsync(string title, string label, string value = "", Func<string, CommandExampleSet?>? examples = null)
    {
        var input = new TextBox { Header = label, Text = value, Width = 380 };
        var panel = new StackPanel { Width = 420, Spacing = 10 };
        panel.Children.Add(input);
        if (examples is not null)
        {
            var refresh = CommandPreviewView.AddTo(panel, () => examples(input.Text));
            input.TextChanged += (_, _) => refresh();
        }
        return await Dialog(title, new ScrollViewer { Content = panel, MaxHeight = 620 }, "OK").ShowAsync() == ContentDialogResult.Primary ? input.Text : null;
    }

    private async void CreateResource_Click(object sender, RoutedEventArgs e)
    {
        if (_operations is null || Connection is null) return;
        var account = CommandExamples.AccountName(Connection);
        var command = IsBlobs ? StorageCommand.CreateContainer : StorageCommand.CreateTable;
        var name = await PromptAsync(IsBlobs ? "Create container" : "Create table", "Name", examples: value =>
            string.IsNullOrWhiteSpace(value) ? null : CommandExamples.Create(new CommandExampleRequest { Command = command, Account = account, Resource = value }));
        if (string.IsNullOrWhiteSpace(name)) return;
        if (await RunAsync(async () => { if (IsBlobs) await _operations.CreateContainerAsync(name); else await _operations.CreateTableAsync(name); }))
            await RefreshResourcesAsync();
    }

    private async void DeleteResource_Click(object sender, RoutedEventArgs e)
    {
        if (_operations is null || Resource is null || Connection is null) return;
        var name = Resource;
        var examples = CommandExamples.Create(new CommandExampleRequest
        {
            Command = IsBlobs ? StorageCommand.DeleteContainer : StorageCommand.DeleteTable,
            Account = CommandExamples.AccountName(Connection), Resource = name
        });
        if (!await ConfirmAsync("Delete resource", $"Delete {name} and all its contents? This cannot be undone.", examples)) return;
        if (await RunAsync(async () => { if (IsBlobs) await _operations.DeleteContainerAsync(name); else await _operations.DeleteTableAsync(name); }))
            await RefreshResourcesAsync();
    }

    private async void AddItem_Click(object sender, RoutedEventArgs e)
    {
        if (_operations is null || Resource is null || Connection is null) return;
        if (!IsBlobs) { await EditEntityAsync(null); return; }
        var picker = new FileOpenPicker(); picker.FileTypeFilter.Add("*"); WinRT.Interop.InitializeWithWindow.Initialize(picker, Handle);
        var file = await picker.PickSingleFileAsync();
        if (file is null) return;
        var account = CommandExamples.AccountName(Connection);
        var container = Resource;
        var name = await PromptAsync("Upload blob", "Blob name", file.Name, value =>
            string.IsNullOrWhiteSpace(value) ? null : CommandExamples.Create(new CommandExampleRequest
            {
                Command = StorageCommand.UploadBlob, Account = account, Resource = container, Blob = value, FilePath = file.Path
            }));
        if (string.IsNullOrWhiteSpace(name)) return;
        if (await RunAsync(() => _operations.UploadAsync(Resource, name, file.Path, false)))
            await LoadPageAsync(false);
    }

    private async void OpenItem_Click(object sender, RoutedEventArgs e)
    {
        if (_operations is null || Resource is null || Connection is null) return;
        if (!IsBlobs) { if (Items.SelectedItem is EntityRow entity) await EditEntityAsync(entity.Entity); return; }
        if (Items.SelectedItem is not BlobRow row) return;
        var fileName = Path.GetFileName(row.Blob.Name);
        var extension = Path.GetExtension(fileName);
        if (string.IsNullOrEmpty(extension)) extension = ".bin";
        var picker = new FileSavePicker { SuggestedFileName = fileName };
        picker.FileTypeChoices.Add("File", new List<string> { extension }); WinRT.Interop.InitializeWithWindow.Initialize(picker, Handle);
        var file = await picker.PickSaveFileAsync();
        if (file is not null) await RunAsync(() => _operations.DownloadAsync(Resource, row.Blob.Name, file.Path));
    }

    private async Task EditEntityAsync(TableEntity? original)
    {
        if (_operations is null || Resource is null || Connection is null) return;
        var input = new TextBox
        {
            Header = "Entity JSON",
            AcceptsReturn = true, Text = EntityDocument.Serialize(original ?? new TableEntity("", "")),
            FontFamily = new FontFamily("Consolas"), Width = 450, Height = 240, TextWrapping = TextWrapping.NoWrap
        };
        var panel = new StackPanel { Spacing = 10, Width = 450 };
        panel.Children.Add(input);
        panel.Children.Add(new TextBlock
        {
            Text = "Property types: String, Boolean, Int32, Int64, Double, Guid, DateTime, Binary",
            TextWrapping = TextWrapping.Wrap
        });
        var account = CommandExamples.AccountName(Connection);
        var table = Resource;
        var refresh = CommandPreviewView.AddTo(panel, () =>
        {
            var entity = EntityDocument.Parse(input.Text);
            if (original is not null && (entity.PartitionKey != original.PartitionKey || entity.RowKey != original.RowKey))
                throw new FormatException("PartitionKey and RowKey cannot be changed.");
            return CommandExamples.Create(new CommandExampleRequest
            {
                Command = original is null ? StorageCommand.InsertEntity : StorageCommand.UpdateEntity,
                Account = account, Resource = table, Entity = entity, ETag = original?.ETag.ToString() ?? ""
            });
        });
        input.TextChanged += (_, _) => refresh();
        if (await Dialog(original is null ? "Add entity" : "Edit entity", new ScrollViewer { Content = panel, MaxHeight = 650 }).ShowAsync() != ContentDialogResult.Primary) return;
        if (await RunAsync(async () =>
        {
            var entity = EntityDocument.Parse(input.Text);
            if (original is null) await _operations.AddEntityAsync(Resource, entity);
            else
            {
                if (entity.PartitionKey != original.PartitionKey || entity.RowKey != original.RowKey)
                    throw new InvalidOperationException("PartitionKey and RowKey cannot be changed. Add a new entity instead.");
                await _operations.UpdateEntityAsync(Resource, entity, original.ETag);
            }
        }))
            await LoadPageAsync(false);
    }

    private async void DeleteItem_Click(object sender, RoutedEventArgs e)
    {
        if (_operations is null || Resource is null || Connection is null) return;
        if (IsBlobs && Items.SelectedItem is BlobRow blob)
        {
            var examples = CommandExamples.Create(new CommandExampleRequest
            {
                Command = StorageCommand.DeleteBlob, Account = CommandExamples.AccountName(Connection), Resource = Resource, Blob = blob.Blob.Name
            });
            if (!await ConfirmAsync("Delete blob", $"Delete {blob.Blob.Name}, including its snapshots?", examples)) return;
            if (!await RunAsync(() => _operations.DeleteBlobAsync(Resource, blob.Blob.Name))) return;
        }
        else if (!IsBlobs && Items.SelectedItem is EntityRow entity)
        {
            var examples = CommandExamples.Create(new CommandExampleRequest
            {
                Command = StorageCommand.DeleteEntity, Account = CommandExamples.AccountName(Connection),
                Resource = Resource, Entity = entity.Entity, ETag = entity.Entity.ETag.ToString()
            });
            if (!await ConfirmAsync("Delete entity", $"Delete {entity.Entity.PartitionKey} / {entity.Entity.RowKey}?", examples)) return;
            if (!await RunAsync(() => _operations.DeleteEntityAsync(Resource, entity.Entity))) return;
        }
        else return;
        await LoadPageAsync(false);
    }

    private async void CopyItem_Click(object sender, RoutedEventArgs e)
    {
        if (_operations is null || Resource is null || Connection is null) return;
        var blobs = Items.SelectedItems.OfType<BlobRow>().Select(x => x.Blob.Name).ToList();
        if (blobs.Count == 0) return;
        var source = _operations; var sourceContainer = Resource;
        var sourceAccount = CommandExamples.AccountName(Connection);
        var group = new ComboBox { Header = "Destination group", ItemsSource = _groups, SelectedItem = Group, HorizontalAlignment = HorizontalAlignment.Stretch };
        var account = new ComboBox { Header = "Destination account", HorizontalAlignment = HorizontalAlignment.Stretch };
        void SelectDestinationGroup()
        {
            account.ItemsSource = (group.SelectedItem as ConnectionGroup)?.Connections;
            account.SelectedIndex = account.Items.Count > 0 ? 0 : -1;
        }
        group.SelectionChanged += (_, _) => SelectDestinationGroup();
        SelectDestinationGroup();
        var container = new TextBox { Header = "Destination container name" };
        var name = new TextBox { Header = blobs.Count == 1 ? "Destination blob name" : "Optional destination prefix", Text = blobs.Count == 1 ? blobs[0] : "" };
        var info = new TextBlock { Text = $"Copying {blobs.Count} blob(s) using each account's credentials. Existing blobs are never overwritten. Copies run sequentially and stop on error; earlier copies remain. Metadata and content headers are copied, not versions, snapshots or tags.", TextWrapping = TextWrapping.Wrap };
        var panel = new StackPanel { Width = 420, Spacing = 8 };
        panel.Children.Add(group); panel.Children.Add(account); panel.Children.Add(container); panel.Children.Add(name); panel.Children.Add(info);
        var refresh = CommandPreviewView.AddTo(panel, () =>
        {
            if (account.SelectedItem is not StorageConnection target || string.IsNullOrWhiteSpace(container.Text) || (blobs.Count == 1 && string.IsNullOrWhiteSpace(name.Text)))
                return null;
            return CommandExamples.Create(new CommandExampleRequest
            {
                Command = StorageCommand.CopyBlobs, Account = sourceAccount, Resource = sourceContainer,
                DestinationAccount = CommandExamples.AccountName(target), DestinationContainer = container.Text.Trim(),
                Copies = blobs.Select(blob => new BlobCopyExample { SourceName = blob, DestinationName = blobs.Count == 1 ? name.Text : name.Text + blob }).ToList()
            });
        });
        group.SelectionChanged += (_, _) => refresh();
        account.SelectionChanged += (_, _) => refresh();
        container.TextChanged += (_, _) => refresh();
        name.TextChanged += (_, _) => refresh();
        if (await Dialog("Copy blob", new ScrollViewer { Content = panel, MaxHeight = 620 }, "Copy").ShowAsync() != ContentDialogResult.Primary) return;
        if (group.SelectedItem is not ConnectionGroup targetGroup || account.SelectedItem is not StorageConnection target || string.IsNullOrWhiteSpace(container.Text) || (blobs.Count == 1 && string.IsNullOrWhiteSpace(name.Text)))
        {
            await ErrorAsync("Choose a destination account, container and blob name.", new ArgumentException("Incomplete destination.")); return;
        }
        var destination = new StorageOperations(targetGroup, target, Handle);
        await RunAsync(async () =>
        {
            var completed = 0;
            foreach (var blob in blobs)
            {
                var targetName = blobs.Count == 1 ? name.Text : name.Text + blob;
                try { await source.CopyBlobToAsync(sourceContainer, blob, destination, container.Text.Trim(), targetName); }
                catch (Exception ex) { throw new InvalidOperationException($"Copied {completed} of {blobs.Count} blobs. Failed on '{blob}': {ex.Message}", ex); }
                completed++;
            }
        });
    }
}
