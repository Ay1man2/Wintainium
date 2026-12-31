using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Wintainium.App.Ui;

/// <summary>
/// The base of every question box: the same width, frame and buttons (Boxes.xaml), as tall as its content
/// and centred on its owner. It holds a context text, details, the question, an optional body
/// (<see cref="System.Windows.Controls.ContentControl.Content"/>) and the buttons.
/// </summary>
public class BoxWindow : Window
{
    public static readonly DependencyProperty ContextProperty =
        DependencyProperty.Register(nameof(Context), typeof(string), typeof(BoxWindow), new PropertyMetadata(""));

    public static readonly DependencyProperty DetailsProperty =
        DependencyProperty.Register(nameof(Details), typeof(string), typeof(BoxWindow), new PropertyMetadata(""));

    public static readonly DependencyProperty QuestionProperty =
        DependencyProperty.Register(nameof(Question), typeof(string), typeof(BoxWindow), new PropertyMetadata(""));

    public static readonly DependencyProperty ButtonsProperty =
        DependencyProperty.Register(nameof(Buttons), typeof(object), typeof(BoxWindow));

    public static readonly DependencyProperty LeftButtonProperty =
        DependencyProperty.Register(nameof(LeftButton), typeof(object), typeof(BoxWindow));

    public static readonly DependencyProperty StepTextProperty =
        DependencyProperty.Register(nameof(StepText), typeof(string), typeof(BoxWindow), new PropertyMetadata(""));

    public BoxWindow()
    {
        Style = (Style)Application.Current.FindResource("Box");
        Title = "Wintainium";
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        // on a small screen the body shrinks and scrolls, so the buttons stay visible
        MaxHeight = SystemParameters.WorkArea.Height;
        DoubleClickGuard.Watch(this);
    }

    /// <summary>Which step this box is when several follow each other, such as "Step 1 of 2"; "" hides it.</summary>
    public string StepText
    {
        get => (string)GetValue(StepTextProperty);
        set => SetValue(StepTextProperty, value);
    }

    /// <summary>The log lines above the question; "" hides them.</summary>
    public string Context
    {
        get => (string)GetValue(ContextProperty);
        set => SetValue(ContextProperty, value);
    }

    /// <summary>A longer text between the context and the question; "" hides it. It scrolls when it doesn't fit.</summary>
    public string Details
    {
        get => (string)GetValue(DetailsProperty);
        set => SetValue(DetailsProperty, value);
    }

    /// <summary>The question itself. Always visible, so keep it short; "" hides it.</summary>
    public string Question
    {
        get => (string)GetValue(QuestionProperty);
        set => SetValue(QuestionProperty, value);
    }

    /// <summary>The buttons at the bottom right, usually a StackPanel of BoxPrimary and BoxButton buttons, the main one first.</summary>
    public object? Buttons
    {
        get => GetValue(ButtonsProperty);
        set => SetValue(ButtonsProperty, value);
    }

    /// <summary>A button at the bottom left that changes what the box shows, apart from those that end it.</summary>
    public object? LeftButton
    {
        get => GetValue(LeftButtonProperty);
        set => SetValue(LeftButtonProperty, value);
    }

    /// <summary>Puts the box over the window it belongs to, with the same icon.</summary>
    protected void Over(Window? owner)
    {
        if (owner is not null && owner.IsVisible)
        {
            Owner = owner;
            Icon = owner.Icon;
            if (owner is BoxWindow { BoxesBelow: true } box)
            {
                GoBelow(box);
            }
        }
    }

    /// <summary>
    /// Boxes over this one open below it instead of on top, so what they ask about stays in sight, and
    /// this one is dimmed meanwhile.
    /// </summary>
    protected bool BoxesBelow { get; set; }

    private void GoBelow(BoxWindow box)
    {
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = box.Left;
        Top = box.Top + box.ActualHeight;
        Loaded += (_, _) =>
        {
            // too little room below: as low as the screen allows
            Rect screen = ScreenArea.Of(this);
            Top = Math.Max(screen.Top, Math.Min(Top, screen.Bottom - ActualHeight));
            box.Dim(true);
        };
        Closed += (_, _) => box.Dim(false);
    }

    private void Dim(bool on)
    {
        if (VisualTreeHelper.GetChildrenCount(this) > 0 && VisualTreeHelper.GetChild(this, 0) is Decorator { Child: UIElement shown })
        {
            shown.Opacity = on ? 0.5 : 1;
        }
    }

    /// <summary>Closes the box after one of its buttons was pressed.</summary>
    protected void Answered()
    {
        DoubleClickGuard.ButtonPressed();
        Close();
    }
}
