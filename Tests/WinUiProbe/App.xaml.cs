using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;

namespace WinUiProbe;

// No data access, external resources or pairing. This app is a local-only debugging target.
public partial class App : Application
{
    private Window? window;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private int ticks;

    public App() => InitializeComponent();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        window = new Window { Title = "GAIA Code · WinUI test" };
        window.AppWindow.Move(new Windows.Graphics.PointInt32(-28000, -28000));
        window.AppWindow.Show(false);
        timer.Tick += Tick;
        timer.Start();
    }

    private void Tick(object? sender, object args)
    {
        var quantity = 6;
        var subtotal = quantity * 7;
        window!.Content = new TextBlock { Text = subtotal.ToString() };
        if (++ticks >= 60)
        {
            timer.Stop();
            window.Close();
        }
    }
}
