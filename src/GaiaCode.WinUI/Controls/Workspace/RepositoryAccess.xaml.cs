using GaiaCode.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace GaiaCode.Controls;

public sealed partial class RepositoryAccess : UserControl
{
    private readonly Window owner;
    private bool Revoke => this.Mode.SelectedItem == this.Mode.Items[1];

    public RepositoryAccess(Window window)
    {
        owner = window;
        InitializeComponent();
        Describe();
        var installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GAIA Local Agent Preview", "gaia-local-agent.exe");
        if (File.Exists(installed)) Executable.Text = installed;
    }

    public LocalGrant Read() => new(
        Executable.Text, Config.Text.Trim(), Handle.Text.Trim(), Revoke,
        Repository.Text, Branch.Text.Trim(), Worktrees.Text,
        CheckSettings.IsExpanded ? Check.Text.Trim() : "", CheckSettings.IsExpanded ? Image.Text.Trim() : "");

    private void ChangeMode(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (Grant != null) Describe();
    }

    private void Describe()
    {
        Issue.Visibility = Visibility.Collapsed;
        Grid.SetColumnSpan(Handle, Revoke ? 2 : 1);
        Branch.Visibility = Grant.Visibility = Revoke ? Visibility.Collapsed : Visibility.Visible;
        Intro.Text = Revoke
            ? "Remove a local grant from the selected configuration. Choose the existing private configuration and enter its handle."
            : "Choose a trusted executable and a private folder for this device’s configuration. The agent can create the JSON file there. Keep it outside the repository and worktrees.";
    }

    public void ShowIssue(string message)
    {
        this.Issue.Text = message;
        this.Issue.Visibility = Visibility.Visible;
        this.Issue.StartBringIntoView();
    }

    private async void Browse(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: string section }) return;
        var window = WinRT.Interop.WindowNative.GetWindowHandle(owner);
        try
        {
            if (section == "Agent")
            {
                var picker = new FileOpenPicker();
                picker.FileTypeFilter.Add(".exe");
                WinRT.Interop.InitializeWithWindow.Initialize(picker, window);
                var file = await picker.PickSingleFileAsync();
                if (file != null) Executable.Text = file.Path;
                return;
            }
            var folders = new FolderPicker();
            folders.FileTypeFilter.Add("*");
            WinRT.Interop.InitializeWithWindow.Initialize(folders, window);
            var folder = await folders.PickSingleFolderAsync();
            if (folder == null) return;
            switch (section)
            {
                case "Config": Config.Text = Path.Combine(folder.Path, "gaia-code.json"); break;
                case "Repo": Repository.Text = folder.Path; break;
                case "Worktrees": Worktrees.Text = folder.Path; break;
            }
        }
        catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException
            or System.Runtime.InteropServices.COMException)
        {
            ShowIssue("Unable to open the Windows picker. Please try again.");
        }
    }
}
