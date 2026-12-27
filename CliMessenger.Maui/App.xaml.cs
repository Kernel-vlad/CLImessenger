using CliMessenger.Maui.Views;

namespace CliMessenger.Maui;

public partial class App : Application
{
    public App()
    {
        InitializeComponent();
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var window = new Window(new NavigationPage(new ConnectPage())
        {
            BarBackgroundColor = Color.FromArgb("#1D4ED8"),
            BarTextColor = Colors.White,
        })
        {
            Title = "CLImessenger",
        };

#if WINDOWS
        window.Width = 960;
        window.Height = 720;
        window.MinimumWidth = 420;
        window.MinimumHeight = 600;
#endif

        return window;
    }
}
