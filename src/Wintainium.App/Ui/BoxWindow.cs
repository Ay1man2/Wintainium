using System.Windows;

namespace Wintainium.App.Ui;

/// <summary>
/// The base of every question box: the same size, frame and button bar (Boxes.xaml), centred on its
/// owner. It holds a context text, the question, an optional body (<see cref="System.Windows.Controls.ContentControl.Content"/>)
/// and the buttons. Set VerticalContentAlignment to Center for a short question without a list.
/// </summary>
public class BoxWindow : Window
{
    public static readonly DependencyProperty ContextProperty =
        DependencyProperty.Register(nameof(Context), typeof(string), typeof(BoxWindow), new PropertyMetadata(""));

    public static readonly DependencyProperty QuestionProperty =
        DependencyProperty.Register(nameof(Question), typeof(string), typeof(BoxWindow), new PropertyMetadata(""));

    public static readonly DependencyProperty ButtonsProperty =
        DependencyProperty.Register(nameof(Buttons), typeof(object), typeof(BoxWindow));

    public static readonly DependencyProperty ShowMarkProperty =
        DependencyProperty.Register(nameof(ShowMark), typeof(bool), typeof(BoxWindow), new PropertyMetadata(false));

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

    /// <summary>The log lines above the question; "" hides them.</summary>
    public string Context
    {
        get => (string)GetValue(ContextProperty);
        set => SetValue(ContextProperty, value);
    }

    public string Question
    {
        get => (string)GetValue(QuestionProperty);
        set => SetValue(QuestionProperty, value);
    }

    /// <summary>Shows a question mark beside the text, for a question that only has buttons.</summary>
    public bool ShowMark
    {
        get => (bool)GetValue(ShowMarkProperty);
        set => SetValue(ShowMarkProperty, value);
    }

    /// <summary>The button bar's content, usually a StackPanel of BoxPrimary and BoxButton buttons, the main one first.</summary>
    public object? Buttons
    {
        get => GetValue(ButtonsProperty);
        set => SetValue(ButtonsProperty, value);
    }

    /// <summary>Puts the box over the window it belongs to, with the same icon.</summary>
    protected void Over(Window? owner)
    {
        if (owner is not null && owner.IsVisible)
        {
            Owner = owner;
            Icon = owner.Icon;
        }
    }

    /// <summary>Closes the box after one of its buttons was pressed.</summary>
    protected void Answered()
    {
        DoubleClickGuard.ButtonPressed();
        Close();
    }
}
