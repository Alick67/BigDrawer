using System.Windows;
using System.Windows.Input;

using BigDrawer.Services;

namespace BigDrawer.Views;

public partial class TextPromptWindow : Window
{
    private TextPromptWindow(string title, string hint, string initial)
    {
        InitializeComponent();
        WindowChromeHelper.Attach(this, RootCard, cornerRadius: 12, resizable: false);

        TitleText.Text = title;
        HintText.Text = hint;
        HintText.Visibility = string.IsNullOrWhiteSpace(hint) ? Visibility.Collapsed : Visibility.Visible;
        InputBox.Text = initial;

        Loaded += (_, _) =>
        {
            InputBox.Focus();
            InputBox.SelectAll();
        };
    }

    public string Value => InputBox.Text.Trim();

    /// <summary>弹出输入框，取消时返回 null。</summary>
    public static string? Prompt(Window? owner, string title, string hint = "", string initial = "")
    {
        var window = new TextPromptWindow(title, hint, initial);
        if (owner != null && owner.IsVisible)
        {
            window.Owner = owner;
        }
        else
        {
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        return window.ShowDialog() == true ? window.Value : null;
    }

    private void Root_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(InputBox.Text)) return;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void InputBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !string.IsNullOrWhiteSpace(InputBox.Text))
        {
            DialogResult = true;
        }
        else if (e.Key == Key.Escape)
        {
            DialogResult = false;
        }
    }
}
