using Microsoft.UI.Xaml.Controls;

namespace Tempo;

public sealed partial class LoadErrorDialog : ContentDialog
{
    public LoadErrorDialog()
    {
        InitializeComponent();
    }

    static LoadErrorDialog _openDialog = null;

    public static void Show(string scopeName)
    {
        System.ArgumentNullException.ThrowIfNull(scopeName);
        _openDialog = new LoadErrorDialog
        {
            XamlRoot = App.HomePage.XamlRoot,
            ScopeName = scopeName
        };

        DebugLog.Append("Showing load error dialog");
        _ = _openDialog.ShowAsync();
    }

    string ScopeName;

    public static void Close()
    {
        if (_openDialog != null)
        {
            _openDialog.Hide();
            _openDialog = null;
        }
    }

}
