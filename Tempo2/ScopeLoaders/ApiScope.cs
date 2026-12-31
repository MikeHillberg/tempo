using CommonLibrary;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Tempo
{
    /// <summary>
    /// Methods to load an API Scope (Windows, WinAppSDK, Custom)
    /// Most of the work is done here, a few customizations in the per-scope derived classes
    /// </summary>
    abstract public class ApiScopeLoader : INotifyPropertyChanged
    {
        bool _isLoadingDialogCanceled = false;

        ManualResetEvent _loadCompletedEvent = null;
        ManualResetEvent _loadingThreadEvent = null;

        static bool _ensurePreloadAllScopes = false;

        internal ApiScopeLoader()
        {
            App.Instance.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName != null && e.PropertyName == nameof(App.UsingCppProjections))
                {
                    DebugLog.Append($"UsingCppProjections changed for {this.Name}: {App.Instance.UsingCppProjections}");

                    var typeSet = GetTypeSet();
                    if (typeSet != null
                        && typeSet.IsWinmd
                        && typeSet.UsesWinRTProjections != !App.Instance.UsingCppProjections)
                    {
                        Close();
                        StartMakeCurrent();
                    }
                }
            };

#if DEBUG
            foreach (var loader in ScopeLoaders)
            {
                Debug.Assert(loader.GetType() != this.GetType());
            }
#endif

            // Keep a static list of all the scope loaders
            ScopeLoaders.Add(this);
        }

        public static List<ApiScopeLoader> ScopeLoaders = new List<ApiScopeLoader>();

        /// <summary>
        /// Called when the TypeSet property is set
        /// </summary>
        void OnTypeSetLoaded()
        {
            StartEnsurePreloadAllScopes();
        }

        static CancellationTokenSource _preloadCts = null;
        static Task _preloadTask = null;

        static object _lockable = new();
        static int _preloadCounter = 0;

        public static async void StartEnsurePreloadAllScopes(bool force = false)
        {
            lock (_lockable)
            {
                if (_ensurePreloadAllScopes && !force)
                {
                    // Caller will respond to updates that the preload makes
                    return;
                }
                _ensurePreloadAllScopes = true;
            }

            Task preloadTask = null;
            int counter = 0;
            lock (_lockable)
            {
                CancellationTokenSource cts = null;
                cts = _preloadCts;
                preloadTask = _preloadTask;

                if (preloadTask != null)
                {
                    cts?.Cancel();
                    cts?.Dispose();
                    _preloadCts = null;
                }

                counter = ++_preloadCounter;
            }

            if (preloadTask != null)
            {
                DebugLog.Append("Canceling existing Preload thread");

                try
                {
                    await preloadTask;
                    DebugLog.Append("Existing Preload thread completed");
                }
                catch (Exception ex)
                {
                    DebugLog.Append($"Failed wait for previous Preload task: {ex}");
                }
            }

            lock (_lockable)
            {
                if (_preloadCounter > counter)
                {
                    // We waited for a task to complete, but another thread was waiting too and 
                    // got another thread started already
                    return;
                }

                Manager.PostToUIThread(() =>
                {
                    AreApiScopesPreloading.Value = true;
                });

                _preloadCts = new CancellationTokenSource();
                var tokenCopy = _preloadCts.Token;
                preloadTask
                    = _preloadTask
                    = Task.Run(() => PreloadThread(tokenCopy));
            }


            // Fork a thread to do the preloading in the background
            //var thread = new Thread(() => PreloadThread(PreloadThreadIndex++, false));
            //thread.Start();

            try
            {
                await preloadTask;
            }
            catch (Exception ex)
            {
                DebugLog.Append($"Failed wait for Preload task: {ex}");
            }

            DebugLog.Append("Back from PreloadThread");

            lock (_lockable)
            {
                if (_preloadCounter == counter)
                {
                    _preloadTask = null;
                    _preloadCts?.Dispose();
                    _preloadCts = null;

                    Manager.PostToUIThread(() =>
                    {
                        AreApiScopesPreloading.Value = false;
                    });

                }
                else
                {
                    DebugLog.Append("Preload task was canceled");
                }
            }
        }


        // Kernel32!SetThreadPriority
        // (Should use cswinrt package, but Copilot provided this and it's just this one simple thing)
        [DllImport("kernel32.dll")]
        static extern IntPtr GetCurrentThread();
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool SetThreadPriority(IntPtr hThread, int nPriority);
        const int THREAD_MODE_BACKGROUND_BEGIN = 0x00010000;

        /// <summary>
        /// Thread that runs preload on all the Api Scope Loaders
        /// </summary>
        static void PreloadThread(CancellationToken cancellationToken)
        {
            // Make this a fully background thread
            Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
            if (!SetThreadPriority(GetCurrentThread(), THREAD_MODE_BACKGROUND_BEGIN))
            {
                DebugLog.Append("Failed to enter background mode. Error: " + Marshal.GetLastWin32Error());
            }

            // Make a copy to avoid any risk of modifying while enumerating
            // (Don't think that can happen? No harm leaving it though)
            var scopeLoaders = ScopeLoaders.ToArray();

            // Clear any existing load errors before trying again
            foreach (var loader in scopeLoaders)
            {
                loader.ClearLoadError();
            }

            // Pass 1 of preload on all the scope loaders
            foreach (var loader in scopeLoaders)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    DebugLog.Append("PreloadThread(1) canceled");
                    return;
                }

                loader.Preload1();
            }

            // Pass 2 of preload on all the scope loaders
            foreach (var loader in scopeLoaders)
            {
                try
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        DebugLog.Append("PreloadThread(2) canceled");
                        return;
                    }

                    loader.Preload2();
                }
                catch (Exception ex)
                {
                    DebugLog.Append(ex, $"Unable to access the NuGet feed while preloading {loader.Name}");

                    Manager.PostToUIThread(() =>
                    {
                        loader.SetLoadError(ex);

                        // Don't show loader error; it will show for the search page, or for the home page for the current selection
                        //if (ex is NuGetAccessException)
                        //{
                        //    App.ReportNuGetAccessErrorAsync(loader);
                        //}
                    });
                }
            }

            DebugLog.Append("ApiScopeLoader Preload complete");
        }

        //static Task _nugetAccessDialogTask;

        protected void Preload1()
        {
            Debug.Assert(Thread.CurrentThread != Manager.MainThread);

            var typeSetLoader = this.GetTypeSetLoader();
            if (typeSetLoader != null)
            {
                var allNames = typeSetLoader.Preload1();
                if (allNames != null)
                {
                    CachedAllNames = allNames;
                }
            }
            return;
        }

        protected void Preload2()
        {
            Debug.Assert(Thread.CurrentThread != Manager.MainThread);

            var typeSetLoader = this.GetTypeSetLoader();
            if (typeSetLoader != null)
            {
                var allNames = typeSetLoader.Preload2();
                if (allNames != null)
                {
                    CachedAllNames = allNames;
                }
            }
            return;
        }

        public static ReifiedProperty<bool> AreApiScopesPreloading = new(true, oneChangeNotification: true);


        //// Implement Preload pass 1
        //protected abstract KeyValuePair<string, string>[] Preload1();

        //// Implement Preload pass 2
        //protected abstract KeyValuePair<string, string>[] Preload2();

        protected virtual TypeSetLoader GetTypeSetLoader()
        {
            return null;
        }

        // Do a full load, called from a worker thread
        protected virtual TypeSet DoOffThreadLoad()
        {
            Debug.Assert(Thread.CurrentThread != Manager.MainThread);

            var typeSetLoader = GetTypeSetLoader();
            if (typeSetLoader == null)
            {
                return null;
            }

            var typeSet = typeSetLoader.Load();
            return typeSet;
        }

        public abstract string Name { get; }

        public virtual string MenuName => Name;

        protected virtual void OnCompleted()
        {
            // This needs to wait until CurrentTypeSet is set
            _ = BackgroundHelper2.DoWorkAsync<object>(() =>
            {
                if (!IsSelected)
                {
                    return null;
                }

                // Warm the cache
                var filter = new SearchExpression();
                filter.RawValue = "Hello";

                // Don't change the iteration because we could be doing a real calculation,
                // and we don't want to interfere with that
                var iteration = Manager.RecalculateIteration;
                Manager.GetMembers(filter, iteration);

                return null;
            });
        }

        internal virtual void Close()
        {
            DebugLog.Append($"Closing {Name}");

            ClearTypeSet();
            _loadCompletedEvent = null;
            _loadingThreadEvent = null;
            _isLoadingDialogCanceled = true;

            // No throw risk; returns false if not found
            ScopeLoaders.Remove(this);

            // bugbug: if you set this to null, the x:Bind for some reason ignores it
            // (note that it's a function xBind), due to this generated code.
            // Workaround is to set to an empty array
            //private void Update_Tempo_App_Instance_BaselineFilenames(global::System.String[] obj, int phase)
            //{
            //    if (obj != null)
            //    {
            //        this.Update_M_FilenamesToText_965212445(phase);
            //    }
            //}
            App.Instance.BaselineFilenames = new string[0]; //null;
        }

        protected virtual void OnCanceled()
        {
        }

        protected abstract TypeSet GetTypeSet();
        protected abstract void SetTypeSet(TypeSet typeSet);
        protected abstract void ClearTypeSet();

        public abstract bool IsSelected { get; set; }

        KeyValuePair<string, string>[] _cachedAllNames;
        protected KeyValuePair<string, string>[] CachedAllNames
        {
            get => _cachedAllNames;
            private set
            {
                _cachedAllNames = value;
                if (value != null)
                {
                    RaiseAllNamesChanged();
                }
            }
        }

        /// <summary>
        /// All type/member names in this type set
        /// </summary>
        public KeyValuePair<string, string>[] AllNames
        {
            get
            {
                // If we have a TypeSet, and it's loaded its names, use that
                var typeSet = GetTypeSet();
                if (typeSet != null)
                {
                    if (typeSet.AllNames != null)
                    {
                        return typeSet.AllNames;
                    }
                    else
                    {
                        typeSet.RegisterAllNamesChanged(RaiseAllNamesChanged);
                    }
                }

                // Otherwise return the cached value (which too could be null)
                return CachedAllNames;
            }
        }

        OneTimeCallbacks _allNamesChangedCallback = new OneTimeCallbacks();
        public void RegisterAllNamesChanged(Action callback)
        {
            _allNamesChangedCallback.Add(callback);
        }

        void RaiseAllNamesChanged()
        {
            _allNamesChangedCallback?.Invoke();
        }

        protected abstract string LoadingMessage { get; }

        protected virtual Task<bool> OnNeedToLoadScope()
        {
            return Task.FromResult(true);
        }

        internal async void StartMakeCurrent()
        {
            DebugLog.Append($"StartMakeCurrent: {Name}");

            // If there's already in a load in progress, don't start another
            if (_loadCompletedEvent != null)
            {
                DebugLog.Append($"Load in progress ({Name})");
                return;
            }

            // If the target type set is already loaded,
            // just make it Current if it isn't already

            if (GetTypeSet() != null)
            {
                DebugLog.Append($"Target type set is already loaded: {Name}");
                Manager.CurrentTypeSet = GetTypeSet();
                return;
            }

            // We need to load the type set.
            // Initialize it to null (it may be non-null but the wrong projection language)
            // bugbug: should be creating a new loader on language changes now?
            ClearTypeSet();

            // This event will be signaled when the loading worker thread finishes
            // Make a local copy of this one too
            _loadingThreadEvent = new ManualResetEvent(false);
            var loadingThreadEvent = _loadingThreadEvent;

            // This event is signaled when the load is complete
            // This happens on the UI thread after the worker thread has completed
            // It's used to complete the async wait in the Ensure call

            _loadCompletedEvent = new ManualResetEvent(false);
            var loadCompletedEvent = _loadCompletedEvent;

            // This will be set true if the user cancels the Loading dialog
            _isLoadingDialogCanceled = false;
            Exception loadException = null;
            TypeSet typeSet = null;

            // Fork the load action
            _ = Task.Run(() =>
            {
                try
                {
                    // Clear, then set on exception
                    ClearLoadError();

                    typeSet = DoOffThreadLoad();
                    Debug.Assert(GetTypeSet() == null);

                    // TypeSet is stored by the subclass
                    SetTypeSet(typeSet);

                    // Process the new type set in the base class
                    OnTypeSetLoaded();
                }
                catch (Exception ex)
                {
                    DebugLog.Append(ex, $"Unable to load {Name}");
                    loadException = ex;

                    SetLoadError(ex);
                }

                // Run a completion on the UI thread
                // The member variable could be null now so used the copy
                loadingThreadEvent.Set();
            });

            // The event will be released either by the load completing or by the Ensure method canceling the load
            // bugbug: there must be a better way to do this than forking another thread?
            await Task.Run(() => loadingThreadEvent.WaitOne());

            // We're on the UI thread after the load thread has completed, or we're canceling
            Debug.Assert(Manager.IsMainThread == true);

            if (loadCompletedEvent != _loadCompletedEvent)
            {
                // By the time this load thread completed another load had started for this type set
                // Don't call OnCanceled; subclasses use that to pop a dialog to the user
                DebugLog.Append("Load aborted because another load started");
                return;
            }

            if (_isLoadingDialogCanceled)
            {
                // The "loading ..." dialog was canceled by the user
                DebugLog.Append($"Load was canceled ({Name})");

                // Not showing a "canceled" UI anymore; the user already knows that they clicked the cancel button
                //OnCanceled();
            }
            else
            {
                if (HadLoadError)
                {
                    // The load failed
                    DebugLog.Append("Cleaning up after load error");

                    if (loadCompletedEvent != _loadCompletedEvent)
                    {
                        // Another load started after this failed one
                        DebugLog.Append("Another load started after this failed load");
                        return;
                    }

                    // Finish the loading dialog (from EnsureLoaded) before opening another ContentDialog.
                    CloseLoadingDialog();
                    if (_loadingDialogTask != null)
                    {
                        await _loadingDialogTask;
                    }

                    // Try to show an error dialog
                    if (loadException is NuGetAccessException)
                    {
                        App.ReportNuGetAccessError(this, apisName: Name);
                    }
                    else
                    {
                        App.ReportNupkgLoadError(this, apisName: Name);
                    }
                }
                else
                {
                    // Completed successfully
                    DebugLog.Append($"Load succeeded ({Name})");
                }

                // Make this type set current if it's still the type set we
                // want after this async delay
                if (IsSelected)
                {
                    DebugLog.Append($"Making current: {Name}");
                    Manager.CurrentTypeSet = GetTypeSet();
                }
                else
                {
                    // Only occurs for Baseline (since it's never selected)?
                    if (!Name.Contains("Baseline"))
                    {
                        DebugLog.Append($"Making current but not selected: {Name}, {App.Instance.ApiScopeName}");
                    }
                }

                // MainWindow puts info about the loaded api scope in its title bar
                RaiseApiScopeInfoChanged();

                if (typeSet.NonAssemblies != null && typeSet.NonAssemblies.Length != 0)
                {
                    App.ReportNonAssembliesError(this, typeSet.NonAssemblies);
                }

                // This must be called after CurrentTypeSet is set
                OnCompleted();
            }

            DebugLog.Append($"Finishing StartMakeCurrent ({Name})");

            // Done with the thread
            _loadingThreadEvent = null;

            // This will release Ensure()
            _loadCompletedEvent.Set();
            _loadCompletedEvent = null;

            return;
        }

        public void CloseLoadingDialog()
        {
            Debug.Assert(Manager.IsMainThread == true);

            if(_loadingDialog != null)
            {
                _loadingDialog.Hide();
                _loadingDialog = null;
            }
        }

        public bool HadNuGetError { get; private set; }

        public bool HadNupkgError { get; private set; }

        public bool HadLoadError => HadNupkgError || HadNuGetError;
        public void ClearLoadError()
        {
            var previousValue = HadLoadError;

            if (previousValue)
            {
                HadNupkgError = HadNuGetError = false;
                RaisePropertyChanged(nameof(HadLoadError));
            }
        }

        public void SetLoadError(Exception ex)
        {
            if (NuGetAccessException.IsAccessFailure(ex))
            {
                HadNuGetError = true;
            }
            else
            {
                HadNupkgError = true;
            }

            RaisePropertyChanged(nameof(HadLoadError));

        }

        /// <summary>
        /// Info about the API Scope changed (such as WASDK channel)
        /// </summary>
        static public event EventHandler ApiScopeInfoChanged;

        // INPC
        public event PropertyChangedEventHandler PropertyChanged;
        protected void RaisePropertyChanged([CallerMemberName] string propertyName = null)
        {
            Manager.PostToUIThread(() =>
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
            });
        }

        static public void RaiseApiScopeInfoChanged()
        {
            ApiScopeInfoChanged?.Invoke(null, EventArgs.Empty);
        }

        internal bool IsLoaded => GetTypeSet() != null;
        internal bool IsLoadingOrLoaded => _loadCompletedEvent != null || IsLoaded;

        /// <summary>
        //// Make sure loading has completed, showing a dialog if necessary
        /// </summary>
        internal Task<bool> EnsureLoadedAsync()
        {
            return EnsureLoadedAsync(LoadingMessage);
        }

        Task _loadingDialogTask = null;
        LoadingDialog _loadingDialog = null;


        private async Task<bool> EnsureLoadedAsync(string loadingMessage)
        {
            // We might be loaded already, or a load might have been canceled
            var loadCompletedEvent = _loadCompletedEvent;
            if (loadCompletedEvent == null)
            {
                DebugLog.Append($"EnsureLoaded already loaded ({Name})");

                if (IsSelected)
                {
                    DebugLog.Append($"EnsureLoaded already selected: {Name}");
                    return true;
                }
                else
                {
                    // This only happens for Baseline, because it's never selected?

                    if (!Name.Contains("Baseline"))
                    {
                        DebugLog.Append($"EnsureLoaded loaded but not selected: {Name}");
                    }

                    return false;
                }
            }

            // We're in the middle of a load

            try
            {
                // Show a "Loading" message while we're downloading from nuget.org
                _loadingDialog = new LoadingDialog
                {
                    Message = loadingMessage,
                    XamlRoot = App.HomePage.XamlRoot
                };

                DebugLog.Append($"Showing loading dialog: {loadingMessage}");

                // Get as a Task so that we can await it
                _loadingDialogTask = _loadingDialog.ShowAsync().AsTask();

                // Convert the load-completed event to a task (must be a better way to do this?)
                var loadCompletedEventTask = Task.Run(() => loadCompletedEvent.WaitOne());

                // Wait for either the load to complete, or the dialog to be canceled by the user
                await Task.WhenAny(new Task[] { loadCompletedEventTask, _loadingDialogTask });
                bool isCanceled = _loadingDialog?.IsCanceled == true;
                CloseLoadingDialog();

                DebugLog.Append($"Done with loading dialog {loadingMessage}");

                if(isCanceled)
                {
                    DebugLog.Append($"EnsureLoaded canceled ({Name})");

                    _isLoadingDialogCanceled = true;
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                CloseLoadingDialog();

                DebugLog.Append(ex, $"Exception in EnsureLoadedAsync");
                Debug.Assert(false);
                return false;
            }
        }

    }



}
