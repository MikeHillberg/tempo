using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.Windows.AppLifecycle;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Storage;
using System.Diagnostics;
using Windows.System;
using Windows.ApplicationModel.DataTransfer;
using System.Threading.Tasks;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Text;
using Windows.ApplicationModel.Activation;
using Windows.UI.Core;
using Microsoft.UI.Input;
using NuGet.Configuration;
using System.Web;
using Windows.Foundation.Collections;
using System.Runtime.InteropServices;

// mikehill_ua: got this error
// Error NETSDK1130	Microsoft.Services.Store.Engagement.winmd cannot be referenced. Referencing a Windows Metadata component directly when targeting .NET 5 or higher is not supported. For more information, see https://aka.ms/netsdk1130	UwpTempo2	C:\Program Files\dotnet\sdk\6.0.301\Sdks\Microsoft.NET.Sdk\targets\Microsoft.NET.Sdk.targets	1007


// mikehill_ua: Window title is "WinUI Desktop", but I had trouble figuring out where that was coming from

namespace Tempo
{
    /// <summary>
    /// Provides application-specific behavior to supplement the default Application class.
    /// </summary>
    public partial class App : Application, INotifyPropertyChanged
    {
        /// <summary>
        /// Initializes the singleton application object.  This is the first line of authored code
        /// executed, and as such is the logical equivalent of main() or WinMain().
        /// </summary>
        public App()
        {
            App.Instance = this;

            this.InitializeComponent();

            // Initialize all the scope loaders. This doesn't cause anything to load yet
            // (Must be done after App.Instance has been set)
            WinPlatformScopeLoader = new WinPlatScopeLoader();
            WinAppScopeLoader = new WinAppScopeLoader();
            WebView2ScopeLoader = new WebView2ScopeLoader();
            Win32ScopeLoader = new Win32ScopeLoader();
            _dotNetScopeLoader = new DotNetScopeLoader();
            _dotNetWindowsScopeLoader = new DotNetWindowsScopeLoader();
            CustomApiScopeLoader = new CustomScopeLoader();
            BaselineApiScopeLoader = new BaselineScopeLoader();


            // mikehill_ua
            //this.Suspending += OnSuspending;

            DesktopManager2.Initialize(wpfApp: false, App.PackageCachePath);

            // Load all of the contract names/versions
            ContractInformation.Load();


            // Get the last picked dll/winmd/nupkg names
            LoadCustomFilenamesFromSettings();

            // Figure out light/dark mode
            LoadThemeSetting();

            // Load the NuGet package source
            LoadNuGetSourceSetting();

            // Listen for unhandled exceptions on the UI thread and internally
            UnhandledException += App_UnhandledException;
            UnhandledExceptionManager.UnhandledException += UnhandledExceptionManager_UnhandledException;

            Settings.Changed += (_, e) =>
            {
                // SearchSyntaxName is a function of a Settings property
                if (string.IsNullOrEmpty(e.PropertyName)
                    || e.PropertyName == nameof(Settings.IsWildcardSyntax))
                {
                    RaisePropertyChange(nameof(SearchSyntaxName));
                }
            };
        }

        /// <summary>
        /// INPC helper
        /// </summary>
        internal void RaisePropertyChange([CallerMemberName] string name = "")
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
        public event PropertyChangedEventHandler PropertyChanged;

        /// <summary>
        /// Invoked when the application is launched normally by the end user.  Other entry points
        /// will be used such as when the application is launched to open a specific file.
        /// </summary>
        /// <param name="args">Details about the launch request and process.</param>
        protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs e)
        {
            // Show help and exit if /? or /help
            if (CommandLine.NeedHelp)
            {
                ShowCommandLineHelp();
                Environment.Exit(0);
                return;
            }

            // If /ps was specified, launch PowerShell directly without UI
            if (CommandLine.HasPS)
            {
                var psFilenames = CommandLine.PSFilenames;
                if (psFilenames?.Count > 0)
                {
                    PSLauncher.LaunchPSFromConsole(filenames: psFilenames, apiScope: CommandLine.ApiScope);
                }
                else
                {
                    PSLauncher.LaunchPSFromConsole(apiScope: CommandLine.ApiScope);
                }
                Environment.Exit(0);
                return;
            }

            // Unblock the calling console if necessary
            // This may exit the process
            HandleCuiRelaunch();

            // Optionally support single instancing
            HandleSingleInstancing();

            // Initialize MainWindow here
            Window = new MainWindow();
            Window.Title = "Tempo API Viewer";

            Window.Closed += (s, e) =>
            {
                HelpPage.Close();
                DebugLogViewer.Close();
            };

            RootFrame = Window.Content as RootFrame;
            if (RootFrame == null)
            {
                // Create a Frame to act as the navigation context and navigate to the first page
                RootFrame = new RootFrame();

                // Place the frame in the current Window
                Window.Content = RootFrame;
            }

            // Force wide mode until skinny mode works again
            //RootFrame.MinWidth = 1024;

            if (RootFrame.Content == null)
            {
                // When the navigation stack isn't restored navigate to the first page,
                // configuring the new page by passing required information as a navigation
                // parameter
                // TODO Raname this HomePage type in case your app HomePage has a different name
                RootFrame.Navigate(typeof(HomePage), e.Arguments);
            }

            RootFrame.Navigated += (s, e) =>
            {
                // During startup, when we hook up this event handler, we've already
                // navigated to the home page. We might disable it during startup until
                // we've navigated to the search page. In that case, re-enable here.
                // It's over-kill to enable on every navigate, but this is ensurance against a bug.
                RootFrame.IsEnabled = true;

                // bugbug: can't set Set cursor to work
                //RootFrame.ClearCursor();
            };

            ConfigureSavedSettings();

            Window.Activate();
            WindowHandle = WinRT.Interop.WindowNative.GetWindowHandle(Window);

            FinishLaunch();

        }

