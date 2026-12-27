using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Wintainium.Core.Data;

namespace Wintainium.App.Ui;

/// <summary>The user's own tags for one app: a click on a tag in use picks it, a new one is typed (X-40).</summary>
public partial class TagPicker : UserControl
{
    private readonly List<string> offered = [];

    public TagPicker()
    {
        InitializeComponent();
    }

    /// <summary>The picked tags changed.</summary>
    public event EventHandler? Changed;

    /// <summary>The picked tags, with one that was typed but not added yet.</summary>
    public IReadOnlyList<string> Chosen => AppTags.Clean([.. Picked, .. AppTags.Typed(NewBox.Text, offered)]);

    private IEnumerable<string> Picked => Choices.Children.OfType<ToggleButton>().Where(b => b.IsChecked == true).Select(b => ((AppTag)b.DataContext).Text);

    /// <summary>Shows the tags to choose from. The app's own come first, in their order.</summary>
    public void Offer(IEnumerable<string> known, IEnumerable<string> picked)
    {
        Choices.Children.Clear();
        offered.Clear();
        string[] on = [.. picked];
        foreach (string t in AppTags.Clean([.. on, .. known]))
        {
            Show(t, on.Contains(t));
        }
    }

    /// <summary>Puts the source tag first. It is always on, and a click does nothing: Wintainium sets it.</summary>
    public void ShowSource(AppTag source)
    {
        if (Choices.Children.OfType<Label>().FirstOrDefault() is Label old)
        {
            Choices.Children.Remove(old);
        }

        var l = new Label
        {
            Style = (Style)FindResource("TagLocked"),
            DataContext = source,
            Content = source.Text,
            ToolTip = "Set by Wintainium: it's where the app's updates come from. Right-click to change its color",
        };
        TagColorMenu.Add(l, source);
        Choices.Children.Insert(0, l);
    }

    private void Show(string tag, bool on)
    {
        offered.Add(tag);
        var b = new ToggleButton { Style = (Style)FindResource("TagToggle"), DataContext = AppTag.Own(tag), Content = tag, IsChecked = on };
        TagColorMenu.Add(b, (AppTag)b.DataContext);
        b.ToolTip = "Right-click to change its color";
        b.Checked += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
        b.Unchecked += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
        Choices.Children.Add(b);
    }

    private void AddTyped()
    {
        IReadOnlyList<string> typed = AppTags.Typed(NewBox.Text, offered);
        NewBox.Clear();
        foreach (string t in typed)
        {
            if (Choices.Children.OfType<ToggleButton>().FirstOrDefault(b => ((AppTag)b.DataContext).Text == t) is ToggleButton known)
            {
                known.IsChecked = true;
            }
            else
            {
                Show(t, on: true);
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
        NewBox.Focus();
    }

    private void Add_Click(object sender, RoutedEventArgs e) => AddTyped();

    private void NewBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        // like MaxLength, but for each name when several are typed or pasted
        string fits = AppTags.Limit(NewBox.Text);
        if (fits != NewBox.Text)
        {
            int caret = NewBox.CaretIndex;
            NewBox.Text = fits; // comes back here
            NewBox.CaretIndex = Math.Min(caret, fits.Length);
            return;
        }

        Hint.Visibility = NewBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        AddButton.IsEnabled = !string.IsNullOrWhiteSpace(NewBox.Text);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Enter adds the typed tag. With nothing typed it presses the window's main button, as anywhere else.</summary>
    private void NewBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !string.IsNullOrWhiteSpace(NewBox.Text))
        {
            e.Handled = true;
            if (!e.IsRepeat)
            {
                AddTyped();
            }
        }
    }
}
