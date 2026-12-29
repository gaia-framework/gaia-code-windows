using GaiaCode.Models;
using GaiaCode.Services;
using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.System;

namespace GaiaCode.Controls;

public sealed partial class SharedBrowser
{
    private void InitializeKeys()
    {
        var keys = new MenuFlyout();
        foreach (var key in new[] { "Enter", "Tab", "Shift+Tab", "Escape", "Backspace", "Delete", "Space",
                     "ArrowUp", "ArrowDown", "ArrowLeft", "ArrowRight", "Home", "End", "PageUp", "PageDown" })
        {
            var item = new MenuFlyoutItem { Text = key };
            item.Click += async (_, _) => await SendAsync(new("key", Key: key));
            keys.Items.Add(item);
        }

        KeyButton.Flyout = keys;
    }

    private Task<bool> SendAsync(CodeBrowserCommand command) =>
        Model?.SendAsync(command) ?? Task.FromResult(false);

    private void ChangeTarget(object sender, SelectionChangedEventArgs args)
    {
        if (!binding && Model != null) PopulateTarget();
    }

    private void ChangeOrigin(object sender, SelectionChangedEventArgs args)
    {
        if (this.Origins.SelectedItem is string origin) this.StartAddress.Text = origin;
    }

    private string? InitialAddress => this.StartAddress.Visibility == Visibility.Visible ? this.StartAddress.Text.Trim() : null;

    private void AddressChanged(object sender, TextChangedEventArgs args) => UpdateAddresses();

    private void UpdateAddresses()
    {
        if (Model is not { } model) return;

        var selected = Targets.SelectedItem as CodeBrowserTarget;
        var waiting = selected?.Kind == WorkspaceKind && !model.WorkspaceReady;
        OpenButton.IsEnabled = model.CanOpen(selected, InitialAddress);
        StartHint.Visibility = Show(waiting || selected?.AllowsAddress(InitialAddress) is false);
        StartHint.Text = selected switch
        {
            { Kind: WorkspaceKind } when waiting => "You can open saved files once a turn finishes with a review snapshot.",
            { Kind: PrivateKind, Origins: [var site] } => $"Use {site} or a page on that site.",
            { Kind: PrivateKind } => "Use an approved HTTPS site above.",
            _ => "Use a relative path to a saved HTML, JavaScript or TypeScript file."
        };
        var valid = model.CurrentTarget is { Kind: PrivateKind or WorkspaceKind } destination
            ? destination.AllowsAddress(Address.Text.Trim()) : !string.IsNullOrWhiteSpace(Address.Text);
        Go.IsEnabled = valid && model.CanSend("navigate");
        NewTab.IsEnabled = valid && model.CanSend("newTab");
    }

    private void AddressKey(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key != VirtualKey.Enter) return;

