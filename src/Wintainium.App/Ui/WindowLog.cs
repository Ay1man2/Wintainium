using System.Collections.ObjectModel;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Wintainium.Core.Logging;

namespace Wintainium.App.Ui;

/// <summary>One line in the log pane.</summary>
public sealed record LogLine(string Text, Brush Brush);

/// <summary>
/// The log pane and status bar (the Write-Host override of v0.3.0). Lines can come from any
/// thread; they are added on the window's thread in the order they were written.
/// </summary>
public sealed class WindowLog : ILog
{
    private const int ContextLines = 12;

    private readonly Dispatcher dispatcher;
    private readonly ScrollViewer scroll;
    private readonly TextBlock status;
    private readonly List<string> promptContext = [];

    public WindowLog(Dispatcher dispatcher, ScrollViewer scroll, TextBlock status)
    {
        this.dispatcher = dispatcher;
        this.scroll = scroll;
        this.status = status;
    }

    public ObservableCollection<LogLine> Lines { get; } = [];

    /// <summary>A line was added; raised on the window's thread.</summary>
    public event Action<LogLine, LogColor>? Written;

    public void Write(string text, LogColor color = LogColor.Default)
    {
        text ??= "";
        if (text.Trim().Length == 0)
        {
            return;
        }

        OnUi(() =>
        {
            string line = text.TrimEnd();
            var added = new LogLine(line, Palette.For(color));
            Lines.Add(added);
            promptContext.Add(line);
            scroll.ScrollToEnd();
            Written?.Invoke(added, color);
        });
    }

    public void Progress(string text) => OnUi(() => status.Text = (text ?? "").Trim());

    /// <summary>Sets the status bar ("Ready" or a busy label).</summary>
    public void SetStatus(string text) => Progress(text);

    /// <summary>An action starts: its questions show only lines written from here on, not those of an earlier check.</summary>
    internal void StartPromptContext() => promptContext.Clear();

    /// <summary>
    /// The last 12 lines written since the previous question, then forgets them (Show-Prompt).
    /// </summary>
    internal string TakePromptContext()
    {
        string ctx = string.Join("\n", promptContext.TakeLast(ContextLines));
        promptContext.Clear();
        return ctx;
    }

    private void OnUi(Action action)
    {
        if (dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            // Invoke, not BeginInvoke: a question asked right after a line must see that line
            dispatcher.Invoke(action);
        }
    }
}

/// <summary>The window's colours for log lines and the summary (v0.3.0 colorMap).</summary>
public static class Palette
{
    public static readonly Brush Default = Make("#CDD6F4");
    public static readonly Brush Green = Make("#A6E3A1");
    public static readonly Brush Amber = Make("#F9E2AF");
    public static readonly Brush Red = Make("#F38BA8");
    public static readonly Brush Muted = Make("#A6ADC8");
    public static readonly Brush Accent = Make("#CBA6F7");
    public static readonly Brush Dim = Make("#6C7086");

    private static readonly Dictionary<LogColor, Brush> Map = new()
    {
        [LogColor.Default] = Default,
        [LogColor.Yellow] = Amber,
        [LogColor.Red] = Red,
        [LogColor.Green] = Green,
        [LogColor.Cyan] = Make("#89DCEB"),
        [LogColor.DarkCyan] = Make("#74C7EC"),
        [LogColor.DarkGray] = Make("#6C7086"),
        [LogColor.Gray] = Make("#BAC2DE"),
        [LogColor.White] = Make("#FFFFFF"),
    };

    public static Brush For(LogColor color) => Map.GetValueOrDefault(color, Default);

    private static SolidColorBrush Make(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
}
