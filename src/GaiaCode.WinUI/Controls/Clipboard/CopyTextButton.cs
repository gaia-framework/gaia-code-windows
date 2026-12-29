using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using System.Runtime.InteropServices;
using Windows.ApplicationModel.DataTransfer;

namespace GaiaCode.Controls;

/// <summary>Private clipboard action for an exact repository path or a block of source code.</summary>
public sealed partial class CopyTextButton : Button
{
    public static readonly DependencyProperty TextToCopyProperty = DependencyProperty.Register(
        nameof(TextToCopy),
        typeof(string),
        typeof(CopyTextButton),
        new PropertyMetadata(null, (sender, _) => ((CopyTextButton)sender).Reset()));

    public string? TextToCopy
    {
        get => (string?)GetValue(TextToCopyProperty);
        set => SetValue(TextToCopyProperty, value);
    }

    internal Func<DataPackage, ClipboardContentOptions, bool> Copy { get; set; } = Clipboard.SetContentWithOptions;

    private readonly FontIcon glyph = new() { FontSize = 15 };
    private readonly bool code;
    private int generation;

    public CopyTextButton() : this(code: false) { }

    public static CopyTextButton ForCode(string text) => new(code: true)
    {
        Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
        TextToCopy = text
    };

    private CopyTextButton(bool code)
    {
        this.code = code;
        Content = glyph;
        Width = 32;
        Height = 32;
        Padding = new Thickness(4);
        AutomationProperties.SetName(this, code ? "Copy code" : "Copy path");
        Click += CopyText;
        Unloaded += (_, _) => Reset();
        Reset();
    }

    private void Reset()
    {
        generation++;
        var value = TextToCopy;
        Visibility = string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible;
        glyph.Glyph = code ? "\uE8C8" : "\uE71B";
        AutomationProperties.SetHelpText(this, code ? "Copy only this code block" : value ?? "");
        AutomationProperties.SetItemStatus(this, "");
        ToolTipService.SetToolTip(this, code ? "Copy code" : $"Copy path\n{value}");
    }

    private async void CopyText(object sender, RoutedEventArgs args)
    {
        if (TextToCopy is not { Length: > 0 } value)
            return;

        var copied = false;
        try
        {
            var data = new DataPackage();
            data.SetText(value);
            copied = Copy(data, new ClipboardContentOptions { IsAllowedInHistory = false, IsRoamable = false });
        }
        catch (Exception error) when (error is COMException or UnauthorizedAccessException)
        {
            // Clipboard access can be temporarily unavailable. Leave the action usable for a retry.
        }

        var success = code ? "Code copied" : "Path copied";
        var status = copied ? success : "Clipboard unavailable. Try again.";
        glyph.Glyph = copied ? "\uE73E" : "\uE7BA";
        AutomationProperties.SetItemStatus(this, status);
        ToolTipService.SetToolTip(this, status);
        FrameworkElementAutomationPeer.FromElement(this)?.RaiseNotificationEvent(
            copied ? AutomationNotificationKind.ActionCompleted : AutomationNotificationKind.ActionAborted,
            AutomationNotificationProcessing.MostRecent, status, code ? "CopyCode" : "CopyPath");

        // A recycled diff header or a newly selected tab belongs to another file.
        var request = ++generation;
        await Task.Delay(1600);
        if (generation == request)
            Reset();
    }
}
