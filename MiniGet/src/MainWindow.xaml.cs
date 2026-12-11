using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MiniGet.Core;
using MiniGet.Core.Ed2k;
using Microsoft.Win32;
using WinForms = System.Windows.Forms;

namespace MiniGet
{
    public partial class MainWindow : Window
    {
        private readonly DownloadService _service;
        private readonly DispatcherTimer _timer;
        private readonly DispatcherTimer _toastTimer;
        private readonly string[] _initialArgs;
        private bool _busy;
        private bool _closing;
        private Action _toastAction;

        public MainWindow(string[] initialArgs)
        {
            InitializeComponent();
            _initialArgs = initialArgs ?? new string[0];
            _service = new DownloadService();
            TaskItems.ItemsSource = _service.Tasks;

            _timer = new DispatcherTimer();
            _timer.Interval = TimeSpan.FromMilliseconds(500);
            _timer.Tick += OnTimerTick;

            _toastTimer = new DispatcherTimer();
            _toastTimer.Interval = TimeSpan.FromSeconds(3.6);
            _toastTimer.Tick += (sender, args) =>
            {
                _toastTimer.Stop();
                Toast.Visibility = Visibility.Collapsed;
            };

            Loaded += OnLoaded;
        }

        private async void OnLoaded(object sender, RoutedEventArgs e)
        {
            UpdateSavePath();
            UpdateChips();
            UpdateEmptyState();

            _service.Tasks.CollectionChanged += OnTasksChanged;
            _service.Torrents.StatusChanged += OnEngineChanged;
            _service.Ed2k.StatusChanged += OnEngineChanged;
            _timer.Start();

            try
            {
                await _service.InitializeAsync();
            }
            catch (Exception ex)
            {
                Log.Error("初始化下载服务失败", ex);
                ShowToast("引擎初始化失败：" + ex.Message);
            }
            UpdateChips();
            await AddInitialArgsAsync();
        }

