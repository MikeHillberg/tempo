using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Tempo;

/// <summary>
/// Little red error icon. Click it and it shows an error dialog about nuget loading error
/// </summary>
public sealed partial class NugetErrorIcon : UserControl
{
    public NugetErrorIcon()
    {
        InitializeComponent();
    }

    private void HyperlinkButton_Click(object sender, RoutedEventArgs e)
    {
        NugetErrorDialog.Show(false);
    }
}
