using GaiaCode.Controls;
using GaiaCode.Services;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private readonly TrayPreferences trayStore = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GAIA Code", "Preferences", "tray.txt"));
    private TrayBehavior trayBehavior;
    private TrayHost? tray;
    private bool quitting;

    internal void StartTray()
    {
        ConfigureTray(trayStore.Load());
    }

    private void ConfigureTray(TrayBehavior behavior)
    {
        trayBehavior = behavior;
        if (behavior == TrayBehavior.Disabled)
        {
            RemoveTray();
            return;
        }

        if (tray?.Ready == true)
            return;

        RemoveTray();
        try
        {
            tray = new TrayHost(ShowFromTray, HideInTray, QuitFromTray);
            TraySlot.Content = tray;
            tray.Start();
        }
        catch (Exception error) when (error is InvalidOperationException or System.Runtime.InteropServices.COMException
            or System.ComponentModel.Win32Exception or IOException)
        {
            RemoveTray();
            Warn("The tray icon is unavailable. You can still minimize and close the window normally.");
        }
    }

    private void RemoveTray()
    {
        tray?.Dispose();
        tray = null;
        TraySlot.Content = null;
    }

    private bool ShouldHide(bool minimizing) =>
        TrayPreferences.ShouldHide(trayBehavior, minimizing, tray?.Ready == true, closing || quitting || closed);

    private void PresenterChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (args.DidPresenterChange || args.DidVisibilityChange)
            DispatcherQueue.TryEnqueue(SyncBrowser);
        if (args.DidPresenterChange && Visible && ShouldHide(true) &&
            sender.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized })
            HideInTray();
    }

    private void HideInTray()
    {
        if (closed || quitting || tray?.Ready != true)
            return;

        // Never leave an unseen microphone recording, even during call setup.
        PauseSpeech();
        BrowserView.Disconnect();
        AppWindow.Hide();
        UpdateTerminal();
    }

    internal void RevealWorkspace() => ShowFromTray();

    private void ShowFromTray()
    {
        if (closed || closing)
            return;

        AppWindow.Show();
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
            presenter.Restore();

        Activate();
        UpdateTerminal();
    }

    private async void QuitFromTray()
    {
        if (closed || closing || quitting)
            return;

        ShowFromTray();
        if (busy || settingsDialog != null)
        {
            Warn("Finish the current action before quitting GAIA Code.");
            return;
        }

        quitting = true;
        try
        {
            await FinishCloseAsync();
        }
        finally
        {
            quitting = false;
        }
    }
}
