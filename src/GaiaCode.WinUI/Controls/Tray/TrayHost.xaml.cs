using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Controls;

public sealed partial class TrayHost : UserControl, IDisposable
{
    internal TrayHost(Action show, Action hide, Action quit)
    {
        InitializeComponent();
        Open.Command = Icon.LeftClickCommand = Icon.DoubleClickCommand = new RelayCommand(show);
        Hide.Command = new RelayCommand(hide);
        Quit.Command = new RelayCommand(quit);
    }

    internal bool Ready => this.Icon.IsCreated && !this.Icon.IsDisposed;

    internal void Start() => this.Icon.ForceCreate();

    public void Dispose() => Icon.Dispose();
}
