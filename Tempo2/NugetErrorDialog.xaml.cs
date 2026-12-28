using Microsoft.UI.Xaml.Controls;

namespace Tempo;

public sealed partial class NugetErrorDialog : ContentDialog
{
    public NugetErrorDialog()
    {
        InitializeComponent();
    }

    static NugetErrorDialog _openDialog = null;

    public static void Show(bool switchingToSystem)
    {
        _openDialog = new NugetErrorDialog
        {
            //SwitchingToSystem = switchingToSystem,
            XamlRoot = App.HomePage.XamlRoot
        };

        DebugLog.Append("Showing nuget error dialog");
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

    private void Hyperlink_Click(
        Microsoft.UI.Xaml.Documents.Hyperlink sender,
        Microsoft.UI.Xaml.Documents.HyperlinkClickEventArgs args)
    {
        Close();
        App.GotoSettings();
    }

 
    //bool SwitchingToSystem;
}
