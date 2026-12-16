using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ZipKeeper.Dialogs
{
    public enum ToolboxAction
    {
        None,
        NewArchive,
        BatchExtract,
        TestArchive,
        ImageCompress,
        VideoCompress,
        PdfCompress,
    }

    public partial class ToolboxDialog : Window
    {
        public ToolboxAction SelectedAction { get; private set; } = ToolboxAction.None;

        public ToolboxDialog()
        {
            InitializeComponent();
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        }

        private void Card_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is string tag && System.Enum.TryParse<ToolboxAction>(tag, out var action))
            {
                SelectedAction = action;
                DialogResult = true;
                Close();
            }
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
