using System;
using System.Reflection;
using System.Windows;
using System.Windows.Input;

namespace MiniGet
{
    /// <summary>“关于”窗口：软件名、版本号、说明与制作署名。</summary>
    public partial class AboutWindow : Window
    {
        public AboutWindow()
        {
            InitializeComponent();
            VersionText.Text = "版本 " + AppVersion();
            AuthorText.Text = "本软件由B站UP主 沙雕幺零三（UID:1014355041）和BSOD-Winme(UID:1175873768)使用DeepSeek Harness制作";
            RuntimeText.Text = "Windows " + Environment.OSVersion.Version + " · .NET " + Environment.Version + " · 单文件便携版";
        }

        private static string AppVersion()
        {
            try
            {
                Version version = Assembly.GetExecutingAssembly().GetName().Version;
                if (version != null) return version.Major + "." + version.Minor + "." + version.Build;
            }
            catch
            {
            }
            return "2.9.0";
        }

        public static void ShowFor(Window owner)
        {
            AboutWindow dialog = new AboutWindow();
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

        private void OnHeaderDrag(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        }

        private void OnCloseClick(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