        private async Task AddInitialArgsAsync()
        {
            if (_initialArgs == null || _initialArgs.Length == 0) return;
            foreach (string arg in _initialArgs)
            {
                if (string.IsNullOrEmpty(arg)) continue;
                try
                {
                    if (File.Exists(arg) && arg.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase))
                    {
                        string error = await _service.AddTorrentFileAsync(arg);
                        if (!string.IsNullOrEmpty(error)) ShowToast(error);
                    }
                    else if (arg.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase) || Ed2kLink.IsEd2k(arg))
                    {
                        await AddTextAsync(arg);
                    }
                }
                catch (Exception ex)
                {
                    Log.Error("处理启动参数失败", ex);
                }
            }
        }

        private void OnTasksChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            UpdateEmptyState();
        }

        private void UpdateEmptyState()
        {
            bool empty = _service.Tasks.Count == 0;
            EmptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            TaskCountText.Text = _service.Tasks.Count + " 个任务";
        }

        private void OnEngineChanged()
        {
            Dispatcher.BeginInvoke(new Action(UpdateChips));
        }

        private void UpdateChips()
        {
            Brush green = (Brush)FindResource("GreenBrush");
            Brush amber = (Brush)FindResource("AmberBrush");
            Brush red = (Brush)FindResource("RedBrush");

            if (_service.Torrents.Ready)
            {
                BtDot.Fill = green;
                BtChipText.Text = "BT 就绪";
            }
            else if (_service.Torrents.Status == "BT 不可用")
            {
                BtDot.Fill = red;
                BtChipText.Text = "BT 不可用";
            }
            else
            {
                BtDot.Fill = amber;
                BtChipText.Text = "BT 启动中";
            }

            if (_service.Ed2k.Ready)
            {
                Ed2kDot.Fill = green;
                Ed2kChipText.Text = "eD2k 就绪";
            }
            else if (_service.Ed2k.Status == "eD2k 不可用")
            {
                Ed2kDot.Fill = red;
                Ed2kChipText.Text = "eD2k 不可用";
            }
            else
            {
                Ed2kDot.Fill = amber;
                Ed2kChipText.Text = "eD2k 启动中";
            }
        }

        private void OnTimerTick(object sender, EventArgs e)
        {
            DownSpeedText.Text = "↓ " + Format.Speed(_service.TotalDownloadSpeed);
            UpSpeedText.Text = "↑ " + Format.Speed(_service.TotalUploadSpeed);
            TaskCountText.Text = _service.Tasks.Count + " 个任务";
        }

        private void UpdateSavePath()
        {
            SavePathText.Text = Format.ShortPath(_service.SaveDir, 46);
            SavePathText.ToolTip = _service.SaveDir;
        }

        // ---------- 添加任务 ----------

        private async void OnAddClick(object sender, RoutedEventArgs e)
        {
            await AddTextAsync(LinkBox.Text);
        }

        private async void OnLinkKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                await AddTextAsync(LinkBox.Text);
            }
        }

        private async Task AddTextAsync(string text)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0)
            {
                ShowToast("先粘贴一个 magnet: 或 ed2k:// 链接。");
                return;
            }
            if (_busy) return;
            if (Ed2kLink.IsEd2k(text) && !_service.Ed2k.Ready)
            {
                ShowToast("正在准备 eD2k 引擎，首次启动可能需要几十秒…");
            }

            _busy = true;
            AddButton.IsEnabled = false;
            try
            {
                string error = await _service.AddAsync(text);
                if (!string.IsNullOrEmpty(error))
                {
                    ShowToast(error);
                }
                else
                {
                    LinkBox.Text = "";
                }
            }
            catch (Exception ex)
            {
                Log.Error("添加任务失败", ex);
                ShowToast("添加任务失败：" + ex.Message);
            }
            finally
            {
                _busy = false;
                AddButton.IsEnabled = true;
                UpdateChips();
            }
        }

        private async void OnOpenTorrentClick(object sender, RoutedEventArgs e)
        {
            OpenFileDialog dialog = new OpenFileDialog();
            dialog.Title = "选择种子文件";
            dialog.Filter = "种子文件 (*.torrent)|*.torrent|所有文件 (*.*)|*.*";
            dialog.Multiselect = true;
            if (dialog.ShowDialog(this) != true) return;

            foreach (string path in dialog.FileNames)
            {
                string error = await _service.AddTorrentFileAsync(path);
                if (!string.IsNullOrEmpty(error)) ShowToast(error);
            }
        }

        // ---------- 任务操作 ----------

        private async void OnPauseClick(object sender, RoutedEventArgs e)
        {
            IDownloadTask task = TaskOf(sender);
            if (task == null) return;
            try
            {
                await _service.TogglePauseAsync(task);
            }
            catch (Exception ex)
            {
                Log.Error("暂停/继续失败", ex);
                ShowToast("操作失败：" + ex.Message);
            }
        }

        private async void OnCancelClick(object sender, RoutedEventArgs e)
        {
            IDownloadTask task = TaskOf(sender);
            if (task == null) return;
            try
            {
                await _service.CancelAsync(task);
                ShowToast("任务已取消。");
            }
            catch (Exception ex)
            {
                Log.Error("取消任务失败", ex);
                ShowToast("取消失败：" + ex.Message);
            }
        }

        private void OnHashClick(object sender, RoutedEventArgs e)
        {
            IDownloadTask task = TaskOf(sender);
            if (task == null || task.HashDetail == null) return;
            HashDialog dialog = new HashDialog(task);
            dialog.Owner = this;
            dialog.ShowDialog();
        }

        private static IDownloadTask TaskOf(object sender)
        {
            FrameworkElement element = sender as FrameworkElement;
            if (element == null) return null;
            return element.DataContext as IDownloadTask;
        }

        // ---------- 保存目录 ----------

        private void OnChooseFolderClick(object sender, RoutedEventArgs e)
        {
            using (WinForms.FolderBrowserDialog dialog = new WinForms.FolderBrowserDialog())
            {
                dialog.Description = "选择下载保存目录";
                dialog.SelectedPath = _service.SaveDir;
                if (dialog.ShowDialog() != WinForms.DialogResult.OK) return;
                _service.SetSaveDir(dialog.SelectedPath);
                UpdateSavePath();
                if (_service.Ed2k.Ready)
                    ShowToast("保存目录已更改；eD2k 引擎将在下次启动时使用新目录。");
            }
        }

        // ---------- 拖放 ----------

        private void OnWindowDragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.Text))
            {
                e.Effects = DragDropEffects.Copy;
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
            e.Handled = true;
        }

        private async void OnWindowDrop(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files == null) return;
                foreach (string file in files)
                {
                    if (file.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase))
                    {
                        string error = await _service.AddTorrentFileAsync(file);
                        if (!string.IsNullOrEmpty(error)) ShowToast(error);
                    }
                }
                return;
            }
            if (e.Data.GetDataPresent(DataFormats.Text))
            {
                string text = e.Data.GetData(DataFormats.Text) as string;
                if (!string.IsNullOrEmpty(text)) await AddTextAsync(text);
            }
        }

        // ---------- 输入框占位 ----------

        private void OnLinkTextChanged(object sender, TextChangedEventArgs e)
        {
            LinkPlaceholder.Visibility = string.IsNullOrEmpty(LinkBox.Text)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        // ---------- 窗口控制 ----------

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

        private void OnMinimizeClick(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
        }

        private void OnAboutClick(object sender, RoutedEventArgs e)
        {
            try
            {
                AboutWindow.ShowFor(this);
            }
            catch (Exception ex)
            {
                Log.Error("打开关于窗口失败", ex);
            }
        }

        private void OnCloseClick(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void OnToastActionClick(object sender, RoutedEventArgs e)
        {
            Action action = _toastAction;
            _toastAction = null;
            Toast.Visibility = Visibility.Collapsed;
            if (action != null)
            {
                try
                {
                    action();
                }
                catch
                {
                }
            }
        }

        private void ShowToast(string text, string actionText = null, Action action = null)
        {
            ToastText.Text = text ?? "";
            _toastAction = action;
            if (!string.IsNullOrEmpty(actionText) && action != null)
            {
                ToastAction.Content = actionText;
                ToastAction.Visibility = Visibility.Visible;
            }
            else
            {
                ToastAction.Visibility = Visibility.Collapsed;
            }
            Toast.Visibility = Visibility.Visible;
            _toastTimer.Stop();
            _toastTimer.Start();
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (!_closing)
            {
                e.Cancel = true;
                _closing = true;
                _timer.Stop();
                _toastTimer.Stop();
                Toast.Visibility = Visibility.Collapsed;
                Task.Run(async () =>
                {
                    try
                    {
                        await _service.ShutdownAsync();
                    }
                    catch
                    {
                    }
                }).ContinueWith(t => Dispatcher.BeginInvoke(new Action(Close)));
                return;
            }
            base.OnClosing(e);
        }
    }
}
