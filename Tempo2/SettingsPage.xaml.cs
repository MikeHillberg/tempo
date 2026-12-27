using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Tempo;

public sealed partial class SettingsPage : MySerializableControl
{
    public SettingsPage()
    {
        LoadProperties();
        InitializeComponent();

        Loaded += SettingsPanel_Loaded;
    }

    private void SettingsPanel_Loaded(object sender, RoutedEventArgs e)
    {
        // Find the previous page, the page we navigated from
        // (This isn't available during construction, so doing this during Loaded)
        var backStack = this.Frame?.BackStack;
        if (backStack.Count < 1)
        {
            DebugLog.Append("No previous page in the back stack for Settings");
            return;
        }
        var previousPage = backStack[backStack.Count - 1];

        // Set the text on the Back button, e.g. "Back to Home Page"
        NavigateBackText = $"Back to {App.PageTitleOf(previousPage.SourcePageType)}";

        // If the URI is invalid, turn on the error message
        ValidateCustomUri();
    }

    /// <summary>
    /// Text for Back button
    /// </summary>
    public string NavigateBackText
    {
        get { return (string)GetValue(NavigateBackTextProperty); }
        set { SetValue(NavigateBackTextProperty, value); }
    }
    public static readonly DependencyProperty NavigateBackTextProperty =
        DependencyProperty.Register(nameof(NavigateBackText), typeof(string), typeof(SettingsPage),
            new PropertyMetadata("Back"));


    /// <summary>
    /// Load the properties that are bound to the settings
    /// </summary>
    void LoadProperties()
    {
        NuGetSourceUri = App.Instance.NuGetSourceUriString;
        UseCustomNugetFeed = App.Instance.UseCustomNuGetSourceUri;
    }

    void SaveProperties()
    {
        App.Instance.SaveNuGetSourceSetting(NuGetSourceUri, UseCustomNugetFeed);
    }

    public bool UseCustomNugetFeed
    {
        get { return (bool)GetValue(UseCustomNugetFeedProperty); }
        set { SetValue(UseCustomNugetFeedProperty, value); }
    }
    public static readonly DependencyProperty UseCustomNugetFeedProperty =
        DependencyProperty.Register(nameof(UseCustomNugetFeed), typeof(bool), typeof(SettingsPage),
            new PropertyMetadata(false, (d, e) => ((SettingsPage)d).UseCustomNugetFeedChanged(e)));

    private void UseCustomNugetFeedChanged(DependencyPropertyChangedEventArgs e)
    {
        if (!IsLoaded)
        {
            return;
        }

        SaveProperties();

        if (UseCustomNugetFeed)
        {
            ValidateCustomUri();
        }
        else
        {
            IsErrorState = false;
        }
    }

    public string NuGetSourceUri
    {
        get { return (string)GetValue(NuGetSourceUriProperty); }
        set { SetValue(NuGetSourceUriProperty, value); }
    }
    public static readonly DependencyProperty NuGetSourceUriProperty =
        DependencyProperty.Register(nameof(NuGetSourceUri), typeof(string), typeof(SettingsPage),
            new PropertyMetadata(string.Empty, (d, e) => ((SettingsPage)d).NuGetSourceUriChanged()));
   
    void NuGetSourceUriChanged()
    {
        if(!IsLoaded)
        {
            return;
        }

        // Validate the value and show an error message if necessary
        ValidateCustomUri();

        SaveProperties();
    }


    public bool IsErrorState
    {
        get { return (bool)GetValue(IsErrorStateProperty); }
        set { SetValue(IsErrorStateProperty, value); }
    }
    public static readonly DependencyProperty IsErrorStateProperty =
        DependencyProperty.Register(nameof(IsErrorState), typeof(bool), typeof(SettingsPage), new PropertyMetadata(false));

    /// <summary>
    /// Error message if necessary for the custom nuget feed
    /// </summary>
    public string InfoBarMessage
    {
        get { return (string)GetValue(InfoBarMessageProperty); }
        set { SetValue(InfoBarMessageProperty, value); }
    }
    public static readonly DependencyProperty InfoBarMessageProperty =
        DependencyProperty.Register(nameof(InfoBarMessage), typeof(string), typeof(SettingsPage), new PropertyMetadata(""));


    public InfoBarSeverity InfoBarSeverity
    {
        get { return (InfoBarSeverity)GetValue(InfoBarSeverityProperty); }
        set { SetValue(InfoBarSeverityProperty, value); }
    }
    public static readonly DependencyProperty InfoBarSeverityProperty =
        DependencyProperty.Register(nameof(InfoBarSeverity), typeof(InfoBarSeverity), typeof(SettingsPage), new PropertyMetadata(InfoBarSeverity.Success));

    void ValidateCustomUri()
    {
        var customUri = NuGetSourceUri;

        if (string.IsNullOrEmpty(customUri) || !DesktopManager2.TryGetNuGetFeedUri(customUri, out _))
        {
            InfoBarSeverity = InfoBarSeverity.Error;
            InfoBarMessage = "Enter an absolute NuGet v3 service index URI without credentials or a fragment";
            IsErrorState = true;
        }
        else
        {
            IsErrorState = false;
        }
    }

    protected override void OnActivated(object parameter)
    {
    }

    protected override object OnSuspending()
    {
        return null;
    }

    protected override void OnReactivated(object parameter, object state)
    {
    }


    /// <summary>
    /// Navigate back to the previous page
    /// </summary>
    private void BackButton_Click(object sender, RoutedEventArgs e)
    {
        ApiScopeLoader.StartEnsurePreloadAllScopes(force: true);
        App.GoBack();
    }

    /// <summary>
    /// Handle change to text in the custom nuget URI text box
    /// </summary>
    private void _nugetSourceUri_TextChanged(object sender, TextChangedEventArgs e)
    {
        //// Validate the value and show an error message if necessary
        //ValidateCustomUri();

        //SaveProperties();
    }
}
