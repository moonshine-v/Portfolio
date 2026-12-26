using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Lunar;

public partial class MainWindow
{
    private readonly TelegramMusicService _telegram = new();
    private readonly DispatcherTimer _telegramTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    private readonly DispatcherTimer _telegramPushTimer = new() { Interval = TimeSpan.FromMilliseconds(1500) };
    private TelegramMusicService.Catalog? _appliedTelegramCatalog;
    private readonly CancellationTokenSource _telegramCancel = new();
    private bool _telegramBusy, _telegramActive;
    private string _telegramTitle = "Music";
    private string _telegramStatus = "Not connected";
    private List<string> SourceQueue { get => _telegramActive ? _prefs.TelegramQueue : _prefs.Queue; set { if (_telegramActive) _prefs.TelegramQueue = value; else _prefs.Queue = value; } }
    private string SourceLastTrack { get => _telegramActive ? _prefs.TelegramLastTrack : _prefs.LastTrack; set { if (_telegramActive) _prefs.TelegramLastTrack = value; else _prefs.LastTrack = value; } }
    private string SourceLabel => _telegramActive ? "Telegram · " + _telegramTitle : _prefs.Folder;

    private async Task StartTelegramAsync()
    {
        _telegram.ChannelChanged += TelegramChannelChanged;
        _telegramPushTimer.Tick += async (_, _) =>
        {
            if (_closing || !_prefs.UseTelegram) { _telegramPushTimer.Stop(); return; }
            if (_telegramBusy || _loading) return; // keep the pending notification
            _telegramPushTimer.Stop();
            await SyncTelegramAsync(false, true);
        };
        _telegramTimer.Tick += async (_, _) => { if (_prefs.UseTelegram) await SyncTelegramAsync(false); };
        _telegramTimer.Start();
        if (_prefs.UseTelegram)
        {
            try { var catalog = TelegramMusicService.ReadCatalog(); if (catalog != null) await ApplyTelegramAsync(catalog); }
            catch (Exception ex) { _telegramStatus = "Cache unavailable: " + ex.GetType().Name; }
            if (!_telegramActive && Directory.Exists(_prefs.Folder)) await LoadFolderAsync(_prefs.Folder, false, true);
            await SyncTelegramAsync(false);
        }
        else if (Directory.Exists(_prefs.Folder)) await LoadFolderAsync(_prefs.Folder, false);
    }

