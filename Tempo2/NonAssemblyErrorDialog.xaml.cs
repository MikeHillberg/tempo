using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Tempo;

public sealed partial class NonAssemblyErrorDialog : ContentDialog
{
    public NonAssemblyErrorDialog()
    {
        InitializeComponent();
    }

    string[] NonAssemblies { get; set; }

    static NonAssemblyErrorDialog _openDialog = null;

    public static void Show(string[] nonAssemblies)
    {
        _openDialog = new NonAssemblyErrorDialog
        {
            XamlRoot = App.HomePage.XamlRoot,
            NonAssemblies = nonAssemblies
        };

        DebugLog.Append("Showing non-assembly error dialog");
        _ = _openDialog.ShowAsync();
    }

    public static void Close()
    {
        if (_openDialog != null)
        {
            _openDialog.Hide();
            _openDialog = null;
        }
    }
}
