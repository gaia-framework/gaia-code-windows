using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace GaiaCode.Controls;

/// <summary>One control per tool. Closing a tab never discards a file or ends a shell.</summary>
public sealed partial class WorkspaceTabs : UserControl
{
    private bool changing;
    private TabViewItem? current;

    internal List<TabViewItem> Items { get; } =
    [
        Tool("Changes", "\uE8A5"),
        Tool("Checks", "\uE930"),
        Tool("Files", "\uE8B7"),
        Tool("App", "\uECAA"),
        Tool("Terminal", "\uE756"),
        Tool("Side chat", "\uE8F2"),
        Tool("Browser", "\uE774")
    ];

    internal int OpenCount => Strip.TabItems.Count;

    internal event Action? Changed;

    internal event Action? LastClosed;

    public WorkspaceTabs()
    {
        InitializeComponent();
        Strip.Loaded += (_, _) => SelectedItem = current ?? Items[0];
        SelectedItem = Items[0];
    }

    internal TabViewItem? SelectedItem
    {
        get => current;
        set
        {
            if (value == null || value.Visibility != Visibility.Visible)
                return;

            changing = true;
            try
            {
                if (!Strip.TabItems.Contains(value))
                    Strip.TabItems.Add(value);

                Strip.SelectedItem = value;
            }
            finally
            {
                changing = false;
            }

            Select(value);
        }
    }

    internal void Reset()
    {
        SelectedItem = Items[0];
        foreach (var item in Strip.TabItems.OfType<TabViewItem>().Where(item => item != current).ToArray())
            Strip.TabItems.Remove(item);
    }

    internal void RefreshTools()
    {
        // The server can revoke an individual capability on a session refresh.
        if (current?.Visibility != Visibility.Visible)
            SelectedItem = Items[0];

        foreach (var item in Items)
            if (item.Visibility != Visibility.Visible)
                Strip.TabItems.Remove(item);
    }

    private static TabViewItem Tool(string name, string glyph) => new()
    {
        Header = name,
        IconSource = new FontIconSource { Glyph = glyph },
        IsClosable = true
    };

    private void Choose(object sender, SelectionChangedEventArgs args)
    {
        if (!changing && Strip.SelectedItem is TabViewItem selected)
            Select(selected);
    }

    private void Select(TabViewItem item)
    {
        if (current == item)
            return;

        current = item;
        Changed?.Invoke();
    }

    private void Remove(TabView sender, TabViewTabCloseRequestedEventArgs args) => Close(args.Tab);

    internal void Close(TabViewItem item)
    {
        if (!IsEnabled || !Strip.TabItems.Contains(item))
            return;

        if (Strip.TabItems.Count == 1)
        {
            LastClosed?.Invoke();
            Reset();
            return;
        }

        if (current == item)
        {
            var index = Strip.TabItems.IndexOf(item);
            SelectedItem = (TabViewItem)Strip.TabItems[index == 0 ? 1 : index - 1];
        }
        Strip.TabItems.Remove(item);
    }

    private void ShowMenu(TabView sender, object args)
    {
        var menu = new MenuFlyout();
        foreach (var item in Items.Where(item => item.Visibility == Visibility.Visible))
        {
            var state = Strip.TabItems.Contains(item) ? "Open" : "";
            var option = new MenuFlyoutItem
            {
                Text = item.Header.ToString(),
                Icon = new FontIcon { Glyph = ((FontIconSource)item.IconSource).Glyph },
                IsEnabled = current != item,
                KeyboardAcceleratorTextOverride = item == current ? "Active" : state
            };
            option.Click += (_, _) =>
            {
                if (!IsEnabled || item.Visibility != Visibility.Visible)
                    return;

                SelectedItem = item;
                item.Focus(FocusState.Keyboard);
            };
            menu.Items.Add(option);
        }

        menu.ShowAt(FindButton(Strip) ?? (FrameworkElement)Strip);
    }

    private static Button? FindButton(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is Button { Name: "AddButton" } button)
                return button;
            if (FindButton(child) is { } found)
                return found;
        }
        return null;
    }
}
