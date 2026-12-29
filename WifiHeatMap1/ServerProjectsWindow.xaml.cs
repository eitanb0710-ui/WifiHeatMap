using System;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using WifiHeatMap.Networking;

namespace WifiHeatMap1;

public partial class ServerProjectsWindow : Window
{
    private readonly WifiMapProject? _snapshot;
    private readonly byte[]? _image;
    private readonly long? _currentId;
    internal LoadedWifiMapProject? OpenedProject { get; private set; }
    internal long? OpenedId { get; private set; }
    internal string? OpenedName { get; private set; }
    internal long? SavedCurrentId { get; private set; }
    internal string? SavedCurrentName { get; private set; }
    internal bool DeletedCurrent { get; private set; }
    internal string? RenamedCurrentName { get; private set; }

    internal ServerProjectsWindow(WifiMapProject? snapshot, byte[]? image, long? currentId)
    {
        InitializeComponent();
        _snapshot = snapshot;
        _image = image;
        _currentId = currentId;
        SaveNewButton.IsEnabled = UpdateButton.IsEnabled = snapshot is not null && image is not null;
        Loaded += async (_,_) => await RunAsync(RefreshAsync);
    }

    private ProjectSummary? Selected => ProjectsList.SelectedItem as ProjectSummary;
    private static string Id(long value) => value.ToString(CultureInfo.InvariantCulture);
    private string NameValue()
    {
        string name = NameBox.Text.Trim();
        if (name.Length == 0) throw new InvalidOperationException("Enter a project name.");
        return name;
    }

    private async Task RunAsync(Func<Task> action)
    {
        IsEnabled = false;
        try { await action(); }
        catch (Exception ex) { StatusText.Text = ex.Message; }
        finally { IsEnabled = true; }
    }

    private static string Token() => SessionService.CurrentToken ??
        throw new InvalidOperationException("Sign in again before managing server projects.");

    private static void Ensure(ProtocolResponse response)
    {
        if (response.Success) return;
        throw new InvalidOperationException(response.Code switch
        {
            "InvalidSession" => "Session expired. Log out and sign in again.",
            "InvalidProject" => "Project rejected. Check the file size and contents or the 20-project limit.",
            "NotFound" => "Project not found or no longer available.",
            "Busy" => "Server is busy. Please retry.",
            "ProjectTooLarge" => "Project exceeds the server transfer limit.",
            _ => "Server request failed: " + response.Code
        });
    }

    private async Task RefreshAsync()
    {
        var r = await NetworkClient.SendAsync("LIST_PROJECTS", Token());
        Ensure(r);
        ProjectsList.ItemsSource = r.Projects ?? Array.Empty<ProjectSummary>();
        StatusText.Text = $"{ProjectsList.Items.Count} project(s). Server transfers support up to 8 MiB of JSON; local files support larger plans.";
    }

    private void ProjectsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Selected is not null) NameBox.Text = Selected.Name;
    }
    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RunAsync(RefreshAsync);

    private async Task SaveAsync(bool update)
    {
        if (_snapshot is null || _image is null) throw new InvalidOperationException("Load a floor plan first.");
        var selected = Selected;
        if (update && selected is null) throw new InvalidOperationException("Select a project to overwrite.");
        if (update && MessageBox.Show("Replace the selected server project with the current map?", "Overwrite",
            MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        string name = NameValue();
        string json = await Task.Run(() => ProjectStorage.Serialize(_snapshot,_image, compact: true));
        if (Encoding.UTF8.GetByteCount(json) > FrameCodec.MaxProjectBytes)
            throw new InvalidOperationException("This map is too large for server storage. Save a local .wifimap file instead.");
        string[] args = update ? new[] {Token(),Id(selected!.Id),name} : new[] {Token(),name};
        var result = await NetworkClient.ExchangeAsync(update ? "UPDATE_PROJECT" : "SAVE_PROJECT",args,json);
        Ensure(result.Response);
        SavedCurrentId = result.Response.ProjectId ?? throw new InvalidOperationException("Missing project ID.");
        SavedCurrentName = name;
        RenamedCurrentName = null;
        DeletedCurrent = false;
        await RefreshAsync();
        StatusText.Text = "Current project saved on server.";
    }
    private async void SaveNew_Click(object sender, RoutedEventArgs e) => await RunAsync(() => SaveAsync(false));
    private async void Update_Click(object sender, RoutedEventArgs e) => await RunAsync(() => SaveAsync(true));

    private async void Open_Click(object sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        var selected = Selected ?? throw new InvalidOperationException("Select a project.");
        var result = await NetworkClient.ExchangeAsync("LOAD_PROJECT",new[] {Token(),Id(selected.Id)},null);
        Ensure(result.Response);
        OpenedProject = await Task.Run(() => ProjectStorage.Deserialize(result.Json ?? ""));
        OpenedId = selected.Id;
        OpenedName = selected.Name;
        Close();
    });

    private async void Rename_Click(object sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        var selected = Selected ?? throw new InvalidOperationException("Select a project.");
        string name = NameValue();
        Ensure(await NetworkClient.SendAsync("RENAME_PROJECT",Token(),Id(selected.Id),name));
        if (SavedCurrentId == selected.Id) SavedCurrentName = name;
        else if (_currentId == selected.Id) RenamedCurrentName = name;
        await RefreshAsync();
        StatusText.Text = "Project renamed.";
    });

    private async void Delete_Click(object sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        var selected = Selected ?? throw new InvalidOperationException("Select a project.");
        if (MessageBox.Show("Permanently delete the selected server project? Local files are unaffected.",
            "Delete project",MessageBoxButton.YesNo,MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        Ensure(await NetworkClient.SendAsync("DELETE_PROJECT",Token(),Id(selected.Id)));
        if (SavedCurrentId == selected.Id) { SavedCurrentId = null; SavedCurrentName = null; DeletedCurrent = true; }
        if (_currentId == selected.Id) DeletedCurrent = true;
        await RefreshAsync();
        StatusText.Text = "Project deleted.";
    });

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
