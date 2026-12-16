using System.Windows;
using System.Windows.Input;

namespace ZipKeeper.Dialogs
{
    public partial class InputDialog : Window
    {
        private bool _isPassword;
        private bool _required;
        public string Value { get; private set; } = "";

        public InputDialog()
        {
            InitializeComponent();
            Loaded += (_, _) =>
            {
                if (_isPassword) PasswordBox.Focus(); else { ValueBox.Focus(); ValueBox.SelectAll(); }
            };
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        }

        private void OkButton_Click(object sender, RoutedEventArgs e)
        {
            var value = _isPassword ? PasswordBox.Password : ValueBox.Text.Trim();
            if (_required && string.IsNullOrEmpty(value))
            {
                ErrorText.Text = "内容不能为空。";
                ErrorText.Visibility = Visibility.Visible;
                return;
            }
            Value = value;
            DialogResult = true;
            Close();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        /// <summary>Shows a single-line text or password prompt. Returns null when cancelled.</summary>
        public static string? Show(Window? owner, string title, string prompt, string initialValue = "", bool isPassword = false,
            string okText = "确定", bool required = true)
        {
            var dialog = new InputDialog
            {
                Title = title,
                Owner = owner != null && owner.IsLoaded ? owner : null,
                WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
                _isPassword = isPassword,
                _required = required,
            };
            dialog.TitleText.Text = title;
            dialog.PromptText.Text = prompt;
            var okButton = dialog.FindName("OkButton") as System.Windows.Controls.Button;
            if (okButton != null) okButton.Content = okText;
            if (isPassword)
            {
                dialog.PasswordBox.Visibility = Visibility.Visible;
                dialog.ValueBox.Visibility = Visibility.Collapsed;
                dialog.PasswordBox.Password = initialValue;
            }
            else
            {
                dialog.ValueBox.Text = initialValue;
            }
            return dialog.ShowDialog() == true ? dialog.Value : null;
        }
    }
}