        args.Handled = true;
        if (ReferenceEquals(sender, StartAddress) && OpenButton.IsEnabled) Open(sender, args);
        if (ReferenceEquals(sender, Address) && Go.IsEnabled) Navigate(sender, args);
    }

    private async void Open(object sender, RoutedEventArgs args)
    {
        if (Model == null || Targets.SelectedItem is not CodeBrowserTarget target) return;

        var size = BrowserViewport.Fit(ActualWidth - 2, Math.Max(160, ActualHeight - 180), 1);
        await Model.OpenAsync(target, InitialAddress, size ?? BrowserViewport.Legacy);
    }

    private async void Stop(object sender, RoutedEventArgs args) => await SendAsync(new("close"));

    private async void Take(object sender, RoutedEventArgs args) => await SendAsync(new("takeover"));

    private void HandoffOpening(object _, object __)
    {
        confirmingHandoff = Model?.CanSend("release") == true;
        ListSharedTabs(Model?.Session);
        HandoffScope.Text = Model?.Session switch
        {
            { Kind: ChromeKind, Tabs.Length: > 1 } page =>
                $"Your next prompt can use all {page.Tabs.Length} approved Chrome tabs, even in the background. Take over pauses agent input. Stop ends sharing.",
            { Kind: ChromeKind } =>
                "Your next prompt can use this Chrome tab. It stays shared in the background until you choose Stop. Take over pauses agent input.",
            _ => "Your next prompt can use this tab. Switching views keeps it shared. Choose Take over to pause agent input."
        };
    }

    private async void GiveControl(object sender, RoutedEventArgs args)
    {
        if (!confirmingHandoff) return;

        confirmingHandoff = false;
        Delegate.Flyout.Hide();
        await SendAsync(new("release"));
    }

    private async void Refresh(object sender, RoutedEventArgs args)
    {
        SetChromeStatus("");
        if (Model != null) await Model.RefreshAsync();
    }

    private void Pause(object sender, RoutedEventArgs args)
    {
        if (Model?.Paused == true) Refresh(sender, args);
        else Model?.Pause();
    }

    private async void Command(object sender, RoutedEventArgs args)
    {
        if (sender is Button { Tag: string command }) await NavigateAsync(new(command));
    }

    private async void Navigate(object sender, RoutedEventArgs args)
    {
        await NavigateAsync(new(ReferenceEquals(sender, NewTab) ? "newTab" : "navigate", Address: Address.Text.Trim()));
    }

    private async Task NavigateAsync(CodeBrowserCommand command)
    {
        var current = Model;
        if (await SendAsync(command) && current == Model && Model?.Session is { } page)
            Address.Text = page.Address;
    }

    private async void ChangeTab(object sender, SelectionChangedEventArgs args)
    {
        if (binding || Tabs.SelectedItem is not CodeBrowserTab { Active: false } tab) return;

        if (!await SendAsync(new("selectTab", TabId: tab.Id)) && Tabs.ItemsSource is CodeBrowserTab[] tabs)
            Tabs.SelectedItem = tabs.FirstOrDefault(item => item.Active);
    }

    private async void CloseSelectedTab(object sender, RoutedEventArgs args)
    {
        if (Tabs.SelectedItem is CodeBrowserTab tab)
            await SendAsync(new("closeTab", TabId: tab.Id));
    }

    private void TypingChanged(object sender, TextChangedEventArgs args) => UpdateTextButton();

    private void UpdateTextButton()
    {
        if (Model != null)
            TypeButton.IsEnabled = Model.CanSend("text") && CodeDebugRequest.ValidBrowserText(Typing.Text);
    }

    private void TypingKey(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key != VirtualKey.Enter || !TypeButton.IsEnabled) return;

        args.Handled = true;
        SendText(sender, args);
    }

    private async void SendText(object sender, RoutedEventArgs args)
    {
        var text = Typing.Text;
        var current = Model;
        if (!CodeDebugRequest.ValidBrowserText(text)) return;

        if (await SendAsync(new("text", Text: text)) && Model == current && text == Typing.Text)
            Typing.Text = "";
    }

    private BrowserViewport? DesiredViewport => BrowserViewport.Fit(this.Canvas.ActualWidth, this.Canvas.ActualHeight, 1);

    private void FitCanvas(object sender, SizeChangedEventArgs args)
    {
        resize.Stop();
        ScheduleResize();
    }

    private void ScheduleResize()
    {
        if (Model is not { Session: { } page } model || !model.CanSend("resize") || resize.IsEnabled ||
            DesiredViewport is not { } size)
            return;

        if (page.Width == size.Width && page.Height == size.Height)
            attemptedSize = null;
        else if (size != attemptedSize)
            resize.Start();
    }

    private void ResizeFrame(object? sender, object args)
    {
        resize.Stop();
        if (Model is not { } model || !model.CanSend("resize") || DesiredViewport is not { } size || size == attemptedSize)
            return;

        var session = sessionId;
        attemptedSize = size;
        bool Current() => Model == model && sessionId == session && attemptedSize == size;

        async Task ResizeAsync()
        {
            if (!await model.SendAsync(new("resize", Width: size.Width, Height: size.Height)) && Current())
                attemptedSize = null;
        }

        _ = UiOperation.ObserveAsync(ResizeAsync(), () =>
        {
            if (!Current()) return;
            attemptedSize = null;
            Notice.Text = "Couldn’t resize the browser. Refresh to try again.";
            NoticeBar.Visibility = Visibility.Visible;
        });
    }

    private CodeDebugRequest? PagePoint(double x, double y) =>
        !resize.IsEnabled && PageImage.Source is BitmapImage image && Model?.Session is { } page
            ? LiveAppViewModel.Click(x, y, PageImage.ActualWidth, PageImage.ActualHeight, image.PixelWidth,
                image.PixelHeight, new(page.Width, page.Height))
            : null;

    private async void PageTapped(object sender, TappedRoutedEventArgs args)
    {
        var point = args.GetPosition(PageImage);
        if (PagePoint(point.X, point.Y) is not { } position) return;

        args.Handled = true;
        await SendAsync(new("click", X: position.X, Y: position.Y));
    }

    private async void PageScrolled(object sender, PointerRoutedEventArgs args)
    {
        var point = args.GetCurrentPoint(PageImage);
        var properties = point.Properties;
        if (properties.MouseWheelDelta == 0 || PagePoint(point.Position.X, point.Position.Y) is not { } position)
            return;

        args.Handled = true;
        var delta = Math.Clamp(properties.MouseWheelDelta, -1200, 1200);
        var horizontal = properties.IsHorizontalMouseWheel;
        await SendAsync(new("scroll", X: position.X, Y: position.Y,
            DeltaX: horizontal ? delta : 0, DeltaY: horizontal ? 0 : -delta));
    }
}
