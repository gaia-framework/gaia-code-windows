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

    internal bool Ready => Icon.IsCreated && !Icon.IsDisposed;

    internal void Start() => Icon.ForceCreate();

    public void Dispose() => Icon.Dispose();
}
