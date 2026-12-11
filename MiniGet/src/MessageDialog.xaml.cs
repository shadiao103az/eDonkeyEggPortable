using System.Windows;

namespace MiniGet
{
    public partial class MessageDialog : Window
    {
        private bool _result;

        public MessageDialog()
        {
            InitializeComponent();
        }

        public static void ShowInfo(Window owner, string title, string text)
        {
            MessageDialog dialog = new MessageDialog();
            dialog.TitleText.Text = title ?? "提示";
            dialog.BodyText.Text = text ?? "";
            dialog.YesButton.Content = "确定";
            if (owner != null && owner.IsVisible)
            {
                dialog.Owner = owner;
                dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }
            else
            {
                dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }
            dialog.ShowDialog();
        }

        public static bool Confirm(Window owner, string title, string text, string yesText, string noText, bool defaultNo)
        {
            MessageDialog dialog = new MessageDialog();
            dialog.TitleText.Text = title ?? "确认";
            dialog.BodyText.Text = text ?? "";
            dialog.YesButton.Content = string.IsNullOrEmpty(yesText) ? "是" : yesText;
            dialog.NoButton.Content = string.IsNullOrEmpty(noText) ? "否" : noText;
            dialog.NoButton.Visibility = Visibility.Visible;
            if (owner != null && owner.IsVisible)
            {
                dialog.Owner = owner;
                dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }
            else
            {
                dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }
            dialog.ShowDialog();
            return dialog._result;
        }

        private void OnYesClick(object sender, RoutedEventArgs e)
        {
            _result = true;
            Close();
        }

        private void OnNoClick(object sender, RoutedEventArgs e)
        {
            _result = false;
            Close();
        }
    }
}
