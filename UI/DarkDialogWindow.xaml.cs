using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using BootToOS.Localization;

namespace BootToOS.UI
{
    public partial class DarkDialogWindow : Window
    {
        public bool IsConfirmed { get; private set; }

        private DarkDialogWindow(string title, string message, bool isYesNo, bool isDangerOrWarning)
        {
            InitializeComponent();
            FlowDirection = LocalizationManager.FlowDirection;
            PreviewKeyDown += (_, e) => ScreenCaptureHelper.HandlePrintScreenKey(this, e);

            Title = title;
            TitleText.Text = title;
            BodyText.Text = message;

            if (isDangerOrWarning)
                PrimaryButton.Background = (Brush)FindResource("DangerBrush");

            if (isYesNo)
            {
                PrimaryButton.Content = LocalizationManager.T("DialogYes");
                SecondaryButton.Content = LocalizationManager.T("DialogNo");
            }
            else
            {
                PrimaryButton.Content = LocalizationManager.T("DialogOk");
                SecondaryButton.Visibility = Visibility.Collapsed;
            }
        }

        public static bool Confirm(Window? owner, string title, string message, bool isDangerOrWarning = false)
        {
            var dlg = new DarkDialogWindow(title, message, isYesNo: true, isDangerOrWarning)
            {
                Owner = owner
            };
            dlg.ShowDialog();
            return dlg.IsConfirmed;
        }

        public static void Info(Window? owner, string title, string message, bool isError = false)
        {
            var dlg = new DarkDialogWindow(title, message, isYesNo: false, isError)
            {
                Owner = owner
            };
            dlg.ShowDialog();
        }

        private void PrimaryButton_Click(object sender, RoutedEventArgs e)
        {
            IsConfirmed = true;
            DialogResult = true;
            Close();
        }

        private void SecondaryButton_Click(object sender, RoutedEventArgs e)
        {
            IsConfirmed = false;
            DialogResult = false;
            Close();
        }

        private void TitleBar_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left)
                DragMove();
        }
    }
}
