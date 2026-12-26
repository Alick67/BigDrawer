using System.Windows;
using System.Windows.Input;

using BigDrawer.Services;

namespace BigDrawer.Views;

/// <summary>跟随主题的对话框，替换掉系统 MessageBox。</summary>
public partial class MessageDialog : Window
{
    private MessageDialog()
    {
        InitializeComponent();
        WindowChromeHelper.Attach(this, RootCard, cornerRadius: 12, resizable: false);
    }

    /// <summary>确认框：返回 true 表示点了确定。</summary>
    public static bool Confirm(
        Window? owner,
        string title,
        string message,
        string okText = "确定",
        string cancelText = "取消",
        bool danger = false)
    {
        var dialog = Create(owner, title, message, okText, danger);
        dialog.CancelButton.Content = cancelText;
        dialog.CancelButton.Visibility = Visibility.Visible;

        return dialog.ShowDialog() == true;
    }

    /// <summary>提示框：只有一个按钮。</summary>
    public static void Info(Window? owner, string title, string message, string okText = "知道了")
    {
        var dialog = Create(owner, title, message, okText, danger: false);
        dialog.CancelButton.Visibility = Visibility.Collapsed;

        dialog.ShowDialog();
    }

    internal static MessageDialog Create(Window? owner, string title, string message, string okText, bool danger)
    {
        var dialog = new MessageDialog();

        dialog.TitleText.Text = title;
        dialog.MessageText.Text = message;
        dialog.OkButton.Content = okText;

        if (danger)
        {
            dialog.OkButton.Style = (Style)dialog.FindResource("DangerButton");
        }

        var host = owner ?? Application.Current?.MainWindow;
        if (host != null && host.IsVisible && !ReferenceEquals(host, dialog))
        {
            dialog.Owner = host;
        }
        else
        {
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        dialog.Loaded += (_, _) => dialog.OkButton.Focus();
        return dialog;
    }

    private void Ok_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            DialogResult = false;
        }
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }
}
