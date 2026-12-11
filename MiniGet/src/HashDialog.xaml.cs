using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using MiniGet.Core;

namespace MiniGet
{
    public partial class HashDialog : Window
    {
        private sealed class HashViewItem
        {
            public string Path { get; set; }
            public string Sha1 { get; set; }
            public string Md5 { get; set; }
        }

        private readonly List<HashViewItem> _items = new List<HashViewItem>();

        public HashDialog(IDownloadTask task)
        {
            InitializeComponent();

            DownloadHashes hashes = task.HashDetail;
            if (hashes == null)
            {
                SubtitleText.Text = task.Name;
                return;
            }

            SubtitleText.Text = task.Name + "  ·  " + Format.Bytes(hashes.TotalSize) + "  ·  " + task.ProtocolText;

            if (hashes.Files.Count > 1)
            {
                _items.Add(new HashViewItem
                {
                    Path = "全部文件（整体）",
                    Sha1 = hashes.Sha1,
                    Md5 = hashes.Md5
                });
                foreach (HashFileEntry file in hashes.Files)
                {
                    _items.Add(new HashViewItem
                    {
                        Path = file.RelativePath,
                        Sha1 = file.Sha1,
                        Md5 = file.Md5
                    });
                }
            }
            else if (hashes.Files.Count == 1)
            {
                _items.Add(new HashViewItem
                {
                    Path = hashes.Files[0].RelativePath,
                    Sha1 = hashes.Files[0].Sha1.Length > 0 ? hashes.Files[0].Sha1 : hashes.Sha1,
                    Md5 = hashes.Files[0].Md5.Length > 0 ? hashes.Files[0].Md5 : hashes.Md5
                });
            }
            else
            {
                _items.Add(new HashViewItem
                {
                    Path = "整体",
                    Sha1 = hashes.Sha1,
                    Md5 = hashes.Md5
                });
            }

            FileCombo.ItemsSource = _items;
            FileCombo.SelectedIndex = 0;

            if (hashes.HasEd2k)
            {
                Ed2kPanel.Visibility = Visibility.Visible;
                Md4Text.Text = hashes.Md4;
                bool match = hashes.Ed2kMatch == true;
                MatchText.Text = hashes.Ed2kMatch == null
                    ? "未与链接比对"
                    : match ? "与 eD2k 链接哈希一致" : "与 eD2k 链接哈希不一致";
                if (!match && hashes.Ed2kMatch != null)
                {
                    MatchIcon.Stroke = (System.Windows.Media.Brush)FindResource("RedBrush");
                    MatchText.Foreground = (System.Windows.Media.Brush)FindResource("RedBrush");
                }
            }
        }

        private void OnFileChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            HashViewItem item = FileCombo.SelectedItem as HashViewItem;
            if (item == null) return;
            Sha1Text.Text = item.Sha1;
            Md5Text.Text = item.Md5;
        }

        private void OnCopySha1Click(object sender, RoutedEventArgs e)
        {
            Copy(Sha1Text.Text, "SHA1 已复制。");
        }

        private void OnCopyMd5Click(object sender, RoutedEventArgs e)
        {
            Copy(Md5Text.Text, "MD5 已复制。");
        }

        private void Copy(string text, string message)
        {
            if (string.IsNullOrEmpty(text)) return;
            try
            {
                Clipboard.SetText(text);
                MessageToast(message);
            }
            catch
            {
            }
        }

        private void MessageToast(string message)
        {
            // 轻量提示：直接改按钮不可行，这里用标题栏副标题短暂显示。
            string old = SubtitleText.Text;
            SubtitleText.Text = message;
            System.Windows.Threading.DispatcherTimer timer = new System.Windows.Threading.DispatcherTimer();
            timer.Interval = TimeSpan.FromSeconds(1.6);
            timer.Tick += (sender, args) =>
            {
                timer.Stop();
                SubtitleText.Text = old;
            };
            timer.Start();
        }

        private void OnHeaderDrag(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed)
            {
                try
                {
                    DragMove();
                }
                catch
                {
                }
            }
        }

        private void OnCloseClick(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
