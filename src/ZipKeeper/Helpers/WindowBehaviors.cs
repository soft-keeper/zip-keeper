using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ZipKeeper.Helpers
{
    /// <summary>Attached behaviors for dialog windows.</summary>
    public static class WindowBehaviors
    {
        public static readonly DependencyProperty CloseOnEscapeProperty = DependencyProperty.RegisterAttached(
            "CloseOnEscape", typeof(bool), typeof(WindowBehaviors), new PropertyMetadata(false, OnCloseOnEscapeChanged));

        public static void SetCloseOnEscape(DependencyObject element, bool value) => element.SetValue(CloseOnEscapeProperty, value);

        public static bool GetCloseOnEscape(DependencyObject element) => (bool)element.GetValue(CloseOnEscapeProperty);

        private static void OnCloseOnEscapeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not Window window) return;
            window.PreviewKeyDown -= Window_PreviewKeyDown;
            if (e.NewValue is bool enabled && enabled)
            {
                window.PreviewKeyDown += Window_PreviewKeyDown;
            }
        }

        private static void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape || sender is not Window window) return;
            if (window.OwnedWindows.Count > 0) return;

            // Let an open ComboBox drop-down handle Escape itself.
            DependencyObject? current = Keyboard.FocusedElement as DependencyObject;
            while (current != null)
            {
                if (current is ComboBox combo && combo.IsDropDownOpen) return;
                DependencyObject? parent = null;
                if (current is Visual || current is System.Windows.Media.Media3D.Visual3D)
                    parent = VisualTreeHelper.GetParent(current);
                parent ??= LogicalTreeHelper.GetParent(current);
                current = parent;
            }

            e.Handled = true;
            window.Close();
        }
    }
}
