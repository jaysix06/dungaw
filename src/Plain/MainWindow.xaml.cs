using Microsoft.UI.Xaml;

namespace Plain;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Title = AppInfo.Name;
    }
}
