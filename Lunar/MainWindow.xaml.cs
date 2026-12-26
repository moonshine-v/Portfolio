using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Lunar;

public partial class MainWindow : Window
{
    private readonly MediaPlayer _player = new();
    private readonly ListeningHistory _history = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private static readonly HashSet<string> Formats = new(StringComparer.OrdinalIgnoreCase)
        { ".mp3", ".wav", ".m4a", ".aac", ".wma", ".flac" };
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lunar", "settings.json");
    private List<string> _tracks = new();
    private List<MusicTrack> _library = new();
    private readonly ObservableCollection<MusicTrack> _queue = new();
    private LibraryWindow? _libraryWindow;
    private MusicPlaylist? _activePlaylist;
    private string? _playlistCursor;
    private int _coverRequest;
    private int _highlightedIndex = -1;
    private int _index = -1;
    private bool _playing, _ready, _updating, _loading, _failed, _closing;
    private Preferences _prefs = new();
    private readonly DispatcherTimer _desktopTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private HwndSource? _desktopSource;
    private bool _desktopReady, _placingDesktop, _allowPositionChange, _dialogOpen;
    private IntPtr _widgetHandle;
    private HwndSource? _desktopProbe;
    private IntPtr _foregroundHook;
    private WinEventProc? _foregroundCallback;
    private bool _desktopForeground;
    private string _lastDesktopState = "";
    private bool _dragging;

    public sealed class Preferences
    {
        public string Folder { get; set; } = "";
        public bool UseTelegram { get; set; }
        public bool MediaKeys { get; set; } = true;
        public bool SystemMedia { get; set; } = true;
        public string LibraryTheme { get; set; } = "Sage";
        public bool HideDuplicates { get; set; }
        public List<string> HiddenDuplicatePaths { get; set; } = new();
        public bool ResumePosition { get; set; } = true;
        public string LocalResumePath { get; set; } = "";
        public string TelegramResumePath { get; set; } = "";
        public double LocalResumeSeconds { get; set; }
        public double TelegramResumeSeconds { get; set; }
        public List<string> TelegramQueue { get; set; } = new();
        public string TelegramLastTrack { get; set; } = "";
        public string LastTrack { get; set; } = "";
        public List<string> Favorites { get; set; } = new();
        public List<string> Queue { get; set; } = new();
        public List<MusicPlaylist> Playlists { get; set; } = new();
        public string Background { get; set; } = "#181818";
        public string Ink { get; set; } = "#FFFFFF";
        public int Opacity { get; set; } = 0;
        public double Volume { get; set; } = 0.5;
        public bool ShowSpectrum { get; set; } = true;
        public bool Shuffle { get; set; }
        public bool Repeat { get; set; }
        public bool LockPosition { get; set; } = true;
        public double? WidgetLeft { get; set; }
        public double? WidgetTop { get; set; }
    }

    public MainWindow()
    {
        InitializeComponent();
        ReadSettings();
        InitializeFinishFeatures();
        RestorePosition();
        UpdatePositionLock();
        ApplyAppearance();
        UpdateModes();
        InitializeSpectrum();
        _player.Volume = Math.Clamp(_prefs.Volume, 0, 1);
        _player.MediaOpened += MediaOpened;
        _player.MediaEnded += MediaEnded;
        _player.MediaFailed += MediaFailed;
        _timer.Tick += TimerTick;
        _desktopTimer.Tick += (_, _) => KeepOnDesktop();
        Loaded += async (_, _) =>
        {
            _desktopReady = true;
            KeepOnDesktop();
            _desktopTimer.Start();
            await StartTelegramAsync();
        };
    }

