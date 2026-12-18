using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Tempo;

public sealed partial class DebugLogViewer : UserControl
{
    public DebugLogViewer()
    {
        this.InitializeComponent();

        Text = DebugLog.GetLog();
    }

    string Text { get; set; }

    static Window _window = null;

    static public void Show()
    {
        if (_window != null)
        {
            _window.Activate();
            return;
        }

        _window = new MicaWindow();
        var viewer = new DebugLogViewer();
        _window.Content = viewer;

        _window.Closed += (s, e) =>
        {
            _window = null;
        };

        _window.Activate();
    }

    static public void Close()
    {
        _window?.Close();
        _window = null;
    }
}