        /// <summary>
        /// Possibly re-launch the app to unblock the console if we were launched from a console and we're a CUI app.
        /// </summary>
        private static void HandleCuiRelaunch()
        {
            // This is a CUI (console) process, and for UI launch from a console (ps/cmd) the console waits
            // for the process to exit before returning to the prompt.
            // We just figured out that we want to run in UI mode, so we don't want it to wait.
            // Even though we're a CUI app, if launched from Start, we won't flash a console screen because
            // we're using detached consoleAllocationPolicy.
            // So to unblock the calling console, the only option is to re-launch.
            // Pass an env variable so we don't go into an infinite loop

            // Don't re-launch when debugging though
            if (Debugger.IsAttached)
            {
                DebugLog.Append("Not relaunching since debugger attached");
                return;
            }

            // Also don't re-launch if not a standard Launch kind
            // I.e., don't re-launch on protocol activation, because it would get lost on the re-launch
            var activationArgs = AppInstance.GetCurrent().GetActivatedEventArgs();
            if(activationArgs.Kind != ExtendedActivationKind.Launch)
            {
                DebugLog.Append($"Not relaunching since activation kind is {activationArgs.Kind}");
                return;
            }


            var relaunchEnvVar = "TEMPO_RELAUNCHED";
            if (Environment.GetEnvironmentVariable(relaunchEnvVar) == null)
            {
                var startInfo = new ProcessStartInfo
                {
                    FileName = Environment.ProcessPath,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                startInfo.Environment[relaunchEnvVar] = "1";
                foreach (var arg in Environment.GetCommandLineArgs().Skip(1))
                {
                    startInfo.ArgumentList.Add(arg);
                }
                Process.Start(startInfo);
                Environment.Exit(0);
            }
            else
            {
                DebugLog.Append($"TEMPO_RELAUNCHED env var is set, so not re-launching.");
            }
        }


        /// <summary>
        /// Register for or redirect to single instance, if requested.
        /// </summary>
        private void HandleSingleInstancing()
        {
            if (!CommandLine.ShouldAllowSingleInstance)
            {
                return;
            }

            // Is this the first app instance or a secondary?
            // If it's a secondary we'll forward to the existing and then exit
            var keyInstance = AppInstance.FindOrRegisterForKey("main");
            if (!keyInstance.IsCurrent)
            {
                // This isn't the existing app instance, so redirect and go away

                // Call RedirectActivationToAsync to forward this activation to the existing instance.
                // We need to ensure that that completes before we exit this process.
                // We can't wait for the async call to complete on this thread, because we don't have
                // a dispatcher running (for the async to raise Completed on).
                // So run it on a separate thread, and use a semaphore to block waiting on it to complete.

                AppActivationArguments activationArgs = AppInstance.GetCurrent().GetActivatedEventArgs();
                var sem = new Semaphore(0, 1);
                _ = Task.Run(() =>
                {
                    keyInstance.RedirectActivationToAsync(activationArgs).AsTask().Wait();
                    sem.Release();
                });

                // Wait on the main thread for the Redirect thread to complete
                sem.WaitOne();

                // Bugbug: is there a better way than Kill()?
                Process.GetCurrentProcess().Kill();
            }

            // If we get to this point, this process is the first instance of this app
            // The Activated event will raise if another process calls RedirectActivationToAsync to redirect
            // activation to here
            keyInstance.Activated += OnRedirected;

            // TODO This code defaults the app to a single instance app. If you need multi instance app, remove this part.
            // Read: https://docs.microsoft.com/en-us/windows/apps/windows-app-sdk/migrate-to-windows-app-sdk/guides/applifecycle#single-instancing-in-applicationonlaunched
            // If this is the first instance launched, then register it as the "main" instance.
            // If this isn't the first instance launched, then "main" will already be registered,
            // so retrieve it.
            //var mainInstance = Microsoft.Windows.AppLifecycle.AppInstance.FindOrRegisterForKey("main");
            //var activatedEventArgs = Microsoft.Windows.AppLifecycle.AppInstance.GetCurrent().GetActivatedEventArgs();

            //// If the instance that's executing the OnLaunched handler right now
            //// isn't the "main" instance.
            //if (!mainInstance.IsCurrent)
            //{
            //    // Redirect the activation (and args) to the "main" instance, and exit.
            //    await mainInstance.RedirectActivationToAsync(activatedEventArgs);
            //    System.Diagnostics.Process.GetCurrentProcess().Kill();
            //    return;
            //}

            // TODO This code handles app activation types. Add any other activation kinds you want to handle.
            // Read: https://docs.microsoft.com/en-us/windows/apps/windows-app-sdk/migrate-to-windows-app-sdk/guides/applifecycle#file-type-association
            //if (activatedEventArgs.Kind == ExtendedActivationKind.File)
            //{
            //    OnFileActivated(activatedEventArgs);
            //}
        }

        static string _singleInstanceCommandLineArgument = "/singleinstance";

        /// <summary>
        /// Restore saved settings and track changes to save updates
        /// </summary>
        void ConfigureSavedSettings()
        {
            ApplicationDataContainer localSettings = ApplicationData.Current.LocalSettings;

            // Probably a way to avoid some redundancy here if this grows to many more

            var wildcardKeyName = nameof(Settings.IsWildcardSyntax);
            if (localSettings.Values.Keys.Contains(wildcardKeyName))
            {
                Manager.Settings.IsWildcardSyntax = (bool)localSettings.Values[wildcardKeyName];
            }

            Settings.Changed += (_, e) =>
            {
                if (e.PropertyName == wildcardKeyName)
                {
                    localSettings.Values[wildcardKeyName] = Manager.Settings.IsWildcardSyntax;
                }
            };
        }

        /// <summary>
        /// This is called when a launch has been redirected to this process
        /// </summary>
        void OnRedirected(object sender, AppActivationArguments args)
        {
            App.Instance.ProcessActivationArgs(args);

            // Bugbug: this isn't actually activating (bringing to the foreground and giving focus)
            RunOnUIThread(() => App.Window.Activate());
        }



        protected void FinishLaunch()
        {
            Debug.Assert(Manager.Settings.AreAllMembersDefault());

            var dispatcherQueue = Window.DispatcherQueue;
            if(dispatcherQueue == null)
            {
                // Happens when we're shutting down
                return;
            }

            // Give the Net Standard library a way to post to the UI thread using a DispatcherQueue
            Manager.MainThread = Thread.CurrentThread;
            Manager.PostToUIThread = (action) => Window.DispatcherQueue.TryEnqueue(() => action());


            // Load the first API scope (now that the PostToUIThread has been set)

            // bugbug: shouldn't need to load this if we're going to load custom scope later from the command line,
            // but need to see if that actually works


#if DEBUG
            if (System.Diagnostics.Debugger.IsAttached)
            {
                this.DebugSettings.EnableFrameRateCounter = false;
            }
#endif
            // mikehill_ua
            //SystemNavigationManager.GetForCurrentView().BackRequested += NavigateBackRequested;

            RootFrame = App.Window.Content as RootFrame;

            // Do not repeat app initialization when the Window already has content,
            // just ensure that the window is active
            if (RootFrame == null)
            {
                // Create a Frame to act as the navigation context and navigate to the first page
                RootFrame = new RootFrame();

            }
            // Too jarring
            //RootFrame.ContentTransitions = new TransitionCollection() { new ContentThemeTransition() };

            //// Bugbug: why are these accelerators doing key input rather than KeyboardAccelerator?
            //// Is it because accelerators cause too many tooltips?
            //// Update: No, it's because the handlers need to mark the args as Handled
            //RootFrame.KeyDown += (s, e2) =>
            //{
            //    ProcessRootKeyDown(e2);
            //};



            //// Have to use HandledEventsToo for the Control key monitoring
            //RootFrame.AddHandler(Frame.KeyDownEvent, new KeyEventHandler(RootFrame_KeyDown), true);
            //RootFrame.AddHandler(Frame.KeyUpEvent, new KeyEventHandler(RootFrame_KeyUp), true);

            SetupGlobalAccelerators();

            RootFrame.NavigationFailed += OnNavigationFailed;

            // mikehill_ua
            //if (e.PreviousExecutionState == ApplicationExecutionState.Terminated)
            //{
            //    //TODO: Load state from previously suspended application
            //}


            // Place the frame in the current Window
            App.Window.Content = RootFrame;
            if (RootFrame.Content == null)
            {
                // When the navigation stack isn't restored navigate to the first page,
                // configuring the new page by passing required information as a navigation
                // parameter
                RootFrame.Navigate(typeof(HomePage), null); // e.Arguments);
            }




            // Ensure the current window is active
            App.Window.Activate();

            //while (!Debugger.IsAttached)
            //{
            //    Thread.Sleep(TimeSpan.FromSeconds(1));
            //}
        }

        /// <summary>
        /// Move to the nearest search box (search page or Home)
        /// </summary>
        void MoveToSearchBox()
        {
            // If we're in SearchResults, the search box is on the screen and all we have to do is focus it
            if (RootFrame.Content is SearchResults)
            {
                (RootFrame.Content as SearchResults).FocusAndSelect();
            }

            // Otherwise jump to Home and focus the search box there.
            else
            {
                MoveToMainAndFocusToSearch();
            }

        }


        /// <summary>
        /// Get the keyboard modifiers (control/shift/alt) for the current state of the message pump
        /// </summary>
        KeyModifiers GetKeyModifiersForThread()
        {
            var modifiers = KeyModifiers.None;
            var downState = CoreVirtualKeyStates.Down;

            if ((InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Menu) & downState) == downState)
            {
                modifiers |= KeyModifiers.Alt;
            }

            if ((InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control) & downState) == downState)
            {
                modifiers |= KeyModifiers.Control;
            }

