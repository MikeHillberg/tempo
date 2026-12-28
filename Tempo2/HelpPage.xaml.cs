// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.UI.Xaml.Controls;
using System;
using Windows.Storage;

namespace Tempo;

public sealed partial class HelpPage : Page
{
    public HelpPage()
    {
        InitializeComponent();
        LoadMarkdownAsync();
    }

    static MicaWindow _openWindow = null;

    public static void Show()
    {
        if (_openWindow != null)
        {
            _openWindow?.Activate();
            return;
        }

        var helpPage = new HelpPage();

        // Use MainWindow because it has the Mica support
        _openWindow = new MicaWindow();
        _openWindow.Closed += (s, e) => _openWindow = null;

        helpPage.Loaded += (_, __) => _openWindow.SetMicaBackdrop();

        _openWindow.Content = helpPage;
        _openWindow.Title = "Tempo Help";

        _openWindow.Closed += (s, e) =>
        {
            _openWindow = null;
        };

        _openWindow.Activate();
    }

    public static void Close()
    {
        _openWindow?.Close();
        _openWindow = null;
    }

    private async void LoadMarkdownAsync()
    {
        var uri = new Uri("ms-appx:///Assets/Help.md");
        var file = await StorageFile.GetFileFromApplicationUriAsync(uri);
        _markdown.Markdown = await FileIO.ReadTextAsync(file);
    }
}
