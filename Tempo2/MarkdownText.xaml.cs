using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Tempo;

public sealed partial class MarkdownText : UserControl
{
    private static readonly Uri PackageRoot = new("ms-appx:///");
    private static readonly Regex InlinePattern = new(
        @"(?<image>!)?\[(?<label>[^\]]+)\]\((?<url>[^)]+)\)|(?<code>`[^`]+`)|(?<bold>\*\*[^*]+\*\*)|(?<italic>\*[^*]+\*)",
        RegexOptions.Compiled);

    public MarkdownText()
    {
        InitializeComponent();
    }

    public string Markdown
    {
        get => (string)GetValue(MarkdownProperty);
        set => SetValue(MarkdownProperty, value);
    }

    public static readonly DependencyProperty MarkdownProperty =
        DependencyProperty.Register(
            nameof(Markdown),
            typeof(string),
            typeof(MarkdownText),
            new PropertyMetadata(string.Empty, (sender, _) => ((MarkdownText)sender).RenderMarkdown()));

    private void RenderMarkdown()
    {
        _content.Children.Clear();
        var lines = (Markdown ?? string.Empty).Replace("\r\n", "\n").Split('\n');

        for (var i = 0; i < lines.Length;)
        {
            var line = lines[i].Trim();
            if (line.Length == 0)
            {
                i++;
                continue;
            }

            if (line.StartsWith("```", StringComparison.Ordinal))
            {
                i++;
                var codeLines = new List<string>();
                while (i < lines.Length && !lines[i].TrimStart().StartsWith("```", StringComparison.Ordinal))
                {
                    codeLines.Add(lines[i++]);
                }
                if (i < lines.Length)
                {
                    i++;
                }

                AddCodeBlock(string.Join("\n", codeLines));
                continue;
            }

            if (line.StartsWith("* ", StringComparison.Ordinal) || line.StartsWith("- ", StringComparison.Ordinal))
            {
                AddListItem(line.Substring(2));
                i++;
                continue;
            }

            var heading = Regex.Match(line, @"^(#{1,6})\s+(.+)$");
            if (heading.Success)
            {
                AddTextBlock(heading.Groups[2].Value, heading.Groups[1].Length);
                i++;
                continue;
            }

            var paragraphLines = new List<string> { line };
            i++;
            if (i < lines.Length && lines[i].Trim() == "===")
            {
                AddTextBlock(string.Join(" ", paragraphLines), 1);
                i++;
                continue;
            }

            while (i < lines.Length &&
                   lines[i].Trim().Length > 0 &&
                   !IsBlockStart(lines[i].Trim()))
            {
                paragraphLines.Add(lines[i].Trim());
                i++;
            }

            AddTextBlock(string.Join(" ", paragraphLines));
        }
    }

    private static bool IsBlockStart(string line) =>
        line.StartsWith("```", StringComparison.Ordinal) ||
        line.StartsWith("* ", StringComparison.Ordinal) ||
        line.StartsWith("- ", StringComparison.Ordinal) ||
        Regex.IsMatch(line, @"^#{1,6}\s+");

    private void AddTextBlock(string text, int headingLevel = 0)
    {
        var block = new RichTextBlock
        {
            FontSize = headingLevel switch
            {
                1 => 30,
                2 => 24,
                3 => 20,
                _ => 16
            },
            FontWeight = headingLevel > 0 ? FontWeights.SemiBold : FontWeights.Normal,
            Margin = new Thickness(0, 0, 0, headingLevel > 0 ? 12 : 8),
            TextWrapping = TextWrapping.Wrap
        };
        var paragraph = new Paragraph();
        AddInlines(paragraph.Inlines, text);
        block.Blocks.Add(paragraph);
        _content.Children.Add(block);
    }

    private void AddListItem(string text)
    {
        var block = new RichTextBlock
        {
            Margin = new Thickness(20, 0, 0, 4),
            TextWrapping = TextWrapping.Wrap
        };
        var paragraph = new Paragraph();
        paragraph.Inlines.Add(new Run { Text = "\u2022 " });
        AddInlines(paragraph.Inlines, text);
        block.Blocks.Add(paragraph);
        _content.Children.Add(block);
    }

    private void AddCodeBlock(string code)
    {
        var text = new TextBlock
        {
            FontFamily = new FontFamily("Consolas"),
            IsTextSelectionEnabled = true,
            Text = code,
            TextWrapping = TextWrapping.Wrap
        };
        _content.Children.Add(new Border
        {
            Background = (Brush)Application.Current.Resources["SystemControlBackgroundBaseLowBrush"],
            Child = text,
            Padding = new Thickness(12),
            Margin = new Thickness(0, 0, 0, 12)
        });
    }

    private static void AddInlines(InlineCollection inlines, string text)
    {
        var position = 0;
        foreach (Match match in InlinePattern.Matches(text))
        {
            if (match.Index > position)
            {
                inlines.Add(new Run { Text = text.Substring(position, match.Index - position) });
            }

            if (match.Groups["label"].Success)
            {
                var label = match.Groups["label"].Value;
                var uri = new Uri(PackageRoot, match.Groups["url"].Value);
                if (match.Groups["image"].Success)
                {
                    var image = new Image
                    {
                        MaxWidth = 700,
                        MaxHeight = 600,
                        Source = new BitmapImage(uri),
                        Stretch = Stretch.Uniform
                    };
                    inlines.Add(new InlineUIContainer { Child = image });
                }
                else
                {
                    var hyperlink = new Hyperlink { NavigateUri = uri };
                    hyperlink.Inlines.Add(new Run { Text = label });
                    inlines.Add(hyperlink);
                }
            }
            else if (match.Groups["code"].Success)
            {
                inlines.Add(new Run
                {
                    FontFamily = new FontFamily("Consolas"),
                    Text = match.Value.Substring(1, match.Value.Length - 2)
                });
            }
            else if (match.Groups["bold"].Success)
            {
                inlines.Add(new Run
                {
                    FontWeight = FontWeights.Bold,
                    Text = match.Value.Substring(2, match.Value.Length - 4)
                });
            }
            else
            {
                inlines.Add(new Run
                {
                    FontStyle = Windows.UI.Text.FontStyle.Italic,
                    Text = match.Value.Substring(1, match.Value.Length - 2)
                });
            }

            position = match.Index + match.Length;
        }

        if (position < text.Length)
        {
            inlines.Add(new Run { Text = text.Substring(position) });
        }
    }
}
