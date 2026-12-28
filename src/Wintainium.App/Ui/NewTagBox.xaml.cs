using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Wintainium.Core.Data;

namespace Wintainium.App.Ui;

/// <summary>Where a new tag is typed, or several with commas between them. "Add tag" or Enter adds it (X-40).</summary>
public partial class NewTagBox : UserControl
{
    public NewTagBox()
    {
        InitializeComponent();
    }

    /// <summary>"Add tag" or Enter was pressed with something typed.</summary>
    public event EventHandler? Added;

    public event EventHandler? TextChanged;

    public string Text => NewBox.Text;

    /// <summary>What the button says, where the window has an "Add tag" button of its own.</summary>
    public string ButtonText
    {
        get => (string)AddButton.Content;
        set => AddButton.Content = value;
    }

    /// <summary>Empties the box for the next tag.</summary>
    public void Clear()
    {
        NewBox.Clear();
        NewBox.Focus();
    }

    private void Add_Click(object sender, RoutedEventArgs e) => Added?.Invoke(this, EventArgs.Empty);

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
        TextChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Enter adds the typed tag. With nothing typed it presses the window's main button, as anywhere else.</summary>
    private void NewBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !string.IsNullOrWhiteSpace(NewBox.Text))
        {
            e.Handled = true;
            if (!e.IsRepeat)
            {
                Added?.Invoke(this, EventArgs.Empty);
            }
        }
    }
}
