using System;
using System.Windows;
using System.Windows.Input;

namespace ZipKeeper.Dialogs
{
    public partial class FeedbackDialog : Window
    {
        private readonly string _diagnostics;

        public FeedbackDialog(string diagnostics)
        {
            InitializeComponent();
            _diagnostics = diagnostics;
            Loaded += (_, _) => FeedbackBox.Focus();
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        }

        private void CopyButton_Click(object sender, RoutedEventArgs e)
        {
            var content = FeedbackBox.Text.Trim();
            if (content.Length == 0) content = "（未填写反馈描述）";
            var payload = content + "\n\n----- 系统信息 -----\n" + _diagnostics;
            try
            {
                Clipboard.SetText(payload);
                CopiedText.Visibility = Visibility.Visible;
            }
            catch (Exception ex)
            {
                MessageDialog.Warn(this, "反馈", "复制到剪贴板失败：" + ex.Message);
            }
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