    private void TelegramChannelChanged()
    {
        // WTelegram may raise updates off the WPF UI thread. Debounce grouped posts.
        if (Dispatcher.HasShutdownStarted) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            if (_closing || (!_prefs.UseTelegram && !_telegramBusy)) return;
            _telegramPushTimer.Stop();
            _telegramPushTimer.Start();
        }));
    }

    private void StopTelegramLive()
    {
        _telegramPushTimer.Stop();
        _telegram.ChannelChanged -= TelegramChannelChanged;
        if (!_telegramBusy) _telegram.Disconnect();
    }

    private async void TelegramMusic_Click(object sender, RoutedEventArgs e) => await SyncTelegramAsync(true);
    private async void LocalMusic_Click(object sender, RoutedEventArgs e)
    {
        if (_loading || _telegramBusy) return;
        if (!Directory.Exists(_prefs.Folder)) { OpenFolder_Click(sender, e); return; }
        _libraryWindow?.Close();
        await LoadFolderAsync(_prefs.Folder, false);
    }
    private void TelegramStatus_Click(object sender, RoutedEventArgs e) => MessageBox.Show(_telegramStatus, "Lunar · Telegram");

    private async Task SyncTelegramAsync(bool interactive, bool force = false)
    {
        if (_telegramBusy || _closing || _loading) return;
        _telegramBusy = true;
        using var runCancel = CancellationTokenSource.CreateLinkedTokenSource(_telegramCancel.Token);
        Window? progressWindow = null;
        TextBlock? progressLabel = null;
        try
        {
            var config = TelegramMusicService.ReadCredentials();
            if (config == null)
            {
                if (!interactive) return;
                string? id = AskTelegram("Telegram API ID", false);
                if (id == null) return;
                if (!int.TryParse(id, out int apiId) || apiId <= 0) throw new InvalidOperationException("Invalid API ID.");
                string? hash = AskTelegram("Telegram API hash", true);
                if (hash == null) return;
                if (hash.Length != 32 || !hash.All(Uri.IsHexDigit)) throw new InvalidOperationException("API hash must contain 32 hexadecimal characters.");
                string? phone = AskTelegram("Your phone number (+country code)", false);
                if (phone == null) return;
                if (!phone.StartsWith('+') || !phone.Skip(1).All(char.IsDigit) || phone.Length < 8) throw new InvalidOperationException("Enter a phone number with country code.");
                config = new TelegramMusicService.Credentials(apiId, hash, phone);
            }
            if (interactive)
            {
                progressLabel = new TextBlock { Text = "Connecting…", FontSize = 14, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,12,0,12) };
                var progressPanel = new StackPanel { Margin = new Thickness(22) };
                progressPanel.Children.Add(new TextBlock { Text = "Sync Telegram", FontSize = 21, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White });
                progressPanel.Children.Add(progressLabel);
                progressPanel.Children.Add(new ProgressBar { IsIndeterminate = true, Height = 3, Foreground = new SolidColorBrush(Color.FromRgb(188,208,174)), Background = new SolidColorBrush(Color.FromRgb(55,60,55)) });
                var cancelSync = new Button { Content = "Cancel", Margin = new Thickness(0,15,0,0), Padding = new Thickness(12,6,12,6), HorizontalAlignment = HorizontalAlignment.Right, Background = new SolidColorBrush(Color.FromRgb(48,53,48)), Foreground = Brushes.White };
                progressPanel.Children.Add(cancelSync);
                progressWindow = new Window { Title = "Lunar · Telegram sync", Width = 440, SizeToContent = SizeToContent.Height, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterScreen, Background = new SolidColorBrush(Color.FromRgb(24,27,24)), Content = new Border { BorderBrush = new SolidColorBrush(Color.FromRgb(67,75,64)), BorderThickness = new Thickness(1), Child = progressPanel } };
                cancelSync.Click += (_, _) => runCancel.Cancel();
                progressWindow.Closing += (_, _) => runCancel.Cancel();
                progressWindow.Show();
            }
            var progress = new Progress<string>(text => { _telegramStatus = text; if (progressLabel != null) progressLabel.Text = text; if (_telegramActive) _libraryWindow?.SetSyncStatus(text); });
            var catalog = await _telegram.SyncAsync(config, interactive, AskTelegram, PickTelegramChannel, progress, runCancel.Token, interactive || force);
            if (_closing) return;
            if (interactive || _prefs.UseTelegram)
            {
                if (!_telegramActive || !ReferenceEquals(_appliedTelegramCatalog, catalog))
                {
                    await ApplyTelegramAsync(catalog);
                    _appliedTelegramCatalog = catalog;
                }
                _prefs.UseTelegram = true;
                SaveSettings();
            }
            _telegramStatus = $"{catalog.ChannelTitle} · {catalog.Tracks.Count} tracks · Live · Last check {DateTime.Now:HH:mm:ss}";
            if (interactive) { progressWindow?.Close(); progressWindow = null; MessageBox.Show(_telegramStatus, "Lunar · Telegram"); }
        }
        catch (OperationCanceledException) { _telegramStatus = "Sync cancelled"; }
        catch (Exception ex)
        {
            // Do not surface raw login parameters or session contents.
            _telegramStatus = "Sync failed: " + ex.GetType().Name + (ex is InvalidOperationException || ex is IOException || ex.GetType().Name == "RpcException" ? " · " + ex.Message : "");
            if (interactive && !_closing) MessageBox.Show(_telegramStatus, "Lunar · Telegram", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            progressWindow?.Close(); _telegramBusy = false;
            if (_closing || !_prefs.UseTelegram) _telegram.Disconnect();
            if (!_closing) _libraryWindow?.SetSyncStatus(_telegramActive ? _telegramStatus : "Local files");
        }
    }

    private async Task ApplyTelegramAsync(TelegramMusicService.Catalog catalog)
    {
        var list = await Task.Run(() => catalog.Tracks.OrderByDescending(e => e.MessageId)
            .Select(e => (Entry: e, Path: TelegramMusicService.TrackPath(catalog.ChannelId, e)))
            .Where(e => File.Exists(e.Path)).Select(e => MusicTrack.ReadTelegram(e.Path, e.Entry)).ToList());
        if (_closing) return;
        if (list.Count == 0) throw new InvalidOperationException("The Telegram cache contains no playable files.");
        // Local diagnostic: no credentials, session data or phone number.
        try
        {
            var ordered = catalog.Tracks.OrderByDescending(e => e.MessageId)
                .Where(e => File.Exists(TelegramMusicService.TrackPath(catalog.ChannelId, e))).ToList();
            File.WriteAllLines(Path.Combine(TelegramMusicService.Root, "order-check.log"),
                new[] { "Lunar 0.11.1 | newest first | " + ordered.Count + " tracks" }
                .Concat(ordered.Take(5).Select(e => $"{e.MessageId} | {e.Title}")));
        }
        catch (Exception) { /* Diagnostics must not interrupt playback. */ }
        var oldPath = _index >= 0 && _index < _tracks.Count ? _tracks[_index] : null;
        bool sameSource = _telegramActive;
        var newPaths = list.Select(t => t.FilePath).ToList();
        if (sameSource && newPaths.SequenceEqual(_tracks, StringComparer.OrdinalIgnoreCase)) return;
        // Keep a playing item alive if it has been removed from the channel;
        // the new catalog is applied on the next launch or manual source switch.
        if (sameSource && _player.Source != null && oldPath != null && !newPaths.Contains(oldPath, StringComparer.OrdinalIgnoreCase))
        { _telegramStatus = "Channel changed · new order will apply after restart"; return; }
        bool preserve = sameSource && oldPath != null && newPaths.Contains(oldPath, StringComparer.OrdinalIgnoreCase);
        if (!preserve)
        {
            CaptureResume(); EndListening(); _player.Close(); _timer.Stop(); _ready = _playing = _failed = false;
            _activePlaylist = null; _playlistCursor = null;
        }
        _telegramActive = true; _telegramTitle = catalog.ChannelTitle;
        _prefs.UseTelegram = true;
        var oldObjects = _library.ToDictionary(t => t.FilePath, StringComparer.OrdinalIgnoreCase);
        // Reuse existing objects on refresh so queue and selection references stay valid.
        var favorites = new HashSet<string>(_prefs.Favorites ?? new(), StringComparer.OrdinalIgnoreCase);
        if (sameSource) list = list.Select(t => oldObjects.TryGetValue(t.FilePath, out var old) ? old : t).ToList();
        _library.Clear(); _library.AddRange(list); _tracks = newPaths;
        for (int i = 0; i < _library.Count; i++) { _library[i].Index = i; _library[i].IsFavorite = favorites.Contains(_library[i].FilePath); _library[i].IsCurrent = false; }
        var queued = SourceQueue ?? new List<string>();
        _queue.Clear(); var byPath = _library.ToDictionary(t => t.FilePath, StringComparer.OrdinalIgnoreCase);
        foreach (var path in queued) if (byPath.TryGetValue(path, out var track)) _queue.Add(track);
        SourceQueue = _queue.Select(t => t.FilePath).ToList();
        _highlightedIndex = -1;
        _index = Math.Max(0, _tracks.FindIndex(path => string.Equals(path, preserve ? oldPath : SourceLastTrack, StringComparison.OrdinalIgnoreCase)));
        if (!preserve) { ResetProgress(); PrepareResume(); }
        UpdateTrackLabel(); UpdatePlayIcon();
        _libraryWindow?.RefreshSource(SourceLabel);
        SaveSettings();
        if (!preserve) RestorePausedTrack();
    }

    private string? AskTelegram(string title, bool secret)
    {
        if (_closing) return null;
        var panel = new StackPanel { Margin = new Thickness(22) };
        panel.Children.Add(new TextBlock { Text = title, Foreground = Brushes.White, FontSize = 18, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,0,0,12) });
        var text = new TextBox { FontSize = 15, Padding = new Thickness(8) };
        var password = new PasswordBox { FontSize = 15, Padding = new Thickness(8) };
        Control input = secret ? password : text;
        panel.Children.Add(input);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0,12,0,0) };
        var ok = new Button { Content = "Continue", IsDefault = true, Padding = new Thickness(14,7,14,7), Margin = new Thickness(0,0,8,0) };
        var cancel = new Button { Content = "Cancel", IsCancel = true, Padding = new Thickness(14,7,14,7) }; buttons.Children.Add(ok); buttons.Children.Add(cancel); panel.Children.Add(buttons);
        var dialog = new Window { Title = "Lunar · Telegram sign-in", Width = 420, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterScreen, ResizeMode = ResizeMode.NoResize, Background = new SolidColorBrush(Color.FromRgb(24,24,24)), Content = panel };
        ok.Click += (_, _) => { if ((secret ? password.Password : text.Text).Length > 0) dialog.DialogResult = true; };
        dialog.Loaded += (_, _) => input.Focus();
        var result = dialog.ShowDialog() == true ? (secret ? password.Password : text.Text.Trim()) : null;
        password.Clear(); return result;
    }

    private long? PickTelegramChannel(IReadOnlyList<TelegramMusicService.ChannelChoice> choices)
    {
        if (choices.Count == 0) throw new InvalidOperationException("No channels found for this account.");
        var panel = new StackPanel { Margin = new Thickness(22) };
        panel.Children.Add(new TextBlock { Text = "Choose your music channel", Foreground = Brushes.White, FontSize = 19, Margin = new Thickness(0,0,0,12) });
        var combo = new ComboBox { ItemsSource = choices, DisplayMemberPath = "Title", Padding = new Thickness(8), SelectedItem = choices.FirstOrDefault(c => c.Title == "Music") ?? choices[0] };
        panel.Children.Add(combo);
        var ok = new Button { Content = "Connect channel", IsDefault = true, Padding = new Thickness(8), Margin = new Thickness(0,12,0,0) }; panel.Children.Add(ok);
        var dialog = new Window { Title = "Lunar · Telegram", Width = 430, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterScreen, ResizeMode = ResizeMode.NoResize, Background = new SolidColorBrush(Color.FromRgb(24,24,24)), Content = panel };
        ok.Click += (_, _) => dialog.DialogResult = true;
        return dialog.ShowDialog() == true ? (combo.SelectedItem as TelegramMusicService.ChannelChoice)?.Id : null;
    }
}
