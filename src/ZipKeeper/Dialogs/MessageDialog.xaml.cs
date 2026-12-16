using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace ZipKeeper.Dialogs
{
    public enum MessageDialogKind
    {
        Info,
        Warning,
        Error,
        Question,
    }

    public partial class MessageDialog : Window
    {
        public bool Confirmed { get; private set; }

        public MessageDialog()
        {
            InitializeComponent();
            Loaded += (_, _) => PrimaryButton.Focus();
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        }

        private void PrimaryButton_Click(object sender, RoutedEventArgs e)
        {
            Confirmed = true;
            DialogResult = true;
            Close();
        }

        private void SecondaryButton_Click(object sender, RoutedEventArgs e)
        {
            Confirmed = false;
            DialogResult = false;
            Close();
        }

        private static MessageDialog Build(Window? owner, string title, string message, string? detail, string primaryText, string? secondaryText, MessageDialogKind kind, bool danger)
        {
            var dialog = new MessageDialog
            {
                Title = title,
                Owner = owner != null && owner.IsLoaded ? owner : null,
                WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            };
            dialog.TitleText.Text = title;
            dialog.MessageText.Text = message;
            if (!string.IsNullOrWhiteSpace(detail))
            {
                dialog.DetailBorder.Visibility = Visibility.Visible;
                dialog.DetailText.Text = detail;
            }
            dialog.PrimaryButton.Content = primaryText;
            if (danger) dialog.PrimaryButton.Style = (Style)dialog.FindResource("DangerButtonStyle");
            if (string.IsNullOrEmpty(secondaryText))
            {
                dialog.SecondaryButton.Visibility = Visibility.Collapsed;
            }
            else
            {
                dialog.SecondaryButton.Content = secondaryText;
            }

            switch (kind)
            {
                case MessageDialogKind.Warning:
                    dialog.KindBadge.Background = new SolidColorBrush(Color.FromRgb(0xF2, 0xA0, 0x2A));
                    dialog.KindGlyph.Text = "!";
                    break;
                case MessageDialogKind.Error:
                    dialog.KindBadge.Background = new SolidColorBrush(Color.FromRgb(0xE0, 0x4B, 0x3E));
                    dialog.KindGlyph.Text = "!";
                    break;
                case MessageDialogKind.Question:
                    dialog.KindBadge.Background = new SolidColorBrush(Color.FromRgb(0x1F, 0x7F, 0xE5));
                    dialog.KindGlyph.Text = "?";
                    break;
                default:
                    dialog.KindBadge.Background = new SolidColorBrush(Color.FromRgb(0x1F, 0x7F, 0xE5));
                    dialog.KindGlyph.Text = "i";
                    break;
            }
            return dialog;
        }

        public static void Info(Window? owner, string title, string message, string? detail = null)
        {
            var dialog = Build(owner, title, message, detail, "确定", null, MessageDialogKind.Info, false);
            dialog.ShowDialog();
        }

        public static void Warn(Window? owner, string title, string message, string? detail = null)
        {
            var dialog = Build(owner, title, message, detail, "确定", null, MessageDialogKind.Warning, false);
            dialog.ShowDialog();
        }

        public static void Error(Window? owner, string title, string message, string? detail = null)
        {
            var dialog = Build(owner, title, message, detail, "确定", null, MessageDialogKind.Error, false);
            dialog.ShowDialog();
        }

        public static bool Confirm(Window? owner, string title, string message, string confirmText = "确定", bool danger = false, string cancelText = "取消")
        {
            var dialog = Build(owner, title, message, null, confirmText, cancelText, MessageDialogKind.Question, danger);
            dialog.ShowDialog();
            return dialog.Confirmed;
        }
    }
}