            if ((InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift) & downState) == downState)
            {
                modifiers |= KeyModifiers.Shift;
            }

            // Windows key shortcuts don't reliably work because sometimes they get intercepted by the system.
            // (E.g. Windows+Back)
            //if((InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.LeftWindows) & downState) == downState)
            //{
            //    modifiers |= KeyModifiers.Windows;
            //}

            return modifiers;
        }




        /// <summary>
        /// Hook up some accelerators to the root to ensure that it always works, no matter what page we're on
        /// </summary>
        void SetupGlobalAccelerators()
        {
            // If the left mouse button is pressed (and nothing else), navigate back
            RootFrame.PointerPressed += (s, e2) =>
            {
                var pointerProperties = e2.GetCurrentPoint(s as UIElement).Properties;
                if (pointerProperties.IsXButton1Pressed
                    && !pointerProperties.IsXButton2Pressed
                    && GetKeyModifiersForThread() == KeyModifiers.None)
                {
                    App.GoBack();
                }
            };

            // Back navigation on GoBack or Alt+Left
            // GoBack is raised by the old multimedia keyboard? PTP gesture?
            SetupAccelerator(
                VirtualKey.GoBack,
                VirtualKeyModifiers.None,
                () => App.GoBack());
            SetupAccelerator(
                VirtualKey.Left,
                VirtualKeyModifiers.Menu,
                () => App.GoBack());

            // With the keyboard accelerators on the root, the tool tips will
            // always appear on every pixel of every page. So shut them off.
            RootFrame.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;


            // Set up accelerator for opening the debug log
            SetupAccelerator(
                VirtualKey.G,
                VirtualKeyModifiers.Shift | VirtualKeyModifiers.Control,
                () => DebugLogViewer.Show());

            // Accelerators for scaling content up and down
            SetupAccelerator(
                VirtualKey.Number0,
                VirtualKeyModifiers.Control,
                () => ContentScalingPercent = 100);
            SetupAccelerator(
                (VirtualKey)187,
                VirtualKeyModifiers.Control,
                () => ContentScalingPercent = Math.Min(ContentScalingPercent + 10, 200));
            SetupAccelerator(
                (VirtualKey)189,
                VirtualKeyModifiers.Control,
                () => ContentScalingPercent = Math.Max(ContentScalingPercent - 10, 100));

            // F3 resets settings.
            // F3 used to be a common pattern, but I don't remember where I got it from.
            SetupAccelerator(
                VirtualKey.F3,
                VirtualKeyModifiers.None,
                () => App.ResetSettings());

            // Control+T to toggle light/dark mode
            SetupAccelerator(
                VirtualKey.T,
                VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift,
                () => App.Instance.ToggleTheme());

            // Control+E moves to the search text box
            SetupAccelerator(
                VirtualKey.E,
                VirtualKeyModifiers.Control,
                () => MoveToSearchBox());

            // Control+Shift+P launches PowerShell
            SetupAccelerator(
                VirtualKey.P,
                VirtualKeyModifiers.Shift | VirtualKeyModifiers.Control,
                () =>
                {
                    if (App.HomePage != null && App.HomePage.XamlRoot != null)
                    {
                        PSLauncher.LaunchPSFromUI(App.HomePage.XamlRoot);
                    }
                });

            // Accelerators that were previously only on CommonCommandBar XAML.
            // Registered here so they also work when WebView2 has focus.

            // Ctrl+M: Go to doc page
            SetupAccelerator(
                VirtualKey.M,
                VirtualKeyModifiers.Control,
                () => App.GoToMsdn());

            // Ctrl+Shift+M: Copy rich text link
            SetupAccelerator(
                VirtualKey.M,
                VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift,
                () => App.CopyMsdnLink(asMarkdown: false));

            // Ctrl+Shift+D: Copy markdown link
            SetupAccelerator(
                VirtualKey.D,
                VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift,
                () => App.CopyMsdnLink(asMarkdown: true));

            // Ctrl+W: Windows scope
            SetupAccelerator(
                VirtualKey.W,
                VirtualKeyModifiers.Control,
                () => { if (!App.Instance.IsWinPlatformScope) { App.Instance.IsWinPlatformScope = true; App.Instance.GotoSearch(); } });

            // Ctrl+K: WinAppSDK scope
            SetupAccelerator(
                VirtualKey.K,
                VirtualKeyModifiers.Control,
                () => { if (!App.Instance.IsWinAppScope) { App.Instance.IsWinAppScope = true; App.Instance.GotoSearch(); } });

            // Ctrl+3: Win32 scope
            SetupAccelerator(
                (VirtualKey)51,
                VirtualKeyModifiers.Control,
                () => { if (!App.Instance.IsWin32Scope) { App.Instance.IsWin32Scope = true; App.Instance.GotoSearch(); } });

            // Ctrl+2: WebView2 scope
            SetupAccelerator(
                (VirtualKey)50,
                VirtualKeyModifiers.Control,
                () => { if (!App.Instance.IsWebView2Scope) { App.Instance.IsWebView2Scope = true; App.Instance.GotoSearch(); } });

            // Ctrl+Shift+N: New window
            SetupAccelerator(
                VirtualKey.N,
                VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift,
                () => App.LaunchNewWindow());

            // F1: Help
            SetupAccelerator(
                VirtualKey.F1,
                VirtualKeyModifiers.None,
                () => App.Instance.ShowHelp());

            // Reset is Alt+Home to match Edge
            // A key accelerator doesn't work though if keyboard focus is in the ListView because of this issue:
            // https://github.com/microsoft/microsoft-ui-xaml/issues/9885
            // As a workaround, intercept Alt+Home before it goes to the ListView

            //SetupAccelerator(
            //    VirtualKey.Home,
            //    VirtualKeyModifiers.Menu,
            //    () => App.ResetAndGoHome());

            RootFrame.PreviewKeyDown += (s, e2) =>
            {
                if (e2.Key != VirtualKey.Home)
                {
                    return;
                }

                if (GetKeyModifiersForThread() == KeyModifiers.Alt)
                {
                    App.ResetAndGoHome();
                    e2.Handled = true;
                }
            };

        }

        /// <summary>
        /// Set up a single root accelerator
        /// </summary>
        void SetupAccelerator(VirtualKey key, VirtualKeyModifiers modifiers, Action action)
        {
            var accel = new KeyboardAccelerator()
            {
                Key = key,
                Modifiers = modifiers
            };
            accel.Invoked += (_, e) =>
            {
                // Mark handled or the invoke will raise twice
                e.Handled = true;

                action();
            };
            RootFrame.KeyboardAccelerators.Add(accel);

            // Keep a second copy so we can call from WebView2
            _acceleratorActions[(key, modifiers)] = action;
        }

        // Copy of the accelerators so that we can call them from WebView2.
        static Dictionary<(VirtualKey, VirtualKeyModifiers), Action> _acceleratorActions
            = new Dictionary<(VirtualKey, VirtualKeyModifiers), Action>();

        /// <summary>
        /// Try to invoke a keyboard accelerator matching the given key and modifiers.
        /// Used by WebView2 to forward keyboard shortcuts that it captures.
        /// </summary>
        internal static bool TryInvokeAccelerator(VirtualKey key, VirtualKeyModifiers modifiers)
        {
            if (_acceleratorActions.TryGetValue((key, modifiers), out var action))
            {
                action();
                return true;
            }
            return false;
        }


        // Process the activation args we get when activated by app redirection
        internal void ProcessActivationArgs(AppActivationArguments args = null)
        {
            //while(!Debugger.IsAttached)
            //{
            //    Thread.Sleep(1000);
            //}

            if (!ProcessActivationArgsWorker(args))
            {
                ProcessCommandLine();
            }
        }


        /// <summary>
        /// Process the activation arguments (different than command line).
        /// This must be called on the thread of the args.
        /// Returns true if something was processed.
        /// </summary>
        bool ProcessActivationArgsWorker(AppActivationArguments activationArgs = null)
        {
            // On a redirected activation, we can't use AppInstance.GetActivatedEventArgs()
            if (activationArgs == null)
            {
                activationArgs = AppInstance.GetCurrent().GetActivatedEventArgs();
            }

            DebugLog.Append($"Activation kind: {activationArgs.Kind}");

            // If launched with "tempo:Button", search for "Button"
            if (activationArgs.Kind == ExtendedActivationKind.Protocol)
            {
                var uri = (activationArgs.Data as IProtocolActivatedEventArgs).Uri;
                DebugLog.Append($"protocol launch: {uri}");

                // Say the launch is "tempo:Button?scope=winappsdk"
                // AbsolutePath is "Button"
                var searchTerm = uri.AbsolutePath;

                // Query is "?scope=winappsdk" in that example
                var query = uri.Query;
                if (!string.IsNullOrEmpty(query))
                {
                    var queryParams = HttpUtility.ParseQueryString(query);
                    var scope = queryParams.Get("scope");

                    // In the search results, what should be selected
                    InitialSelection = queryParams.Get("selection");

                    if(scope == null)
                    {
                        DebugLog.Append("Scope not set in URL");
                    }
                    else
                    {
                        // Set the ApiScope to the requested value. We'll set _initialScopeSet
                        // so that we don't overwrite this with what we saved on the last run

                        switch (scope.ToLower())
                        {
                            case ApiScopeNames.WinAppSdk:
                                IsWinAppScope = true;
                                _initialScopeSet = true;
                                break;

                            case "custom":
                                IsCustomApiScope = true;
                                _initialScopeSet = true;
                                break;

                            case ApiScopeNames.Windows:
                                IsWinPlatformScope = true;
                                _initialScopeSet = true;
                                break;

                            case ApiScopeNames.Win32:
                                IsWin32Scope = true;
                                _initialScopeSet = true;
                                break;

                            case ApiScopeNames.WebView2:
                                IsWebView2Scope = true;
                                _initialScopeSet = true;
                                break;

                            case ApiScopeNames.DotNet:
                                IsDotNetScope = true;
                                _initialScopeSet = true;
                                break;

                            case ApiScopeNames.DotNetWindows:
                                IsDotNetWindowsScope = true;
                                _initialScopeSet = true;
                                break;

                            default:
                                // We haven't set _initialScopeSet,
                                // so later we'll restore to whatever scope was used the last time
                                DebugLog.Append($"Unknown scope: {scope}");
                                break;

                        }
                    }


                    // Copy in the Settings if we got them in the arguments
                    var settings = queryParams.Get("settings");
                    if (settings != null)
                    {
                        Manager.Settings = Settings.FromJson(settings);
                    }

                }


                // Post so that we can finish initialization
                Manager.PostToUIThread(() => App.Instance.GotoSearch(searchTerm));

            }

            else
            {
                return false;
            }

            return true;
        }


        /// <summary>
        /// In the first navigation to SearchResults, make this the selected item
        /// </summary>
        static internal string InitialSelection = null;

        /// <summary>
        /// Run an Action on the UI thread
        /// </summary>
        static void RunOnUIThread(Action action)
        {
            var dq = App.HomePage.DispatcherQueue;
            if (dq.HasThreadAccess)
            {
                action();
            }
            else
            {
                App.HomePage.DispatcherQueue.TryEnqueue(() => action());
            }
        }


        public string CustomFullPath = null;

        /// <summary>
        /// Check for filenames that should be loaded. This is called by HomePage by which point we have things loaded.
        /// </summary>

        static readonly CommandLineProcessor CommandLine = new CommandLineProcessor(Environment.GetCommandLineArgs());

        /// <summary>
        /// Attach to the parent process's console and reopen stdout/stderr
        /// so Console.WriteLine works from a WinExe (GUI subsystem) app.
        /// </summary>
        static void AttachToParentConsole()
        {
            AttachConsole(ATTACH_PARENT_PROCESS);

            // After AttachConsole, stdout/stderr need to be reopened
            var stdout = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
            Console.SetOut(stdout);
            var stderr = new StreamWriter(Console.OpenStandardError()) { AutoFlush = true };
            Console.SetError(stderr);
        }


        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        static extern bool FreeConsole();

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        static extern bool AttachConsole(int dwProcessId);
        const int ATTACH_PARENT_PROCESS = -1;

        /// <summary>
        /// Print command line help to the console and exit.
        /// </summary>
        static void ShowCommandLineHelp()
        {
            AttachToParentConsole();

            Console.WriteLine();
            Console.WriteLine("Tempo API Viewer");
            Console.WriteLine();
            Console.WriteLine("Usage: tempo [options] [files...]");
            Console.WriteLine();
            Console.WriteLine("Options:");
            Console.WriteLine("  <filename(s)>            Open file(s) as custom API scope (.dll, .winmd, .nupkg)");
            Console.WriteLine("  /ps [files]              Open PowerShell with Tempo: drive (no UI)");
            Console.WriteLine("  /diff <file1> <file2>    Compare two API sets");
            Console.WriteLine("  /winappsdk               Set API scope to WinAppSDK");
            Console.WriteLine("  /windows                 Set API scope to Windows platform");
            Console.WriteLine("  /win32                   Set API scope to Win32 metadata");
            Console.WriteLine("  /webview2                Set API scope to WebView2");
            Console.WriteLine("  /dotnet                  Set API scope to .NET runtime");
            Console.WriteLine("  /dotnetwindows           Set API scope to .NET Windows Desktop");
            Console.WriteLine("  /help, /?                Show this help");
            Console.WriteLine();
        }

        void ProcessCommandLine()
        {
            if (CommandLine.NormalizedCommandArgs.Length == 0)
            {
                return;
            }

            // If an API scope was specified on the command line, set it
            if (CommandLine.ApiScope != null)
            {
                _initialScopeSet = true;

                switch (CommandLine.ApiScope)
                {
                    case ApiScopeNames.WinAppSdk:
                        IsWinAppScope = true;
                        break;
                    case ApiScopeNames.Windows:
                        IsWinPlatformScope = true;
                        break;
                    case ApiScopeNames.Win32:
                        IsWin32Scope = true;
                        break;
                    case ApiScopeNames.WebView2:
                        IsWebView2Scope = true;
                        break;
                    case ApiScopeNames.DotNet:
                        IsDotNetScope = true;
                        break;
                    case ApiScopeNames.DotNetWindows:
                        IsDotNetWindowsScope = true;
                        break;
                }
            }

            // If asked, wait for a debugger to be attached
            if (CommandLine.NeedWaitForDebugger)
            {
                while (!Debugger.IsAttached)
                {
                    Thread.Sleep(TimeSpan.FromSeconds(1));
                }
            }

            // If /diff was used on the command line, check for syntax errors
            if (CommandLine.HasIncompleteDiff)
            {
                _ = MyMessageBox.Show("Usage: Tempo /diff file1 file2\r\nFiles can be dll, winmd, nupkg, or directory",
                                      "Invalid paramters",
                                      closeButtonText: "OK");
            }

            // If a filename couldn't be resolved, show an error
            if (CommandLine.InvalidPathArgument != null)
            {
                _ = MyMessageBox.Show(CommandLine.InvalidPathArgument, "Invalid path", closeButtonText: "OK");
                return;
            }

            // If we have a valid /diff, set up diff mode
            if (CommandLine.IsDiffMode)
            {
                Manager.Settings.CompareToBaseline = true;

                // On the initial display of the diff, show a message box offering to copy to the clipboard
                OfferToCopyResultsToClipboard = true;

                // (bugbug) When launched with /diff, it hangs on the HomePage for a bit while loading.
                // It should be going straight to the loading page and showing a dialog.
                // Work around this for now by at least disabling the HomePage
                var homePage = HomePage.Instance;
                if (homePage != null)
                {
                    homePage.IsEnabled = false;
                }
            }

            // If we got custom filenames, start opening them
            var commandLineFilenames = CommandLine.CustomFilenames;
            if (commandLineFilenames != null && commandLineFilenames.Count != 0)
            {
                // commandLineFilenames is a list of file or directory names
                // Replace the directory names with the names of all the children files
                var expanded = Helpers.ExpandDirectories(commandLineFilenames);

                // Set this so that we don't change the scope to whatever was used the last time
                _initialScopeSet = true;

                DesktopManager2.CustomApiScopeFileNames.Value = expanded.ToArray();

                CustomApiScopeLoader.StartMakeCurrent(navigateToSearchResults: true);

                // Switch to Custom API scope. Don't use the property setter because it will trigger a FilePicker
                _isCustomApiScope = true;
                SaveCurrentScope();

                RaisePropertyChange(nameof(IsCustomApiScope));
            }

            // If this was a /diff command line, start opening the baseline filenames
            if (CommandLine.DiffBaselineFilename != null)
            {
                // baselineFilename is a single file or directory name
                // Replace the directory name with the names of all the children files
                var baselineFilenames = Helpers.ExpandDirectories(new string[] { CommandLine.DiffBaselineFilename });
                BaselineApiScopeLoader.StartMakeCurrent(baselineFilenames.ToArray());

                // This has to be called after the StartMakeCurrent,
                // because Start clears it (bugbug)
                Manager.Settings.CompareToBaseline = true;
            }

        }

        ///// <summary>
        ///// For each provided path, if it's a file add it to the return list,
        ///// if it's a directory then add its children files to the return list
        ///// </summary>
        //private List<string> ExpandDirectories(IEnumerable<string> paths)
        //{
        //    var newList = new List<string>();

        //    foreach (var path in paths)
        //    {
        //        if(!Directory.Exists(path))
        //        {
        //            newList.Add(path);
        //            continue;
        //        }

        //        var files = Directory.EnumerateFiles(path);
        //        newList.AddRange(files);
        //    }

        //    return newList;
        //}

        // DoSearch checks this, and when true (when using /diff),
        // prompts the user to copy results to the clipboard
        public static bool OfferToCopyResultsToClipboard = false;

        public static MainWindow Window { get; private set; }

        public static IntPtr WindowHandle { get; private set; }


        // App.Current returns Application, App.Instance returns App
        // Getting App avoids the need for type casting, and also instance members
        // (Instance properties to enable INPC)
        static public App Instance { get; private set; }

        // Main window so that we can get the XamlRoot and DispatcherQueue
        static public HomePage HomePage;

        // IsWinPlatformScope means show the Windows APIs
        static bool _isWinPlatformScope = false;
        public bool IsWinPlatformScope
        {
            get { return _isWinPlatformScope; }
            set
            {
                _isWinPlatformScope = value;
                SaveCurrentScope();

                if (value)
                {
                    // bugbug: optimize this so that if it's already started, don't start again?
                    WinPlatformScopeLoader.StartMakeCurrent();
                }

                RaisePropertyChange();
                RaisePropertyChange(nameof(ApiScopeName));
            }
        }

        // AppDataContainer setting names
        const string _currentScopeSettingName = "ApiScope";
        const string _winAppSdkChannelSettingName = "WinAppSdkChannel";
        const string _webView2ChannelSettingName = "WebView2Channel";

        /// <summary>
        /// Persist the scope to settings
        /// </summary>
        /// <param name="scope"></param>
        void SaveCurrentScope()
        {
            string scope = nameof(IsWinPlatformScope);

            if (IsWinAppScope)
            {
                scope = nameof(IsWinAppScope);
            }
            else if (IsWebView2Scope)
            {
                scope = nameof(IsWebView2Scope);
            }
            else if (IsDotNetScope)
            {
                scope = nameof(IsDotNetScope);
            }
            else if (IsDotNetWindowsScope)
            {
                scope = nameof(IsDotNetWindowsScope);
            }
            else if (IsCustomApiScope)
            {
                scope = nameof(IsCustomApiScope);
            }
            else if (IsWin32Scope)
            {
                scope = nameof(IsWin32Scope);
            }
            else
            {
                Debug.Assert(scope == nameof(IsWinPlatformScope));
            }

            ApplicationDataContainer settings = ApplicationData.Current.RoamingSettings;
            settings.Values[_currentScopeSettingName] = scope;

            RaisePropertyChange(nameof(ApiScopeName));

            // Save the WinAppSDK channel name (preview/experimental/stable)
            settings.Values[_winAppSdkChannelSettingName] = WinAppSDKChannel.ToString();

            // Save the WebView2 channel name (stable/preview)
            settings.Values[_webView2ChannelSettingName] = WebView2Channel.ToString();
        }

        /// <summary>
        /// Update the current API scope from settings
        /// </summary>
        ///
        bool _initialScopeSet = false;
        internal void InitializeToPreviousScopeFromSettings()
        {
            if (_initialScopeSet)
            {
                return;
            }
            _initialScopeSet = true;

            ApplicationDataContainer settings = ApplicationData.Current.RoamingSettings;

            // Need to read the WASDK channel name before setting the scope
            if (settings.Values.TryGetValue(_winAppSdkChannelSettingName, out var channelSetting))
            {
                if (Enum.TryParse(typeof(WinAppSDKChannel), channelSetting as string, out var channel))
                {
                    _winAppSDKChannel = (WinAppSDKChannel)channel;
                    RaisePropertyChange(nameof(WinAppSDKChannel));
                }
            }

            // Read the WebView2 channel name
            if (settings.Values.TryGetValue(_webView2ChannelSettingName, out var webView2ChannelSetting))
            {
                if (Enum.TryParse(typeof(WebView2Channel), webView2ChannelSetting as string, out var wv2Channel))
                {
                    _webView2Channel = (WebView2Channel)wv2Channel;
                    RaisePropertyChange(nameof(WebView2Channel));
                }
            }

            if (settings.Values.TryGetValue(_currentScopeSettingName, out var scope))
            {
                DebugLog.Append($"Settings ApiScope: {scope}");

                // Windows platform is the default unless something else is set

                switch (scope as string)
                {
                    case "IsWinAppScope":
                        IsWinAppScope = true;
                        break;

                    case "IsCustomApiScope":
                        if (CustomApiScopeLoader.HasFile)
                        {
                            IsCustomApiScope = true;
                        }
                        else
                        {
                            IsWinPlatformScope = true;
                        }
                        break;

                    case "IsWebView2Scope":
                        IsWebView2Scope = true;
                        break;

                    case "IsDotNetScope":
                        IsDotNetScope = true;
                        break;

                    case "IsDotNetWindowsScope":
                        IsDotNetWindowsScope = true;
                        break;

                    case "IsWin32Scope":
                        IsWin32Scope = true;
                        break;

                    default:
                        Debug.Assert((scope as string) == nameof(IsWinPlatformScope));
                        IsWinPlatformScope = true;
                        break;
                }
            }
            else
            {
                // This is a first-time startup, default to Windows APIs
                IsWinPlatformScope = true;
            }
        }


        /// <summary>
        /// Reload the current API scope with latest settings.
        /// This is called after the projection mode is changed between c# and c++
        /// </summary>
        internal void ReloadCurrentApiScope()
        {
            if (_isWinPlatformScope)
            {
                WinPlatformScopeLoader.StartMakeCurrent();
            }
            else if (_isWinAppScope)
            {
                WinAppScopeLoader.StartMakeCurrent();
            }
            else if (_isWin32Scope)
            {
                Win32ScopeLoader.StartMakeCurrent();
            }
            else
            {
                CustomApiScopeLoader.StartMakeCurrent();
            }

            // Also, if the baseline is loaded, reload it too
            if (Manager.Settings.CompareToBaseline == true)
            {
                BaselineApiScopeLoader.StartMakeCurrent(App.Instance.BaselineFilenames);
            }
        }

        static public WinAppScopeLoader WinAppScopeLoader = null;

        /// <summary>
        /// Call StartLoadWinPlatformScope if necessary and get Manager.WindowsTypeSet set
        /// </summary>

        /// <summary>
        /// Helper for callers like EnsureWinPlatformScopeStarted
        /// </summary>






        /// <summary>
        /// Either "Wildcard" or "Regex"
        /// </summary>
        public string SearchSyntaxName
        {
            get
            {
                if (Manager.Settings.IsWildcardSyntax)
                {
                    return "Allow wildcards";
                }
                else
                {
                    return "Allow Regex";
                }
            }
        }


        /// <summary>
        /// Name of the API scope ("Windows", "WinAppSDK", "Win32", "Custom")
        /// </summary>
        public string ApiScopeName
        {
            get
            {
                // bugbug: redo this

                if (IsWinPlatformScope)
                {
                    return "Windows APIs";
                }
                else if (IsWinAppScope)
                {
                    return "WindowsAppSdk APIs";
                }
                else if (IsCustomApiScope)
                {
                    return "Custom APIs";
                }
                else if (IsWin32Scope)
                {
                    return "Win32 APIs";
                }
                else if (IsWebView2Scope)
                {
                    return "WebView2 APIs";
                }
                else if (IsDotNetScope)
                {
                    return "DotNet Runtime APIs";
                }
                else if (IsDotNetWindowsScope)
                {
                    return "DotNet Windows Desktop APIs";
                }

                // can get here if everything's false temporarily during a transition
                return "";
            }
        }

        // IsWinAppScope means show the WinAppSDK APIs
        static bool _isWinAppScope = false;
        public bool IsWinAppScope
        {
            get { return _isWinAppScope; }
            set
            {
                if (_isWinAppScope == value)
                {
                    return;
                }

                _isWinAppScope = value;
                SaveCurrentScope();

                if (value)
                {
                    WinAppScopeLoader.StartMakeCurrent();
                }

                RaisePropertyChange();
                RaisePropertyChange(nameof(ApiScopeName));
            }
        }


        // IsWebView2Scope means show the WebView2 APIs
        public bool IsWebView2Scope
        {
            get { return _isWebView2Scope; }
            set
            {
                if (_isWebView2Scope == value)
                {
                    return;
                }

                _isWebView2Scope = value;
                SaveCurrentScope();

                if (value)
                {
                    WebView2ScopeLoader.StartMakeCurrent();
                }

                RaisePropertyChange();
                RaisePropertyChange(nameof(ApiScopeName));
            }
        }
        static bool _isWebView2Scope = false;
        static internal WebView2ScopeLoader WebView2ScopeLoader = null;


        // IsWin32Scope means show the Win32 metadata project
        static bool _isWin32Scope = false;
        public bool IsWin32Scope
        {
            get { return _isWin32Scope; }
            set
            {
                if (_isWin32Scope == value)
                {
                    return;
                }

                _isWin32Scope = value;
                SaveCurrentScope();

                if (value)
                {
                    Win32ScopeLoader.StartMakeCurrent();
                }

                RaisePropertyChange();
                RaisePropertyChange(nameof(ApiScopeName));
            }
        }
        static internal Win32ScopeLoader Win32ScopeLoader = null;


        public bool IsDotNetScope
        {
            get { return _isDotNetScope; }
            set
            {
                if (_isDotNetScope == value)
                {
                    return;
                }

                _isDotNetScope = value;
                SaveCurrentScope();

                if (value)
                {
                    _dotNetScopeLoader.StartMakeCurrent();
                }

                RaisePropertyChange();
                RaisePropertyChange(nameof(ApiScopeName));
            }
        }
        static DotNetScopeLoader _dotNetScopeLoader = null;
        static bool _isDotNetScope = false;



        public bool IsDotNetWindowsScope
        {
            get { return _isDotNetWindowsScope; }
            set
            {
                if (_isDotNetWindowsScope == value)
                {
                    return;
                }

                _isDotNetWindowsScope = value;
                SaveCurrentScope();

                if (value)
                {
                    _dotNetWindowsScopeLoader.StartMakeCurrent();
                }

                RaisePropertyChange();
                RaisePropertyChange(nameof(ApiScopeName));
            }
        }
        static DotNetWindowsScopeLoader _dotNetWindowsScopeLoader = null;
        static bool _isDotNetWindowsScope = false;

        internal bool IsDotNetCoreEnabled => !string.IsNullOrEmpty(DotNetScopeLoader.DotNetCorePath);
        internal bool IsDotNetWindowsEnabled => !string.IsNullOrEmpty(DotNetScopeLoader.DotNetWindowsPath);



        // IsCustomApiScope means show the APIs that were selected with a file picker
        public bool IsCustomApiScope
        {
            get { return _isCustomApiScope; }
            set
            {
                if (_isCustomApiScope == value)
                {
                    return;
                }

                _isCustomApiScope = value;
                SaveCurrentScope();

                if (value)
                {
                    CustomApiScopeLoader.EnsurePickedAndStartMakeCurrent();
                }

                RaisePropertyChange();
                RaisePropertyChange(nameof(ApiScopeName));
            }
        }

        /// <summary>
        /// Figure out what custom APIs to load and start loading them, or select them if already loaded
        /// </summary>
        /// <returns></returns>


        /// <summary>
        /// Call StartLoadCustomScope if necessary and get Manager.CustomMRTypeSet set
        /// </summary>
        /// <param name="files"></param>
        /// <param name="navigateToSearchResults"></param>

        /// <summary>
        /// Close the custom API scope and load it again
        /// </summary>
        static public void ReloadCustomApiScope()
        {
            // Load custom APIs and make current scope selection
            if (App.Instance.IsCustomApiScope)
            {
                // Already selected, pick and load
                CustomApiScopeLoader.StartMakeCurrent();
            }
            else
            {
                // Select, which will trigger a pick and load
                App.Instance.IsCustomApiScope = true;
            }
        }



        /// <summary>
        /// Pick new custom metadata files and add to the current set
        /// </summary>






        /// <summary>
        /// Replace the current custom filenames with a new array, re-loading files
        /// </summary>
        public void ReplaceCustomApis(string[] newFilenames)
        {
            CloseCustomScope(false);

            DesktopManager2.CustomApiScopeFileNames.Value = newFilenames;

            if (IsCustomApiScope)
            {
                if (newFilenames.Length == 0)
                {
                    // Custom APIs are being shown, but we just closed the last one
                    IsWinPlatformScope = true;
                }

                else
                {
                    // Reload the new, smaller list of files
                    ReloadCustomApiScope();
                }
            }
        }



        /// <summary>
        /// Show the file open picker to load metadata files, then start the load
        /// </summary>
        /// <returns></returns>




        /// <summary>
        /// Show a file picker to pick winmd/nupkg/dll files
        /// </summary>
        /// <returns></returns>
        static public async Task<IEnumerable<string>> TryPickMetadataFilesAsync()
        {
            // Create a folder picker.
            var filePicker = new Windows.Storage.Pickers.FileOpenPicker();

            // 1. Retrieve the window handle (HWND) of the current WinUI 3 window.
            var hWnd = WinRT.Interop.WindowNative.GetWindowHandle(MainWindow.Instance);

            // 2. Initialize the folder picker with the window handle (HWND).
            WinRT.Interop.InitializeWithWindow.Initialize(filePicker, hWnd);

            // Use the folder picker as usual.
            filePicker.FileTypeFilter.Add(".dll");
            filePicker.FileTypeFilter.Add(".winmd");
            filePicker.FileTypeFilter.Add(".nupkg");
            var files = await filePicker.PickMultipleFilesAsync();
            var filenames = from f in files select f.Path;
            if (filenames.FirstOrDefault() == null)
            {
                // Canceled
                return null;
            }

            return filenames;
        }


        static bool _isCustomApiScope = false;
        internal static CustomScopeLoader CustomApiScopeLoader = null;

        /// <summary>
        /// Close the custom API scope, clear the settings, and go to the Windows APIs
        /// </summary>
        /// <param name="goHome"></param>
        public static void CloseCustomScope(bool goHome)
        {
            var isCurrent = Manager.CustomMRTypeSet != null && Manager.CustomMRTypeSet.IsCurrent;
            Manager.CustomMRTypeSet = Manager.CustomTypeSet = null;

            // Bugbug: workaround for x:Bind ignoring the two-way binding when this value is null

            App.CustomApiScopeLoader.Close();

            if (isCurrent && goHome)
            {
                App.Instance.IsWinPlatformScope = true;
                App.GoHome();
            }
        }

        /// <summary>
        /// Baseline API scope used for comparissons
        /// </summary>
        public bool IsBaselineScopeLoaded
        {
            get
            {
                return Manager.BaselineTypeSet != null;
            }
        }

        /// <summary>
        /// Make IsBaselineScopeLoaded go false
        /// </summary>


        /// <summary>
        /// Filenames that make up the baseline API scope (for comparissons)
        /// </summary>
        public string[] BaselineFilenames
        {
            get { return _baselineFilenames; }
            set
            {
                _baselineFilenames = value;
                RaisePropertyChange();
            }
        }
        string[] _baselineFilenames = null;

        internal static BaselineScopeLoader BaselineApiScopeLoader = null;

        /// <summary>
        /// Complete when StartLoadBaselineScope has finished
        /// </summary>
        public async static Task<bool> EnsureBaselineScopeAsync()
        {
            if (BaselineApiScopeLoader == null)
            {
                // Already finished
                return true;
            }

            // Wait for it to finish
            return await BaselineApiScopeLoader.EnsureLoadedAsync();
        }

        static void GoToWindowsScopeAndGoHome()
        {
            App.Instance.IsWinPlatformScope = true;
            App.GoHome();
        }

        const string _customFilenamesKey = "CustomFilenames";

        /// <summary>
        /// Save CustomApiScopeFileNames to ApplicationData settings
        /// </summary>
        static internal void SaveCustomFilenamesToSettings()
        {
            ApplicationDataContainer localSettings = ApplicationData.Current.LocalSettings;

            string setting;
            var sb = new StringBuilder();
            var filenames = DesktopManager2.CustomApiScopeFileNames.Value;

            if (filenames != null && filenames.Length != 0)
            {
                foreach (var f in DesktopManager2.CustomApiScopeFileNames.Value)
                {
                    sb.Append($"{f};");
                }

                sb.Remove(sb.Length - 1, 1);
            }

            setting = sb.ToString();

            // Write to the ApplicationDataContainer
            // There's a size limit on these values and it can throw
            try
            {
                //localSettings.Values[_customFilenamesKey] = setting;
                WriteSetting(localSettings.Values, _customFilenamesKey, setting);
            }
            catch (Exception ex)
            {
                DebugLog.Append(ex, $"Failed to save custom filenames setting");
            }
        }

        /// <summary>
        /// Write a value to an IPropertySet, which is an ApplicationDataContainer storage.
        /// This works around the size limitation to ADC by spreading over multiple values
        /// </summary>
        static void WriteSetting(IPropertySet properties, string key, string setting)
        {
            // Clear out any old settings
            for (int i = 0; i < _maxSettingsValues; i++)
            {
                string keyT;
                if (i == 0)
                    keyT = key;
                else
                    keyT = key + i.ToString();

                properties.Remove(keyT);
            }

            // Write the setting to as many values as is necessary
            // (Write 8000 bytes at a time, the limit is 8192?)
            for (int i = 0; i < _maxSettingsValues; i++)
            {
                // The first key is just whatever was input. Then it's "foo1", "foo2", ...
                string keyT;
                if (i == 0)
                    keyT = key;
                else
                    keyT = key + i.ToString();

                if (setting.Length < _maxSettingsValueSize)
                {
                    // What's left to write is small enough, write it and we're done
                    properties[keyT] = setting;
                    return;
                }

                // Write the first chunk of bytes, remove it from the bytes to write, then move on
                properties[keyT] = setting.Substring(0, _maxSettingsValueSize);
                setting = setting.Substring(_maxSettingsValueSize);
            }

            throw new Exception("Setting too long");

        }

        /// <summary>
        /// Load CustomApiScopeFileNames from ApplicationData settings
        /// </summary>
        void LoadCustomFilenamesFromSettings()
        {
            ApplicationDataContainer localSettings = Windows.Storage.ApplicationData.Current.LocalSettings;

            var sb = new StringBuilder();
            var key = _customFilenamesKey;

            // Read the value, which may be spread over multiple keys due to ADC value size limit
            for (int i = 0; i < _maxSettingsValues; i++)
            {
                // First value is "foo", then "foo1", "foo2", etc.
                string keyT;
                if (i == 0)
                    keyT = key;
                else
                    keyT = key + i.ToString();

                var value = localSettings.Values[keyT] as string;
                if (string.IsNullOrEmpty(value))
                {
                    // We've run out of values to read. Take what's been accumlated and use that
                    var string2 = sb.ToString();
                    if (string.IsNullOrEmpty(string2))
                    {
                        return;
                    }

                    var filenames = sb.ToString().Split(';').ToArray();
                    DesktopManager2.CustomApiScopeFileNames.Value = filenames;
                    return;
                }

                sb.Append(value);
            }
        }

        const int _maxSettingsValues = 10;
        const int _maxSettingsValueSize = 4000;

        static ApiScopeLoader WinPlatformScopeLoader = null;

        /// <summary>
        /// Ensure that the current API scope is done loading.
        /// Returns false if canceled
        /// </summary>
        /// <returns></returns>
        async public static Task<bool> EnsureApiScopeLoadedAsync()
        {
            // Regardless of what's selected, also ensure the baseline is selected
            if (BaselineApiScopeLoader.IsLoadingOrLoaded)
            {
                await BaselineApiScopeLoader.EnsureLoadedAsync();
            }

            var loader = GetCurrentApiScopeLoader();
            return await loader.EnsureLoadedAsync();

        }

        static public ApiScopeLoader GetCurrentApiScopeLoader()
        {
            switch (true)
            {
                case true when _isWinAppScope:
                    return WinAppScopeLoader;

                case true when _isWebView2Scope:
                    return WebView2ScopeLoader;

                case true when _isCustomApiScope:
                    return CustomApiScopeLoader;

                case true when _isWin32Scope:
                    return Win32ScopeLoader;

                case true when _isDotNetScope:
                    return _dotNetScopeLoader;

                case true when _isDotNetWindowsScope:
                    return _dotNetWindowsScopeLoader;

                default:
                    Debug.Assert(_isWinPlatformScope);
                    return WinPlatformScopeLoader;
            }
        }


        //TextReader GetAppTextResource(string name)
        //{
        //    // bugbug: make this async

        //    // mikehill_ua: missing using for StorageFile
        //    var uri = new Uri("ms-appx:///" + name);
        //    var asyncOp = StorageFile.GetFileFromApplicationUriAsync(uri);
        //    var file = asyncOp.AsTask().GetAwaiter().GetResult();
        //    var inputStream = file.OpenReadAsync().AsTask().GetAwaiter().GetResult();
        //    var classicStream = inputStream.AsStreamForRead();
        //    return new StreamReader(classicStream);
        //}

        // mikehill_ua: BackRequestedEventArgs could not be found
        //static private void NavigateBackRequested(object sender, BackRequestedEventArgs e)
        //{
        //    if (e.Handled)
        //        return;

        //    e.Handled = true;
        //    GoBack();
        //}


        static internal Stack<object> NavigationStateStack = new Stack<object>();

        static void InternalNavigate(Type type, object parameter)
        {
            // Disable the UI until ready
            RootFrame.IsEnabled = false;

            RootFrame.Navigate(type, parameter);
        }

        public static void GotoNamespaces(string initial)
        {
            InternalNavigate(typeof(NamespaceView), initial);
        }

        public static void GotoSettings()
        {
            InternalNavigate(typeof(SettingsPage), null);
        }

        public static void GotoAssembly(AssemblyViewModel assemblyVM)
        {
            InternalNavigate(typeof(AssemblyDetailView), assemblyVM);
        }

        public static void GotoAssemblies()
        {
            InternalNavigate(typeof(AssemblyBrowseView), null);
        }

        /// <summary>
        /// Show the search filters, either navigating or in a flyout
        /// </summary>
        internal static void GotoFilters(bool showOld = false)
        {
            // See if someone wants to handle the filters (show it in a flyout)
            var args = new FilterRequestedEventArgs() { ShowOld = showOld };
            FilterRequested?.Invoke(null, args);

            // Otherwise, navigate to the Filters page
            if (!args.Handled)
            {
                InternalNavigate(typeof(Filters3), null);
            }
        }

        /// <summary>
        /// Event to get called back if the search filters UI should be shown
        /// </summary>
        static internal event EventHandler<FilterRequestedEventArgs> FilterRequested;

        internal class FilterRequestedEventArgs : EventArgs
        {
            internal bool Handled { get; set; } = false;

            /// <summary>
            /// Show the old/bad UI
            /// </summary>
            internal bool ShowOld { get; set; }
        }


        /// <summary>
        /// Go to the SearchResults page (if not already there) and put focus on the search box
        /// </summary>
        public void GotoSearch(string text = null)
        {
            if (text == null)
            {
                text = App.Instance.SearchText;
            }

            InternalNavigate(typeof(SearchResults), text);
        }

        double _contentScaling = 1.0;
        public int ContentScalingPercent
        {
            get { return (int)(_contentScaling * 100); }
            set
            {
                _contentScaling = (float)value / 100.0;
                RaisePropertyChange();
                RaisePropertyChange(nameof(ContentScaling));
            }
        }

        public double ContentScaling
        {
            get { return _contentScaling; }
        }

        /// <summary>
        /// Go to the home page
        /// </summary>
        public static void GoHome(string searchString = null)
        {
            InternalNavigate(typeof(HomePage), searchString);
        }

        /// <summary>
        /// The search text (search text boxes bind to this)
        /// </summary>
        public string SearchText
        {
            get { return _searchText; }
            set
            {
                if (value != _searchText)
                {
                    _searchText = value;
                    RaisePropertyChange();
                }
            }
        }
        string _searchText;

        public static void ClearBackStack()
        {
            RootFrame.BackStack.Clear();
            NavigationStateStack.Clear();
        }

        public static bool CanGoBack
        {
            get { return RootFrame.CanGoBack; }
        }

        public static void GoBack()
        {
            if (RootFrame.Content is SearchResults)
            {
                var root = (RootFrame.Content as SearchResults) as MySerializableControl;
                if (root != null)
                {
                    if (root.TryNavigateBack())
                    {
                        return;
                    }
                }
            }

            if (RootFrame.CanGoBack)
            {
                RootFrame.GoBack();
            }
        }

        public static string HeadingConnectedAnimationKey = "HeadingConnectedAnimationKey";

        public const int MinWidthForTwoColumns = 800;
        public const int MinWidthForThreeColumns = 1000;

        public static void NavigateColorsPage()
        {
            RootFrame.Navigate(typeof(ColorsIllustration), null);
        }
        public static void NavigateTypeRampPage()
        {
            RootFrame.Navigate(typeof(TypeRampIllustration));
        }
        public static void NavigateSymbolsIllustration()
        {
            RootFrame.Navigate(typeof(SymbolsIllustration));
        }

        public static void Navigate(MemberOrTypeViewModelBase memberVM)
        {
            InternalNavigate(GetViewTypeFor(memberVM), memberVM);
        }

        /// <summary>
        /// Show a page with types that reference the given type
        /// </summary>
        public static void NavigateToReferencingTypes(TypeViewModel typeVM)
        {
            InternalNavigate(typeof(ReferencingTypes), typeVM);
        }

        public static Type GetViewTypeFor(MemberOrTypeViewModelBase memberVM)
        {
            if (memberVM is TypeViewModel)
            {
                return typeof(TypeDetailView);
            }
            else
            {
                return typeof(MemberDetailView);
            }

        }

        public static MySerializableControl GetViewFor(MemberOrTypeViewModelBase memberVM)
        {
            if (memberVM is TypeViewModel)
            {
                return new TypeDetailView();
            }
            else
            {
                return new MemberDetailView();
            }

        }
        // bugbug: make this IEnumerable<string>
        static public IList<object> Namespaces { get; private set; }

        private void App_UnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
        {
            // mikehill_ua: Need a new implementation
#if false
            var d = new MessageDialog(e.Exception.Message + "\n" + e.Exception.StackTrace.ToString());
            e.Handled = true;
            var t = d.ShowAsync();
#endif

            e.Handled = true;
            DebugLog.Append(e.Exception, "Unhandled exception");
        }

        private void UnhandledExceptionManager_UnhandledException(object sender, CommonUnhandledExceptionArgs e)
        {
            DebugLog.Append(e.Exception, $"Unhandled exception in {e.Location}");
        }

        static private RootFrame RootFrame
        {
            get; set;
        }

        static internal void EnableRoot()
        {
            RootFrame.IsEnabled = true;
        }

        internal static void GoToMsdn()
        {
            if (CurrentItem == null)
            {
                return;
            }

            var address = MsdnHelper.CalculateDocPageAddress(CurrentItem);
            if (string.IsNullOrEmpty(address))
            {
                DebugLog.Append($"No MSDN address for {CurrentItem}");
                return;
            }

            // Defense in depth: don't crash the app if we come up with a bad URI
            try
            {
                DebugLog.Append($"Launching {address}");
                _ = Launcher.LaunchUriAsync(new Uri(address));
            }
            catch (Exception ex)
            {
                DebugLog.Append(ex, $"Failed to launch {address}");
            }
        }

        static public List<TypeViewModel> AllTypes;


        [Flags]
        enum KeyModifiers
        {
            None = 0,
            Control = 1,
            Alt = 2,
            Shift = 4,

            // Not reliable
            //Windows = 8
        }
        //KeyModifiers _keyModifiers = KeyModifiers.None;
        //bool _leftAlt = false;
        //bool _rightAlt = false;


        // Copy the MSDN link for the MemberViewModel to the clipboard
        public static void CopyMsdnLink(bool asMarkdown = false)
        {
            if (CurrentItem == null)
            {
                return;
            }
            var msdnAddress = MsdnHelper.CalculateDocPageAddress(CurrentItem);

            var dataPackage = new DataPackage();
            if (asMarkdown)
            {
                dataPackage.SetText($"[{CurrentItem.MemberPrettyName}]({msdnAddress})");
                Clipboard.SetContent(dataPackage);
            }
            else
            {
                var htmlFragment = $"<a href='{msdnAddress}'>{CurrentItem}</a>";
                string clipboardData = ClipboardHelper3.BuildClipboardData(htmlFragment, null, new Uri(msdnAddress));

                // If this is a generic type, get the angle brackets out before we go to HTML
                var itemName = CurrentItem.MemberPrettyName;
                itemName = itemName.Replace("<", "&lt;");
                itemName = itemName.Replace(">", "&gt;");

                dataPackage.SetHtmlFormat(clipboardData);
                dataPackage.SetText(msdnAddress);
                Clipboard.SetContent(dataPackage);
            }
        }

        // The current member/type being viewed
        static MemberOrTypeViewModelBase _currentItem = null;
        public static MemberOrTypeViewModelBase CurrentItem
        {
            get { return _currentItem; }
            internal set
            {
                _currentItem = value;

                // The DocUrl is calculated from the CurrentItem
                Instance.RaisePropertyChange(nameof(CurrentItemDocUrl));
            }
        }

        /// <summary>
        /// URL of the document page for the current item
        /// </summary>
        public Uri CurrentItemDocUrl
        {
            get
            {
                var address = MsdnHelper.CalculateDocPageAddress(CurrentItem);
                if (string.IsNullOrEmpty(address))
                {
                    return null;
                }
                else
                {
                    return new Uri(address);
                }
            }
        }

        public static void ToggleEventFilter()
        {
            if (Manager.Settings.MemberKind != MemberKind.Event)
                Manager.Settings.MemberKind = MemberKind.Event;
            else
                Manager.Settings.MemberKind = MemberKind.Any;
        }

        public static void ToggleFieldFilter()
        {
            if (Manager.Settings.MemberKind != MemberKind.Field)
                Manager.Settings.MemberKind = MemberKind.Field;
            else
                Manager.Settings.MemberKind = MemberKind.Any;
        }
        public static void ToggleMethodFilter()
        {
            if (Manager.Settings.MemberKind != MemberKind.Method)
                Manager.Settings.MemberKind = MemberKind.Method;
            else
                Manager.Settings.MemberKind = MemberKind.Any;
        }

        public static void TogglePropertyFilter()
        {
            if (Manager.Settings.MemberKind != MemberKind.Property)
                Manager.Settings.MemberKind = MemberKind.Property;
            else
                Manager.Settings.MemberKind = MemberKind.Any;
        }

        public static void ToggleConstructorFilter()
        {
            if (Manager.Settings.MemberKind != MemberKind.Constructor)
                Manager.Settings.MemberKind = MemberKind.Constructor;
            else
                Manager.Settings.MemberKind = MemberKind.Any;
        }


        public static void ToggleTypeFilter()
        {
            if (Manager.Settings.MemberKind != MemberKind.Type)
                Manager.Settings.MemberKind = MemberKind.Type;
            else
                Manager.Settings.MemberKind = MemberKind.Any;
        }

        public static void ToggleCaseSensitive()
        {
            Manager.Settings.CaseSensitive = !Manager.Settings.CaseSensitive;
        }

        public static void ToggleInternals()
        {
            Manager.Settings.InternalInterfaces = !Manager.Settings.InternalInterfaces;
        }

        /// <summary>
        /// True if we're in the process of navigating to Home
        /// </summary>
        static public bool HeadedHome = false;
        internal static void ResetAndGoHome()
        {
            // This tells us, when Settings changeds below, that we don't need
            // to respond to it with a new search
            HeadedHome = true;

            try
            {
                ResetSettings();
            }
            finally
            {
                HeadedHome = false;
            }

            Instance.SearchText = "";
            MoveToMainAndFocusToSearch();
        }

        static internal void ResetSettings()
        {
            Manager.ResetSettings();
            //var oldSettings = Manager.Settings;
            //Manager.Settings = new Settings();
            //Manager.Settings.TransferEvents(oldSettings);
        }

        bool? _usingCppProjections = null;

        /// <summary>
        /// Indicates that we're projecting to C++ (e.g. IVector) rather than C# (e.g. IList)
        /// </summary>
        public bool UsingCppProjections
        {
            get
            {
                if (_usingCppProjections == null)
                {
                    _usingCppProjections = false;

                    ApplicationDataContainer settings = ApplicationData.Current.RoamingSettings;
                    if (settings.Values.TryGetValue(nameof(UsingCppProjections), out var value))
                    {
                        _usingCppProjections = (bool)value;
                    }

                    DebugLog.Append($"{(_usingCppProjections == true ? "C++" : "C#")} projections");

                }
                return _usingCppProjections == true;
            }
            set
            {
                _usingCppProjections = value;

                DebugLog.Append($"{(_usingCppProjections == true ? "C++" : "C#")} projections");

                ApplicationDataContainer settings = ApplicationData.Current.LocalSettings;
                settings.Values[nameof(UsingCppProjections)] = value;

                RaisePropertyChange();
            }
        }

        WinAppSDKChannel _winAppSDKChannel = WinAppSDKChannel.Stable;
        public WinAppSDKChannel WinAppSDKChannel
        {
            get { return _winAppSDKChannel; }
            set
            {
                if (_winAppSDKChannel != value)
                {
                    _winAppSDKChannel = value;
                    RaisePropertyChange();

                    // Reload WinAppSDK
                    Manager.WindowsAppTypeSet = null;
                    WinAppScopeLoader?.Close();
                    WinAppScopeLoader = new WinAppScopeLoader();
                    WinAppScopeLoader.StartMakeCurrent();

                    // Notify the Window to update its title bar
                    ApiScopeLoader.RaiseApiScopeInfoChanged();

                    // Save this change
                    SaveCurrentScope();
                }
            }
        }


        // Default to Stable, but this can be overwritten at startup from app settings
        WebView2Channel _webView2Channel = WebView2Channel.Stable;

        public WebView2Channel WebView2Channel
        {
            get { return _webView2Channel; }
            set
            {
                if (_webView2Channel != value)
                {
                    _webView2Channel = value;
                    RaisePropertyChange();

                    // Reload WebView2
                    Manager.WebView2TypeSet = null;
                    WebView2ScopeLoader?.Close();
                    WebView2ScopeLoader = new WebView2ScopeLoader();
                    WebView2ScopeLoader.StartMakeCurrent();

                    ApiScopeLoader.RaiseApiScopeInfoChanged();

                    SaveCurrentScope();
                }
            }
        }

        private static void MoveToMainAndFocusToSearch()
        {
            if (RootFrame.Content is HomePage)
            {
                (RootFrame.Content as HomePage).FocusToSearchString();
            }
            else
            {
                RootFrame.Navigate(typeof(HomePage)); // bugbug: helper method
            }
        }

        //private void RootFrame_KeyDown(object sender, KeyRoutedEventArgs e)
        //{
        //    if (e.Key == VirtualKey.Control)
        //        _keyModifiers |= KeyModifiers.Control;

        //    // bugbug: Not sure how to track Alt.  When you do Alt-Tab, you see the Alt
        //    // got down, but not come back up
        //    //else if (e2.Key == VirtualKey.Menu)
        //    //    _keyModifiers |= KeyModifiers.Alt;

        //}
        //private void RootFrame_KeyUp(object sender, KeyRoutedEventArgs e)
        //{
        //    // bugbug: no way to get key modifiers?
        //    if (e.Key == VirtualKey.Control)
        //        _keyModifiers &= ~KeyModifiers.Control;
        //    else if (e.Key == VirtualKey.Menu)
        //        _keyModifiers &= ~KeyModifiers.Alt;
        //}

        void OnNavigationFailed(object sender, NavigationFailedEventArgs e)
        {
            throw new Exception("Failed to load Page " + e.SourcePageType.FullName);
        }

        /// <summary>
        /// Invoked when application execution is being suspended.  Application state is saved
        /// without knowing whether the application will be terminated or resumed with the contents
        /// of memory still intact.
        /// </summary>
        /// <param name="sender">The source of the suspend request.</param>
        /// <param name="e">Details about the suspend request.</param>
        //private void OnSuspending(object sender, SuspendingEventArgs e)
        //{
        //    var deferral = e.SuspendingOperation.GetDeferral();
        //    //TODO: Save application state and stop any background activity
        //    deferral.Complete();
        //}

        // Used for search results highlighting.
        // Globals are bad, but it's nice to be able to drop in a SearchHighlighter at any point and have it just work.
        static SearchExpression _searchExpression = null;
        static public SearchExpression SearchExpression
        {
            get { return _searchExpression; }
            set
            {
                if (_searchExpression == value)
                {
                    return;
                }

                _searchExpression = value;
                SearchExpressionChanged?.Invoke(null, null);
            }
        }

        static public event EventHandler<object> SearchExpressionChanged;

        [Conditional("DEBUG")]
        static public void ShowDebugErrorDialog(Exception e)
        {
            var contentDialog = new ContentDialog();
            contentDialog.PrimaryButtonText = "Close";
            contentDialog.Title = "Exception";
            contentDialog.Content = e.Message;
            var t = contentDialog.ShowAsync();
        }

        /// <summary>
        /// Launch a new window (process) with the same state as the current one.
        /// </summary>
        internal static void LaunchNewWindow()
        {
            var encodedSearchText = System.Net.WebUtility.UrlEncode(App.Instance.SearchText);

            string currentItemString = "";
            var currentItem = App.CurrentItem;
            if (currentItem != null)
            {
                if (currentItem is TypeViewModel currentType)
                {
                    currentItemString = $"type:{currentType.FullName}";
                }
                else if (currentItem is MemberViewModelBase currentMember)
                {
                    currentItemString = $"member:{currentMember.FullName}";
                }
            }
            currentItemString = $"selection={System.Net.WebUtility.UrlEncode(currentItemString)}";

            var settings = Manager.Settings.ToJson();
            settings = $"settings={System.Net.WebUtility.UrlEncode(settings)}";

            DebugLog.Append($"Launching new window with search={encodedSearchText}, currentItemString={currentItemString}, and settings");
            var uri = new Uri($"tempo:{encodedSearchText}?{currentItemString}&{settings}");
            _ = Launcher.LaunchUriAsync(uri);
        }

        /// <summary>
        /// Show help in a separate window
        /// </summary>
        internal void ShowHelp()
        {
            HelpPage.Show();




        }

        /// <summary>
        /// True means show a pane with the Microsoft doc page
        /// </summary>
        public bool ShowingDocPage
        {
            get
            {
                if (_showingDocPage == null)
                {
                    // Default to false, but read the setting
                    _showingDocPage = false;

                    var setting = ApplicationData.Current.LocalSettings.Values[nameof(ShowingDocPage)] as string;
                    if (setting != null)
                    {
                        if (bool.TryParse(setting, out var showing))
                        {
                            _showingDocPage = showing;
                        }
                    }
                }

                return _showingDocPage == true;
            }

            set
            {
                if (_showingDocPage != value)
                {
                    _showingDocPage = value;
                    RaisePropertyChange();
                    ApplicationData.Current.LocalSettings.Values[nameof(ShowingDocPage)] = _showingDocPage.ToString();
                }
            }
        }
        bool? _showingDocPage = null;

        /// <summary>
        /// Height of the pane that shows the docs page, kept the same on all views
        /// </summary>
        public GridLength DocPaneHeight
        {
            get { return _docPaneHeight; }
            set
            {
                _docPaneHeight = value;
                RaisePropertyChange();
            }
        }
        GridLength _docPaneHeight = new GridLength(1, GridUnitType.Star);

        /// <summary>?
        /// Used in an x:Bind to get the DocPaneHeight if doc pane is open, zero if closed
        /// </summary>
        internal GridLength CalcDocPaneHeight(GridLength docHeight2, bool? isOpen)
        {
            return isOpen == true ? docHeight2 : new GridLength(0);
        }

        /// <summary>
        /// Used in an x:Bind to write back the updated DocPaneHeight when the doc pane is open, ignored if closed
        /// </summary>
        /// <param name="docHeight"></param>
        internal void UpdateDocPaneHeight(GridLength docHeight)
        {
            // If the doc pane is closed, don't store the zero height
            if (ShowingDocPage)
            {
                DocPaneHeight = docHeight;
            }
        }


        public bool IsLightTheme
        {
            get { return _isLightTheme; }

            set
            {
                if (_isLightTheme != value)
                {
                    _isLightTheme = value;

                    if (value)
                    {
                        // Need to maintain mutual exclusion manually or the radio buttons get confused
                        IsDarkTheme = IsSystemTheme = false;
                        SaveThemeSetting();
                    }

                    RaisePropertyChange();
                }
            }
        }
        bool _isLightTheme = false;

        public bool IsDarkTheme
        {
            get { return _isDarkTheme; }
            set
            {
                if (_isDarkTheme != value)
                {
                    _isDarkTheme = value;

                    if (value)
                    {
                        // Need to maintain mutual exclusion manually or the radio buttons get confused
                        IsLightTheme = IsSystemTheme = false;
                        SaveThemeSetting();
                    }

                    RaisePropertyChange();
                }
            }
        }
        bool _isDarkTheme = false;

        public bool IsSystemTheme
        {
            get { return _isSystemTheme; }
            set
            {
                if (_isSystemTheme != value)
                {
                    _isSystemTheme = value;

                    if (value)
                    {
                        // Need to maintain mutual exclusion manually or the radio buttons get confused
                        IsLightTheme = IsDarkTheme = false;
                        SaveThemeSetting();
                    }

                    RaisePropertyChange();

                }
            }
        }
        bool _isSystemTheme = false;

        /// <summary>
        /// Save the light/dark theme setting
        /// </summary>
        void SaveThemeSetting([CallerMemberName] string theme = null)
        {
            try
            {
                // bugbug:
                // This call to the Values vector is frequently AV'ing, only in a Release build,
                // at this call stack. And only this use of ADC.
                // Repro is to just launch the app a bunch of times
                //
                //  System.Private.CoreLib.dll!System.Delegate.DynamicInvokeImpl(object[] args) Line 92 C#
                // 	System.Private.CoreLib.dll!System.Delegate.DynamicInvoke(object[] args) Line 61 C#
                // 	WinRT.Runtime.dll!WinRT.DelegateExtensions.DynamicInvokeAbi(System.Delegate del, object[] invoke_params)    Unknown
                //  WinRT.Runtime.dll!ABI.Windows.Foundation.Collections.IMapMethods<string, object>.Insert(WinRT.IObjectReference obj, string key, object value)   Unknown
                //  WinRT.Runtime.dll!ABI.System.Collections.Generic.IDictionaryMethods<string, object>.Indexer_Set(WinRT.IObjectReference obj, string key, object value)   Unknown
                //  Microsoft.Windows.SDK.NET.dll!Windows.Storage.ApplicationDataContainerSettings.this[string].set(string key, object value)   Unknown
                //  TempoUwp.dll!Tempo.App.SaveThemeSetting(string theme) Line 2149 C#

                ApplicationDataContainer localSettings = ApplicationData.Current.LocalSettings;
                localSettings.Values[_themeSettingName] = theme;
            }
            catch (Exception)
            { }

            RaisePropertyChange(nameof(ElementTheme));
        }
        static string _themeSettingName = "ThemeSetting3";

        /// <summary>
        /// Load the light/dark theme setting
        /// </summary>
        void LoadThemeSetting()
        {
            ApplicationDataContainer localSettings = ApplicationData.Current.LocalSettings;
            if (localSettings.Values.TryGetValue(_themeSettingName, out var theme))
            {
                switch (theme)
                {
                    case nameof(IsLightTheme):
                        IsLightTheme = true;
                        break;

                    case nameof(IsDarkTheme):
                        IsDarkTheme = true;
                        break;

                    default:
                        IsSystemTheme = true;
                        break;
                }
            }
            else
            {
                IsSystemTheme = true;
            }
        }

        /// <summary>
        /// Element theme (light/dark)
        /// </summary>
        public ElementTheme ElementTheme
        {
            get
            {
                if (IsLightTheme)
                    return ElementTheme.Light;
                else if (IsDarkTheme)
                    return ElementTheme.Dark;
                else
                    return ElementTheme.Default;
            }
        }

        public static string PackageCachePath = @$"{ApplicationData.Current.LocalCacheFolder.Path}\Tempo\Tempo_Packages";

        /// <summary>
        /// Cycle theme through default/light/dark with repeated calls
        /// </summary>
        public void ToggleTheme()
        {
            if (IsSystemTheme)
            {
                IsLightTheme = true;
            }
            else if (IsLightTheme)
            {
                IsDarkTheme = true;
            }
            else
            {
                IsSystemTheme = true;
            }
        }

        /// <summary>
        /// Get a user-friendly page name
        /// </summary>
        static public string PageTitleOf(Type type)
        {
            switch (type)
            {
                case Type t when t == typeof(HomePage):
                    return "Home";
                case Type t when t == typeof(SearchResults):
                    return "Search Results";
                default:
                    return type.Name;
            }
        }


        /// <summary>
        /// Is the user looking at HomePage?
        /// </summary>
        static public bool CurrentIsHomePage
        {
            get
            {
                if ((App.Window?.Content as RootFrame)?.Content is not Tempo.HomePage)
                {
                    return false;
                }

                return true;
            }
        }

        /// <summary>
        /// Is the user looking at the search results page?
        /// </summary>
        static public bool CurrentIsSearchResultsPage
        {
            get
            {
                if ((App.Window?.Content as RootFrame)?.Content is not Tempo.SearchResults)
                {
                    return false;
                }
                return true;
            }
        }



        #region NuGet package source settings

        const string _nuGetSourceSettingName = nameof(NuGetSourceUriString);
        public string NuGetSourceUriString { get; private set; } = "";

        const string _useCustomNuGetSourceUriName = nameof(UseCustomNuGetSourceUri);
        public bool UseCustomNuGetSourceUri { get; private set; }

        /// <summary>
        /// Load settings telling where to get nuget packages from
        /// </summary>
        void LoadNuGetSourceSetting()
        {
            var settings = ApplicationData.Current.LocalSettings.Values;

            // Get the custom URI to use
            if (settings.TryGetValue(_nuGetSourceSettingName, out var value))
            {
                NuGetSourceUriString = value as string ?? "";
            }

            // Get whether to use the custom URI or just nuget.org
            if (settings.TryGetValue(_useCustomNuGetSourceUriName, out var useCustom))
            {
                UseCustomNuGetSourceUri = (bool)useCustom;
            }

            // Copy the custom URI down into the layer where the loader can see it.
            // Either push down the custom URI (if enabled) or "nuget.org"
            if (UseCustomNuGetSourceUri)
            {
                if(!DesktopManager2.TryGetNuGetFeedUri(NuGetSourceUriString, out var feedUri))
                {
                    DebugLog.Append("Invalid URI loaded for nuget feed: " + NuGetSourceUriString);
                }
                DesktopManager2.NuGetFeedUri = feedUri;
            }
            else
            {
                DesktopManager2.NuGetFeedUri = DesktopManager2.DefaultNuGetFeedUri;
            }
        }

        /// <summary>
        /// Save the settings to optionally indicate the location of nuget packages.
        /// Saves both to local properties and to the application container properties
        /// </summary>
        internal void SaveNuGetSourceSetting(string sourceUriString, bool useCustom)
        {
            var localSettings = ApplicationData.Current.LocalSettings.Values;

            // Save the custom URI
            var valid = DesktopManager2.TryGetNuGetFeedUri(sourceUriString, out var feedUri);
            if (!valid)
            {
                DebugLog.Append("Bad NuGet feed URI being saved");
                feedUri = DesktopManager2.DefaultNuGetFeedUri;
            }

            // Update the URI copy in the core layer to either the custom value or default
            if (useCustom)
            {
                DesktopManager2.NuGetFeedUri = feedUri;
            }
            else
            {
                DesktopManager2.NuGetFeedUri = DesktopManager2.DefaultNuGetFeedUri;
            }

            // Save the custom URI to local and to app data container settings
            NuGetSourceUriString = sourceUriString?.Trim() ?? "";
            if (NuGetSourceUriString.Length == 0)
            {
                localSettings.Remove(_nuGetSourceSettingName);
            }
            else
            {
                localSettings[_nuGetSourceSettingName] = NuGetSourceUriString;
            }

            // Save bool to local and to app data container settings
            localSettings[_useCustomNuGetSourceUriName] = useCustom;
            UseCustomNuGetSourceUri = useCustom;

            RaisePropertyChange(nameof(NuGetSourceUriString));
            RaisePropertyChange(nameof(UseCustomNuGetSourceUri));
        }

        static public async void ReportNuGetAccessError(
            ApiScopeLoader loader,
            string apisName)
        {
            ReportLoadError(loader, apisName, nugetError: true, null);
        }

        static public async void ReportNupkgLoadError(
            ApiScopeLoader loader,
            string apisName)
        {
            ReportLoadError(loader, apisName, nugetError: false, null);
        }

        static public async void ReportNonAssembliesError(
            ApiScopeLoader loader,
            string[] nonAssemblies)
        {
            ReportLoadError(loader, null, nugetError: false, nonAssemblies);
        }


        /// <summary>
        /// Handle a nuget loading error, possibly showing an error dialog
        /// </summary>
        static private async void ReportLoadError(
            ApiScopeLoader loader, 
            string apisName, 
            bool nugetError,
            string[] nonAssemblies)
        {
            // Forward to the UI thread if not already there
            if (Manager.IsMainThread == false)
            {
                Manager.PostToUIThread(() => ReportLoadError(loader, apisName, nugetError, nonAssemblies));
                return;
            }

            // If the error is coming from a background loader then don't show a dialog yet;
            // wait and see if they try to use it
            if (loader?.IsSelected != true)
            {
                return;
            }

            // Only show the dialog on the home page or search results page
            if (!App.CurrentIsHomePage && !App.CurrentIsSearchResultsPage)
            {
                return;
            }

            // Ensure that the "loading" dialog is down before the load error dialog goes up
            loader.CloseLoadingDialog();

            // Show the error dialog
            if (nugetError)
            {
                DebugLog.Append("Showing nuget load error dialog");
                NugetErrorDialog.Show(apisName);
            }
            else if(nonAssemblies != null)
            {
                DebugLog.Append("Showing non-assembly error dialog");
                NonAssemblyErrorDialog.Show(nonAssemblies);
            }
            else
            {
                DebugLog.Append("Showing load error dialog");
                LoadErrorDialog.Show(apisName);
            }
        }


        #endregion
    }


}

