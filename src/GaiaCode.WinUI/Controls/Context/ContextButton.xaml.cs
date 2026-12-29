using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Controls;

public sealed partial class ContextButton : UserControl
{
    private ContextUsage? displayedContext;

    public ContextButton()
    {
        InitializeComponent();
    }

    internal void Display(ContextUsage? context, string heading = "Context window")
    {
        if (displayedContext == context && ContextHeading.Text == heading)
            return;

        displayedContext = context;
        Visibility = context == null ? Visibility.Collapsed : Visibility.Visible;
        if (context == null)
        {
            BudgetFlyout.Hide();
            ContextRing.Value = 0;
            ContextPercent.Text = InputBudget.Text = OutputReserve.Text = ContextMeasured.Text = "";
            AutomationProperties.SetName(Trigger, "");
            return;
        }

        // Keep the trigger compact while preserving the exact count for screen readers.
        var snapshot = context.Snapshot;
        ContextHeading.Text = heading;
        ToolTipService.SetToolTip(Trigger, heading);
        ContextRing.Value = (double)context.Percent;
        AutomationProperties.SetName(Trigger, $"{heading} · {context.Description}");
        ContextPercent.Text = context.Label;
        InputMeter.Maximum = snapshot.UsableTokens;
        InputMeter.Value = snapshot.InputTokens;
        InputBudget.Text = $"{snapshot.InputTokens:N0} of {snapshot.UsableTokens:N0} input tokens used";
        OutputReserve.Text = $"{snapshot.WindowTokens:N0} total · {snapshot.ReservedOutputTokens:N0} reserved for output";
        var source = snapshot.Accuracy == "estimated" ? "Estimated" : "Measured";
        ContextMeasured.Text = $"{source} for the last request at {snapshot.At.ToLocalTime():g}. " +
            "Includes instructions and tools." +
            (snapshot.Accuracy == "estimated" ? " The provider’s count may differ." : "");
    }

    private void FitContext(object sender, object args)
    {
        ContextSheet.Width = Math.Clamp(XamlRoot.Size.Width - 48, 180, 320);
        ContextViewport.MaxHeight = Math.Clamp(XamlRoot.Size.Height - 90, 120, 360);
    }
}