    private async void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_loading || _telegramBusy) return;
        var dialog = new OpenFolderDialog { Title = "Select your music library" };
        if (Directory.Exists(_prefs.Folder)) dialog.InitialDirectory = _prefs.Folder;
        bool selected;
        _dialogOpen = true;
        try { selected = dialog.ShowDialog(this) == true; }
        finally { _dialogOpen = false; }
        if (selected)
        {
            _libraryWindow?.Close();
            await LoadFolderAsync(dialog.FolderName, true);
        }
        KeepOnDesktop();
    }

    private async Task LoadFolderAsync(string folder, bool autoplay, bool keepTelegramPreference = false)
    {
        if (_loading) return;
        _loading = true;
        string previousSubtitle = TrackArtist.Text;
        TrackArtist.Text = "Scanning library…";
        try
        {
            var library = await Task.Run(() => Directory.EnumerateFiles(folder, "*", new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System
            }).Where(p => Formats.Contains(Path.GetExtension(p)))
              .OrderBy(p => p, StringComparer.OrdinalIgnoreCase).Select(MusicTrack.Read).ToList());
            if (_closing) return;
            if (library.Count == 0)
            {
                TrackArtist.Text = previousSubtitle;
                if (autoplay) MessageBox.Show(this, "No supported audio files found.", "Lunar Music");
                return;
            }
            CaptureResume();
            EndListening();
            _player.Close();
            _timer.Stop();
            _activePlaylist = null;
            _playlistCursor = null;
            _telegramActive = false;
            if (!keepTelegramPreference)
            {
                _prefs.UseTelegram = false;
                _telegramPushTimer.Stop();
                _telegram.Disconnect();
                _appliedTelegramCatalog = null;
            }
            _library = library;
            _tracks = library.Select(track => track.FilePath).ToList();
            _prefs.Favorites ??= new List<string>();
            var favorites = new HashSet<string>(_prefs.Favorites, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < _library.Count; i++)
            {
                _library[i].Index = i;
                _library[i].IsFavorite = favorites.Contains(_library[i].FilePath);
            }
            _queue.Clear();
            var byPath = _library.ToDictionary(t => t.FilePath, StringComparer.OrdinalIgnoreCase);
            foreach (var path in _prefs.Queue ?? new List<string>())
                if (path != null && byPath.TryGetValue(path, out var queued)) _queue.Add(queued);
            SourceQueue = _queue.Select(t => t.FilePath).ToList();
            _highlightedIndex = -1;
            _prefs.Folder = folder;
            _index = Math.Max(0, _tracks.FindIndex(path => string.Equals(path, _prefs.LastTrack, StringComparison.OrdinalIgnoreCase)));
            PrepareResume();
            _playing = _ready = _failed = false;
            ResetProgress();
            UpdateTrackLabel();
            UpdatePlayIcon();
            SaveSettings();
            if (autoplay) PlayTrack(_index);
            else RestorePausedTrack();
        }
        catch (Exception ex)
        {
            if (!_closing)
            {
                TrackArtist.Text = previousSubtitle;
                if (autoplay) MessageBox.Show(this, ex.Message, "Unable to load library");
            }
        }
        finally { _loading = false; }
    }

    private void UpdateTrackLabel()
    {
        if (_index < 0 || _index >= _library.Count) return;
        var track = _library[_index];
        TrackTitle.Text = track.Title;
        TrackTitle.ToolTip = track.Title + (string.IsNullOrWhiteSpace(track.Album) ? "" : " · " + track.Album);
        TrackArtist.Text = track.Artist;
        TrackArtist.ToolTip = $"{track.Artist} · {_index + 1} / {_library.Count}";
        if (!_ready && track.Duration > TimeSpan.Zero)
            DurationText.Text = FormatTime(track.Duration);
        if (_highlightedIndex >= 0 && _highlightedIndex < _library.Count)
            _library[_highlightedIndex].IsCurrent = false;
        track.IsCurrent = true;
        _highlightedIndex = _index;
        SourceLastTrack = track.FilePath;
        _libraryWindow?.UpdateNowPlaying(track);
        _ = UpdateCoverAsync(track.FilePath);
        UpdateSystemMedia();
        QueueTrackAssets();
    }

    private async Task UpdateCoverAsync(string file)
    {
        int request = ++_coverRequest;
        CoverArt.Background = new SolidColorBrush(Color.FromArgb(217, 36, 36, 36));
        DefaultCover.Visibility = Visibility.Visible;
        var track = _library.FirstOrDefault(t => string.Equals(t.FilePath, file, StringComparison.OrdinalIgnoreCase));
        var query = track == null ? null : TrackAssets.For(track);
        var image = await Task.Run(() => MusicTrack.ReadCustomCover(file) ?? (query == null ? null : TrackAssets.ReadCover(query)) ?? MusicTrack.ReadCover(file));
        if (_closing || request != _coverRequest) return;
        if (image == null) { ClearSystemMediaCover(); return; }
        CoverArt.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
        DefaultCover.Visibility = Visibility.Collapsed;
        UpdateSystemMediaCover(image, file);
    }

    private void Library_Click(object sender, RoutedEventArgs e)
    {
        if (_loading || _closing) return;
        if (_libraryWindow != null)
        {
            if (_libraryWindow.WindowState == WindowState.Minimized)
                _libraryWindow.WindowState = WindowState.Normal;
            _libraryWindow.Activate();
            KeepOnDesktop();
            return;
        }
        if (_library.Count == 0) { OpenFolder_Click(sender, e); return; }
        // Independent, modeless window: do not suspend the desktop placement
        // controller and do not make the desktop widget its native owner.
        var window = new LibraryWindow(_library, SourceLabel, _prefs.Volume,
            PlayFromLibrary, PlayTrack, ToggleFavorite, SetLibraryVolume, _queue, SaveQueue,
            _prefs.Playlists, SavePlaylists, ShowStatistics);
        _libraryWindow = window;
        window.ConnectFinishFeatures(_prefs, SaveSettings, CacheInfoAsync, CleanCacheAsync, ConfigureSystemMedia, RefreshCurrentCover, () => _telegramBusy || _loading);
        window.ConnectPlayback(
            () => new LibraryWindow.PlaybackSnapshot(_playing, _ready,
                _ready ? _player.Position.TotalSeconds : 0,
                _ready && _player.NaturalDuration.HasTimeSpan ? _player.NaturalDuration.TimeSpan.TotalSeconds :
                    (_index >= 0 && _index < _library.Count ? _library[_index].Duration.TotalSeconds : 0),
                _prefs.Volume, _prefs.Shuffle, _prefs.Repeat, (CoverArt.Background as ImageBrush)?.ImageSource),
            () => Play_Click(this, new RoutedEventArgs()),
            () => Previous_Click(this, new RoutedEventArgs()), PlayNext,
            () => Shuffle_Click(this, new RoutedEventArgs()), () => Repeat_Click(this, new RoutedEventArgs()),
            seconds => { if (_ready) ProgressSlider.Value = Math.Clamp(seconds, ProgressSlider.Minimum, ProgressSlider.Maximum); },
            UpdateTrackLabel);
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_libraryWindow, window)) _libraryWindow = null;
            if (!_closing) { SaveSettings(); KeepOnDesktop(); }
        };
        window.LyricsRetryRequested += RetryTrackAssets;
        window.TelegramRequested += () => _ = SyncTelegramAsync(true);
        window.MediaKeysRequested += ToggleMediaKeys;
        window.SetMediaKeysStatus(MediaKeysStatus);
        window.SetSyncStatus(_telegramActive ? _telegramStatus : "Local files");
        window.Show();
        window.Activate();
        _desktopForeground = false;
        KeepOnDesktop();
    }

    private void ToggleFavorite(MusicTrack track)
    {
        track.IsFavorite = !track.IsFavorite;
        _prefs.Favorites ??= new List<string>();
        _prefs.Favorites.RemoveAll(path => string.Equals(path, track.FilePath, StringComparison.OrdinalIgnoreCase));
        if (track.IsFavorite) _prefs.Favorites.Add(track.FilePath);
        SaveSettings();
    }

    private void SaveQueue()
    {
        SourceQueue = _queue.Select(t => t.FilePath).ToList();
        SaveSettings();
    }

    private void SetLibraryVolume(double volume)
    {
        _prefs.Volume = Math.Clamp(volume, 0, 1);
        _player.Volume = _prefs.Volume;
    }

    private void SavePlaylists()
    {
        if (_activePlaylist != null && !_prefs.Playlists.Contains(_activePlaylist))
        { _activePlaylist = null; _playlistCursor = null; }
        SaveSettings();
    }

    private void PlayFromLibrary(int index, MusicPlaylist? playlist)
    {
        if (index < 0 || index >= _tracks.Count) return;
        _activePlaylist = playlist;
        _playlistCursor = playlist == null ? null : _tracks[index];
        PlayTrack(index);
    }

    private bool PlayPlaylistRelative(int delta, bool shuffle)
    {
        if (_activePlaylist == null) return false;
        var byPath = _library.ToDictionary(t => t.FilePath, StringComparer.OrdinalIgnoreCase);
        var tracks = _activePlaylist.Tracks.Where(path => byPath.ContainsKey(path)).Select(path => byPath[path]).ToList();
        if (tracks.Count == 0) { _activePlaylist = null; _playlistCursor = null; return false; }
        int current = tracks.FindIndex(t => string.Equals(t.FilePath, _playlistCursor, StringComparison.OrdinalIgnoreCase));
        int next = current < 0 ? (delta < 0 ? tracks.Count - 1 : 0) : (current + delta + tracks.Count) % tracks.Count;
        if (shuffle && tracks.Count > 1)
        {
            if (current < 0) next = Random.Shared.Next(tracks.Count);
            else { next = Random.Shared.Next(tracks.Count - 1); if (next >= current) next++; }
        }
        _playlistCursor = tracks[next].FilePath;
        PlayTrack(tracks[next].Index);
        return true;
    }

    private void PlayTrack(int index)
    {
        if (index < 0 || index >= _tracks.Count || _closing) return;
        CaptureResume();
        EndListening();
        if (!_restorePaused) _pendingResume = 0;
        _index = index;
        _ready = _failed = false;
        _playing = false;
        ResetProgress();
        UpdateTrackLabel();
        try
        {
            _player.Close();
            _player.Open(new Uri(_tracks[index], UriKind.Absolute));
            if (!_restorePaused) { _player.Play(); _playing = true; }
            else { _player.Pause(); _playing = false; }
        }
        catch (Exception) { ShowPlaybackError(); }
        if (!_restorePaused) { ResumePath = _tracks[index]; ResumeSeconds = 0; }
        UpdatePlayIcon();
        SaveSettings();
    }

    private void Play_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        if (_tracks.Count == 0) { OpenFolder_Click(sender, e); return; }
        if (_failed || _player.Source == null) { PlayTrack(Math.Max(0, _index)); return; }
        if (_playing) { SampleListening(); _history.ResetSample(); _player.Pause(); _playing = false; _timer.Stop(); CaptureResume(); SaveSettings(); }
        else { _player.Play(); _playing = true; _history.ResetSample(); if (_ready) _timer.Start(); }
        UpdatePlayIcon();
    }

    private void Next_Click(object sender, RoutedEventArgs e) => PlayNext();
    private void PlayNext()
    {
        if (_tracks.Count == 0 || _closing) return;
        // An explicit queue takes priority over the normal library and shuffle.
        if (_queue.Count > 0)
        {
            var nextTrack = _queue[0];
            _queue.RemoveAt(0);
            SaveQueue();
            PlayTrack(nextTrack.Index);
            return;
        }
        if (PlayPlaylistRelative(1, _prefs.Shuffle)) return;
        int next = RelativeVisible(1, _prefs.Shuffle);
        PlayTrack(next);
    }

    private void Previous_Click(object sender, RoutedEventArgs e)
    {
        if (_tracks.Count == 0) return;
        if (_ready && _player.Position.TotalSeconds > 3)
        { SampleListening(); _history.ResetSample(); _player.Position = TimeSpan.Zero; TimerTick(null, EventArgs.Empty); return; }
        if (PlayPlaylistRelative(-1, false)) return;
        PlayTrack(RelativeVisible(-1, false));
    }

    private void MediaOpened(object? sender, EventArgs e)
    {
        if (_closing || !_player.NaturalDuration.HasTimeSpan) return;
        _ready = true;
        _updating = true;
        ProgressSlider.Maximum = Math.Max(1, _player.NaturalDuration.TimeSpan.TotalSeconds);
        ProgressSlider.Value = 0;
        ProgressSlider.IsEnabled = true;
        DurationText.Text = FormatTime(_player.NaturalDuration.TimeSpan);
        _updating = false;
        ApplyPendingResume();
        if (_index >= 0 && _index < _library.Count)
        {
            var previousDuration = _library[_index].Duration;
            _library[_index].UpdateDuration(_player.NaturalDuration.TimeSpan);
            if (previousDuration <= TimeSpan.Zero) RetryTrackAssets(_library[_index]);
            _history.Begin(_library[_index], _player.NaturalDuration.TimeSpan.TotalSeconds);
        }
        if (_playing) _timer.Start();
        UpdateSystemMedia();
    }

    private void MediaEnded(object? sender, EventArgs e)
    {
        if (_closing) return;
        ClearResumeForCurrent();
        if (_prefs.Repeat && _queue.Count == 0) PlayTrack(_index); else PlayNext();
    }

    private void MediaFailed(object? sender, ExceptionEventArgs e)
    { if (!_closing) ShowPlaybackError(); }

    private void ShowPlaybackError()
    {
        EndListening();
        _failed = true;
        _playing = _ready = false;
        ResetProgress();
        TrackArtist.Text = "Unable to play this track";
        UpdatePlayIcon();
    }

    private void TimerTick(object? sender, EventArgs e)
    {
        SampleListening();
        if (!_ready || ProgressSlider.IsMouseCaptureWithin) return;
        PeriodicResumeSave();
        _updating = true;
        var position = _player.Position;
        ProgressSlider.Value = Math.Clamp(position.TotalSeconds, 0, ProgressSlider.Maximum);
        CurrentTimeText.Text = FormatTime(position);
        _updating = false;
    }

    private void ProgressSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updating || !_ready) return;
        SampleListening();
        _history.ResetSample();
        var position = TimeSpan.FromSeconds(e.NewValue);
        _player.Position = position;
        CurrentTimeText.Text = FormatTime(position);
        CaptureResume(); SaveSettings(); UpdateSystemMedia();
    }

    private void SampleListening()
    {
        if (_playing && _ready && !_failed) _history.Sample(_player.Position.TotalSeconds);
    }
    private void EndListening() { SampleListening(); _history.End(); }
    private StatisticsWindow? _statsWindow;
    private void ShowStatistics()
    {
        if (_statsWindow != null) { if (_statsWindow.WindowState == WindowState.Minimized) _statsWindow.WindowState = WindowState.Normal; _statsWindow.Activate(); return; }
        var window = new StatisticsWindow(_history.Snapshot, _history.Error);
        _statsWindow = window;
        window.Closed += (_, _) => _statsWindow = null;
        window.Show();
        window.Activate();
        _desktopForeground = false;
        KeepOnDesktop();
    }
    private void ResetProgress()
    {
        _timer.Stop();
        _updating = true;
        ProgressSlider.IsEnabled = false;
        ProgressSlider.Value = 0;
        ProgressSlider.Maximum = 1;
        CurrentTimeText.Text = DurationText.Text = "0:00";
        _updating = false;
    }

    private static string FormatTime(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
    private void UpdatePlayIcon()
    {
        PlayIcon.Data = Geometry.Parse(_playing ? "M 0,0 H 5 V 18 H 0 Z M 10,0 H 15 V 18 H 10 Z" : "M 0,0 L 15,9 L 0,18 Z");
        PlayIcon.Margin = _playing ? new Thickness(0) : new Thickness(3, 0, 0, 0);
        PlayButton.ToolTip = _playing ? "Pause" : "Play";
        RefreshSpectrumPlayback();
        UpdateSystemMedia();
    }
    private void Shuffle_Click(object sender, RoutedEventArgs e) { _prefs.Shuffle = !_prefs.Shuffle; UpdateModes(); SaveSettings(); }
    private void Repeat_Click(object sender, RoutedEventArgs e) { _prefs.Repeat = !_prefs.Repeat; UpdateModes(); SaveSettings(); }
    private void UpdateModes()
    {
        ShuffleButton.Opacity = _prefs.Shuffle ? 1 : 0.55;
        RepeatButton.Opacity = _prefs.Repeat ? 1 : 0.55;
        ShuffleButton.ToolTip = _prefs.Shuffle ? "Shuffle: on" : "Shuffle: off";
        RepeatButton.ToolTip = _prefs.Repeat ? "Repeat: on" : "Repeat: off";
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        var menu = SettingsButton.ContextMenu;
        if (menu == null) return;
        menu.PlacementTarget = SettingsButton;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }
    private void Opacity_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem m && int.TryParse(m.Tag?.ToString(), out int n))
        { _prefs.Opacity = n; ApplyAppearance(); SaveSettings(); }
    }
    private void Color_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem m && m.Tag is string color)
        { _prefs.Background = color; if (_prefs.Opacity == 0) _prefs.Opacity = 45; ApplyAppearance(); SaveSettings(); }
    }
    private void Ink_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem m && m.Tag is string color)
        { _prefs.Ink = color; ApplyAppearance(); SaveSettings(); }
    }
    private void Volume_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem m && int.TryParse(m.Tag?.ToString(), out int n))
        { _prefs.Volume = Math.Clamp(n / 100.0, 0, 1); _player.Volume = _prefs.Volume; SaveSettings(); }
    }
    private void CustomColor_Click(object sender, RoutedEventArgs e)
    {
        // A small owned dialog; no WinForms dependency.
        var input = new TextBox { Text = _prefs.Background, Margin = new Thickness(0, 8, 0, 12), Padding = new Thickness(6), MaxLength = 7 };
        var ok = new Button { Content = "Apply", IsDefault = true, Padding = new Thickness(12, 6, 12, 6) };
        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock { Text = "Enter color as #RRGGBB", Foreground = Brushes.White, Effect = null });
        panel.Children.Add(input); panel.Children.Add(ok);
        var dialog = new Window { Title = "Lunar · Background color", Width = 300, Height = 160,
            ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this, Background = new SolidColorBrush(Color.FromRgb(32, 32, 32)), Content = panel, ShowInTaskbar = false };
        ok.Click += (_, _) =>
        {
            string value = input.Text.Trim();
            if (value.Length != 7 || value[0] != '#' || !value.Skip(1).All(Uri.IsHexDigit))
            { MessageBox.Show(dialog, "Use #RRGGBB, for example #282828.", "Invalid color"); return; }
            _prefs.Background = value;
            if (_prefs.Opacity == 0) _prefs.Opacity = 45;
            ApplyAppearance(); SaveSettings(); dialog.DialogResult = true;
        };
        _dialogOpen = true;
        try { dialog.ShowDialog(); }
        finally { _dialogOpen = false; }
        KeepOnDesktop();
    }
    private static Color ParseColor(string value, Color fallback)
    {
        try { return (Color)ColorConverter.ConvertFromString(value); }
        catch { return fallback; }
    }
    private void ApplyAppearance()
    {
        var c = ParseColor(_prefs.Background, Color.FromRgb(24, 24, 24));
        // A fully zero-alpha layered WPF window can pass mouse input through.
        // Keep one alpha level (visually imperceptible) for a stable hit area.
        c.A = (byte)Math.Max(1, Math.Round(255 * Math.Clamp(_prefs.Opacity, 0, 100) / 100.0));
        Card.Background = new SolidColorBrush(c);
        Card.BorderBrush = _prefs.Opacity == 0 ? Brushes.Transparent : new SolidColorBrush(Color.FromArgb(42, 180, 180, 180));
        Resources["Ink"] = new SolidColorBrush(ParseColor(_prefs.Ink, Colors.White));
    }
    private void ReadSettings()
    {
        try { if (File.Exists(SettingsPath)) _prefs = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(SettingsPath)) ?? new(); }
        catch { _prefs = new(); }
        _prefs.Playlists ??= new();
        _prefs.Playlists.RemoveAll(p => p == null);
        foreach (var playlist in _prefs.Playlists)
        {
            playlist.Tracks ??= new();
            playlist.Tracks = playlist.Tracks.Where(path => !string.IsNullOrWhiteSpace(path)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
    }
    private void SaveSettings()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath + ".tmp", JsonSerializer.Serialize(_prefs, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(SettingsPath + ".tmp", SettingsPath, true);
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Lunar settings: {ex.Message}"); }
    }
    // Position is fixed by default. Only an explicit unlock enables dragging.
    private void UpdatePositionLock()
    {
        DragHeader.Cursor = _prefs.LockPosition ? Cursors.Arrow : Cursors.SizeAll;
        DragHeader.ToolTip = _prefs.LockPosition
            ? "Position locked · unlock in Settings to move"
            : "Drag to move the widget";
        // Locate the menu item through the ContextMenu instead of assuming
        // its XAML namescope is the same as the window's.
        if (SettingsButton.ContextMenu != null)
        {
            foreach (var item in SettingsButton.ContextMenu.Items)
                if (item is MenuItem m && Equals(m.Header, "Lock position"))
                    m.IsChecked = _prefs.LockPosition;
        }
    }

    private void LockPosition_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem m) _prefs.LockPosition = m.IsChecked;
        UpdatePositionLock();
        RememberPosition();
    }

    private void RestorePosition()
    {
        // Lunar currently targets the primary display; WPF coordinates are DIPs.
        var area = SystemParameters.WorkArea;
        double x = _prefs.WidgetLeft ?? (area.Left + 8);
        double y = _prefs.WidgetTop ?? (area.Top + 8);
        Left = Math.Clamp(double.IsFinite(x) ? x : area.Left + 8,
            area.Left, Math.Max(area.Left, area.Right - Width));
        Top = Math.Clamp(double.IsFinite(y) ? y : area.Top + 8,
            area.Top, Math.Max(area.Top, area.Bottom - Height));
    }

    private void RememberPosition()
    {
        if (WindowState == WindowState.Normal && double.IsFinite(Left) && double.IsFinite(Top))
        {
            _prefs.WidgetLeft = Left;
            _prefs.WidgetTop = Top;
        }
        SaveSettings();
    }

    private void ResetPosition_Click(object sender, RoutedEventArgs e)
    {
        _allowPositionChange = true;
        try
        {
            _prefs.WidgetLeft = _prefs.WidgetTop = null;
            RestorePosition();
        }
        finally { _allowPositionChange = false; }
        RememberPosition();
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_prefs.LockPosition || e.LeftButton != MouseButtonState.Pressed) return;
        _dragging = true;
        try { DragMove(); }
        catch (InvalidOperationException) { return; }
        finally { _dragging = false; }
        RestorePositionAfterDrag();
        RememberPosition();
    }

    private void RestorePositionAfterDrag()
    {
        _prefs.WidgetLeft = Left;
        _prefs.WidgetTop = Top;
        RestorePosition();
    }

    // Desktop placement: detect Explorer raising the desktop independently
    // of the foreground window, then adjust only our own HWND.
    private const uint GW_HWNDPREV = 3, GW_HWNDNEXT = 2, GW_OWNER = 4;
    private const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOZORDER = 4,
        SWP_NOACTIVATE = 0x10, SWP_NOOWNERZORDER = 0x200, SWP_NOSENDCHANGING = 0x400;
    private const int WM_WINDOWPOSCHANGING = 0x46, WM_SYSCOMMAND = 0x112;
    private const int GWL_EXSTYLE = -20, WS_EX_TOPMOST = 8;
    private const uint ZFlags = SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE | SWP_NOOWNERZORDER | SWP_NOSENDCHANGING;
    private static readonly IntPtr HWND_TOP = IntPtr.Zero;
    private static readonly IntPtr HWND_BOTTOM = new(1);
    private static readonly IntPtr HWND_NOTOPMOST = new(-2);
    private static readonly IntPtr HWND_TOPMOST = new(-1);

    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWPOS
    {
        public IntPtr hwnd, hwndInsertAfter;
        public int x, y, cx, cy;
        public uint flags;
    }

    private delegate bool EnumWindowProc(IntPtr hwnd, IntPtr param);
    private delegate void WinEventProc(IntPtr hook, uint evt, IntPtr hwnd, int obj, int child, uint thread, uint time);
    [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint command);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string? title);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowProc callback, IntPtr param);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int command);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder name, int length);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _widgetHandle = new WindowInteropHelper(this).Handle;
        _desktopSource = HwndSource.FromHwnd(_widgetHandle);
        _desktopSource?.AddHook(DesktopWindowProc);
        _desktopSource?.AddHook(MediaKeyWindowProc);
        ConfigureSystemMedia();
        // Hidden, disabled top-level reference window. It never takes focus
        // or appears on screen; its z-order lets us detect raised desktop mode.
        var parameters = new HwndSourceParameters("Lunar.DesktopProbe")
        {
            WindowStyle = unchecked((int)0x88000000), // WS_POPUP | WS_DISABLED
            ExtendedWindowStyle = 0x80, // WS_EX_TOOLWINDOW
            Width = 1, Height = 1
        };
        _desktopProbe = new HwndSource(parameters);
        SetWindowPos(_desktopProbe.Handle, HWND_BOTTOM, 0, 0, 0, 0, ZFlags);
        _desktopProbe.AddHook(ProbeWindowProc);
        _foregroundCallback = (_, _, _, _, _, _, _) =>
        {
            if (!_closing) Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(KeepOnDesktop));
        };
        _foregroundHook = SetWinEventHook(3, 3, IntPtr.Zero, _foregroundCallback, 0, 0, 0);
    }

    private IntPtr ProbeWindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_WINDOWPOSCHANGING && lParam != IntPtr.Zero)
        {
            var pos = Marshal.PtrToStructure<WINDOWPOS>(lParam);
            pos.flags |= SWP_NOZORDER;
            Marshal.StructureToPtr(pos, lParam, false);
        }
        return IntPtr.Zero;
    }

    private IntPtr DesktopWindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (!_desktopReady || _closing) return IntPtr.Zero;
        if (msg == WM_SYSCOMMAND)
        {
            long command = wParam.ToInt64() & 0xFFF0;
            if (command == 0xF020 || command == 0xF030 || (command == 0xF010 && _prefs.LockPosition))
            { handled = true; return IntPtr.Zero; }
        }
        if (msg == WM_WINDOWPOSCHANGING && lParam != IntPtr.Zero && !_placingDesktop)
        {
            var pos = Marshal.PtrToStructure<WINDOWPOS>(lParam);
            if (!_dialogOpen && SettingsButton.ContextMenu?.IsOpen != true)
                pos.flags |= SWP_NOZORDER;
            if (_prefs.LockPosition && !_allowPositionChange && !IsIconic(hwnd))
                pos.flags |= SWP_NOMOVE;
            Marshal.StructureToPtr(pos, lParam, false);
        }
        return IntPtr.Zero;
    }

    private static IntPtr FindDesktopHost()
    {
        var shell = GetShellWindow();
        if (shell != IntPtr.Zero && FindWindowEx(shell, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
            return shell;
        IntPtr host = IntPtr.Zero;
        EnumWindows((hwnd, _) =>
        {
            if (IsWindowVisible(hwnd) && FindWindowEx(hwnd, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
            { host = hwnd; return false; }
            return true;
        }, IntPtr.Zero);
        return host != IntPtr.Zero ? host : shell;
    }

    private static bool IsTopmost(IntPtr hwnd) => (GetWindowLong(hwnd, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0;
    private static bool IsAbove(IntPtr upper, IntPtr lower)
    {
        if (upper == IntPtr.Zero || lower == IntPtr.Zero || upper == lower) return false;
        for (var h = GetWindow(lower, GW_HWNDPREV); h != IntPtr.Zero; h = GetWindow(h, GW_HWNDPREV))
            if (h == upper) return true;
        return false;
    }
    private bool IsOwnedByWidget(IntPtr hwnd)
    {
        for (int i = 0; hwnd != IntPtr.Zero && i < 20; i++)
        {
            if (hwnd == _widgetHandle) return true;
            hwnd = GetWindow(hwnd, GW_OWNER);
        }
        return false;
    }
    private static string ClassOf(IntPtr hwnd)
    {
        var name = new System.Text.StringBuilder(128);
        if (hwnd != IntPtr.Zero) GetClassName(hwnd, name, name.Capacity);
        return name.ToString();
    }
    private static bool IsCloaked(IntPtr hwnd) => DwmGetWindowAttribute(hwnd, 14, out int value, sizeof(int)) == 0 && value != 0;
    private void LogDesktop(string state)
    {
        if (_lastDesktopState == state) return;
        _lastDesktopState = state;
        try
        {
            var path = Path.Combine(Path.GetDirectoryName(SettingsPath)!, "desktop.log");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (File.Exists(path) && new FileInfo(path).Length > 256 * 1024) File.Delete(path);
            File.AppendAllText(path, $"{DateTime.Now:HH:mm:ss.fff} {state}{Environment.NewLine}");
        }
        catch (Exception) { }
    }

    private void KeepOnDesktop()
    {
        if (!_desktopReady || _closing || _placingDesktop || _dragging || _widgetHandle == IntPtr.Zero ||
            _dialogOpen || SettingsButton.ContextMenu?.IsOpen == true ||
            OwnedWindows.Cast<Window>().Any(w => w.IsVisible)) return;
        var desktop = FindDesktopHost();
        if (desktop == IntPtr.Zero || !IsWindowVisible(desktop)) return;
        var foreground = GetForegroundWindow();
        var root = foreground == IntPtr.Zero ? IntPtr.Zero : GetAncestor(foreground, 2);
        var shell = GetShellWindow();
        var foregroundClass = ClassOf(root);
        bool shellActive = root != IntPtr.Zero && (root == desktop || root == shell);
        bool ownActive = IsOwnedByWidget(root);
        bool shellUi = foregroundClass is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
        bool raised = _desktopProbe != null && IsAbove(desktop, _desktopProbe.Handle);
        if (shellActive) _desktopForeground = true;
        else if (!ownActive && !shellUi && root != IntPtr.Zero) _desktopForeground = false;
        // On raised desktop, placing a normal window just above Explorer can
        // still leave it behind the compositor's desktop surface. Promote only
        // while the desktop is active, and demote immediately on app activation.
        bool promote = _desktopForeground && (raised || IsTopmost(desktop) || shellActive);
        _placingDesktop = true;
        try
        {
            if (_desktopForeground && (IsIconic(_widgetHandle) || !IsWindowVisible(_widgetHandle)))
            {
                if (IsIconic(_widgetHandle)) ShowWindow(_widgetHandle, 4); // SW_SHOWNOACTIVATE
                if (IsIconic(_widgetHandle)) ShowWindow(_widgetHandle, 9);
                else if (!IsWindowVisible(_widgetHandle)) ShowWindow(_widgetHandle, 4);
            }
            bool placed = true;
            if (promote)
            {
                if (!IsTopmost(_widgetHandle) || !IsAbove(_widgetHandle, desktop) || IsCloaked(_widgetHandle))
                    placed = SetWindowPos(_widgetHandle, HWND_TOPMOST, 0, 0, 0, 0, ZFlags);
                // Keep below existing topmost windows whenever possible.
                // Do not move or modify Explorer itself.
            }
            else
            {
                if (IsTopmost(_widgetHandle))
                    placed = SetWindowPos(_widgetHandle, HWND_NOTOPMOST, 0, 0, 0, 0, ZFlags);
                var previous = GetWindow(desktop, GW_HWNDPREV);
                if (previous != _widgetHandle)
                {
                    // Select the immediate normal sibling; hidden windows
                    // are valid z-order anchors too.
                    var anchor = previous;
                    if (anchor == IntPtr.Zero || IsTopmost(anchor)) anchor = HWND_TOP;
                    placed = SetWindowPos(_widgetHandle, anchor, 0, 0, 0, 0, ZFlags) && placed;
                }
            }
            LogDesktop($"foreground={foregroundClass} shellActive={shellActive} raised={raised} desktopMode={_desktopForeground} promote={promote} topmost={IsTopmost(_widgetHandle)} aboveDesktop={IsAbove(_widgetHandle, desktop)} visible={IsWindowVisible(_widgetHandle)} minimized={IsIconic(_widgetHandle)} cloaked={IsCloaked(_widgetHandle)} placed={placed}");
        }
        finally { _placingDesktop = false; }
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(KeepOnDesktop));
    }
    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(KeepOnDesktop));
    }
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    protected override void OnClosed(EventArgs e)
    {
        CaptureResume(); SaveSettings();
        EndListening();
        _closing = true;
        ReleaseSystemMedia();
        ReleaseMediaKeys();
        _telegramTimer.Stop();
        _telegramCancel.Cancel();
        StopTelegramLive();
        StopSpectrum();
        StopTrackAssets();
        _statsWindow?.Close();
        _libraryWindow?.Close();
        _desktopTimer.Stop();
        if (_foregroundHook != IntPtr.Zero) UnhookWinEvent(_foregroundHook);
        _desktopProbe?.Dispose();
        RememberPosition();
        if (_desktopSource != null && !_desktopSource.IsDisposed)
        {
            _desktopSource.RemoveHook(MediaKeyWindowProc);
            _desktopSource.RemoveHook(DesktopWindowProc);
        }
        _timer.Stop();
        _player.Close();
        base.OnClosed(e);
    }
}
