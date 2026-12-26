using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.ComponentModel;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using System.Windows.Controls.Primitives;

namespace Lunar;

public partial class LibraryWindow : Window
{
    private readonly IReadOnlyList<MusicTrack> _tracks;
    private readonly Action<int, MusicPlaylist?> _play;
    private readonly Action<int> _playQueued;
    private readonly List<MusicPlaylist> _playlists;
    private readonly ObservableCollection<MusicPlaylist> _playlistItems;
    private readonly Action _savePlaylists;
    private readonly Action _showStatistics;
    private bool _playlistMode;
    private int _collectionMode; // 0: tracks, 1: artists, 2: albums
    private bool _buildingGroups;
    public sealed record CollectionGroup(string Name, int Count);
    private string? SelectedGroup => (GroupList.SelectedItem as CollectionGroup)?.Name;
    private MusicPlaylist? PlaybackCollection => _playlistMode ? SelectedPlaylist : _collectionMode != 0 ?
        new MusicPlaylist { Name = SelectedGroup ?? "Collection", Tracks = TrackList.Items.OfType<MusicTrack>().Select(t => t.FilePath).ToList() } : null;
    public event Action? MediaKeysRequested;
    public void SetMediaKeysStatus(string text) => MediaKeysButton.Content = text;
    public void SetSyncStatus(string text) { SyncStatus.Text = text; SyncStatus.ToolTip = text; }
    private void MediaKeys_Click(object sender, RoutedEventArgs e) => MediaKeysRequested?.Invoke();
    private void ArtistTab_Click(object sender, RoutedEventArgs e) => OpenCollection(1);
    private void AlbumTab_Click(object sender, RoutedEventArgs e) => OpenCollection(2);
    private IEnumerable<string> GroupNames(MusicTrack t) => _collectionMode == 1 ? GroupArtists(t) : new[] { string.IsNullOrWhiteSpace(t.Album) ? "Unknown album" : t.Album };
    private void OpenCollection(int mode)
    {
        SetQueueMode(false);
        _collectionMode = mode;
        GroupPanel.Visibility = Visibility.Visible;
        GroupLabel.Text = mode == 1 ? "ARTISTS" : "ALBUMS";
        RebuildGroups();
        UpdateNavigation(); AnimatePage();
    }
    private void RebuildGroups()
    {
        if (_collectionMode == 0) return;
        RebuildKnownArtists();
        string? previous = SelectedGroup;
        _buildingGroups = true;
        try
        {
            var groups = _tracks.Where(t => !IsHiddenDuplicate(t)).SelectMany(t => GroupNames(t).Distinct(StringComparer.OrdinalIgnoreCase))
                .GroupBy(x => x, StringComparer.OrdinalIgnoreCase).Select(g => new CollectionGroup(g.Key, g.Count()))
                .OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            GroupList.ItemsSource = groups;
            GroupList.SelectedItem = groups.FirstOrDefault(g => string.Equals(g.Name, previous, StringComparison.OrdinalIgnoreCase)) ?? groups.FirstOrDefault();
        }
        finally { _buildingGroups = false; }
        RefreshFilter();
    }
    private void Group_Changed(object sender, SelectionChangedEventArgs e)
    { if (_initialized && !_buildingGroups && _collectionMode != 0) { RefreshFilter(); AnimatePage(); } }
    private void PlayGroup_Click(object sender, RoutedEventArgs e)
    { if (TrackList.Items.OfType<MusicTrack>().FirstOrDefault() is MusicTrack t) _play(t.Index, PlaybackCollection); }
    private void AnimatePage()
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        TrackList.BeginAnimation(OpacityProperty, new DoubleAnimation(.72, 1, TimeSpan.FromMilliseconds(150)));
    }
    private int _sortMode;
    private MusicTrack? _nowTrack;
    private bool _syncing;
    private readonly DispatcherTimer _transportTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private Func<PlaybackSnapshot>? _readPlayback;
    private Action? _togglePlay, _previous, _next, _shuffle, _repeat, _metadataChanged;
    private Action<double>? _seek;
    public sealed record PlaybackSnapshot(bool Playing, bool Ready, double Position, double Duration,
        double Volume, bool Shuffle, bool Repeat, ImageSource? Cover);

    public void ConnectPlayback(Func<PlaybackSnapshot> read, Action play, Action previous,
        Action next, Action shuffle, Action repeat, Action<double> seek, Action metadataChanged)
    {
        _readPlayback = read; _togglePlay = play; _previous = previous; _next = next;
        _shuffle = shuffle; _repeat = repeat; _seek = seek; _metadataChanged = metadataChanged;
        _transportTimer.Tick += (_, _) => SyncPlayback();
        Closed += (_, _) => _transportTimer.Stop();
        IsVisibleChanged += (_, _) => { if (IsVisible && WindowState != WindowState.Minimized) { SyncPlayback(); _transportTimer.Start(); } else _transportTimer.Stop(); };
        StateChanged += (_, _) => { if (WindowState == WindowState.Minimized) _transportTimer.Stop(); else if (IsVisible) { SyncPlayback(); _transportTimer.Start(); } };
        SyncPlayback();
        if (IsVisible) _transportTimer.Start();
    }
    private static string Clock(double seconds) => TimeSpan.FromSeconds(Math.Max(0, seconds)).ToString(seconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss");
    private void SyncPlayback()
    {
        if (_readPlayback == null) return;
        var state = _readPlayback();
        _syncing = true;
        try
        {
            TransportPlay.Content = state.Playing ? "Ⅱ" : "▶";
            TransportPlay.ToolTip = state.Playing ? "Pause" : "Play";
            TransportShuffle.Opacity = state.Shuffle ? 1 : .45;
            TransportRepeat.Opacity = state.Repeat ? 1 : .45;
            if (!SeekSlider.IsMouseCaptureWithin)
            {
                SeekSlider.IsEnabled = state.Ready;
                SeekSlider.Maximum = Math.Max(1, state.Duration);
                SeekSlider.Value = Math.Clamp(state.Position, 0, SeekSlider.Maximum);
                ElapsedLabel.Text = Clock(state.Position);
            }
            TotalLabel.Text = Clock(state.Duration);
            if (!VolumeSlider.IsMouseCaptureWithin) VolumeSlider.Value = state.Volume * 100;
            VolumeLabel.Text = $"{VolumeSlider.Value:0}%";
            if (state.Cover != (LargeCover.Background as ImageBrush)?.ImageSource)
                {
                LargeCover.Background = state.Cover == null ? null : new ImageBrush(state.Cover) { Stretch = Stretch.UniformToFill };
                if (state.Cover != null && SystemParameters.ClientAreaAnimation)
                    LargeCover.BeginAnimation(OpacityProperty, new DoubleAnimation(.35, 1, TimeSpan.FromMilliseconds(220)));
            }
            CoverPlaceholder.Visibility = state.Cover == null ? Visibility.Visible : Visibility.Collapsed;
            UpdateLyricPosition(state.Position);
            NowFavorite.Content = _nowTrack?.IsFavorite == true ? "♥   Favorited" : "♡   Favorite";
        }
        finally { _syncing = false; }
    }
    private void TransportPlay_Click(object sender, RoutedEventArgs e) { _togglePlay?.Invoke(); SyncPlayback(); }
    private void TransportPrevious_Click(object sender, RoutedEventArgs e) { _previous?.Invoke(); SyncPlayback(); }
    private void TransportNext_Click(object sender, RoutedEventArgs e) { _next?.Invoke(); SyncPlayback(); }
    private void TransportShuffle_Click(object sender, RoutedEventArgs e) { _shuffle?.Invoke(); SyncPlayback(); }
    private void TransportRepeat_Click(object sender, RoutedEventArgs e) { _repeat?.Invoke(); SyncPlayback(); }
    private void Seek_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    { if (!_initialized || _syncing) return; _seek?.Invoke(e.NewValue); ElapsedLabel.Text = Clock(e.NewValue); }
    private void Maximize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void NowFavorite_Click(object sender, RoutedEventArgs e)
    { if (_nowTrack == null) return; _favorite(_nowTrack); RefreshFilter(); SyncPlayback(); }
    private void FavoriteTab_Click(object sender, RoutedEventArgs e) { SetQueueMode(false); FavoritesOnly.IsChecked = true; UpdateNavigation(); }
    private void UpdateNavigation()
    {
        PageTitle.Text = _queueMode ? "Up next" : _playlistMode ? SelectedPlaylist?.Name ?? "Playlists" : _collectionMode == 1 ? "Artists" : _collectionMode == 2 ? "Albums" : FavoritesOnly.IsChecked == true ? "Favorites" : "All tracks";
        foreach (var button in new[] { LibraryTab, FavoriteTab, QueueTab, PlaylistTab, ArtistTab, AlbumTab }) { button.Background = Brushes.Transparent; button.Foreground = (Brush)Resources["ToneBBBBBB"]; }
        var active = _queueMode ? QueueTab : _playlistMode ? PlaylistTab : _collectionMode == 1 ? ArtistTab : _collectionMode == 2 ? AlbumTab : FavoritesOnly.IsChecked == true ? FavoriteTab : LibraryTab;
        active.Background = (Brush)Resources["Tone303830"];
        active.Foreground = (Brush)Resources["ToneD6E4CC"];
    }
    private void Sort_Click(object sender, RoutedEventArgs e)
    {
        _sortMode = (_sortMode + 1) % 4;
        ApplySort(); RefreshFilter();
    }
    private void ApplySort()
    {
        if (_view == null) return;
        using (_view.DeferRefresh())
        {
            _view.SortDescriptions.Clear();
            if (!_playlistMode)
                _view.SortDescriptions.Add(new SortDescription(_sortMode == 0 ? nameof(MusicTrack.Index) : _sortMode == 1 ? nameof(MusicTrack.Title) : _sortMode == 2 ? nameof(MusicTrack.Artist) : nameof(MusicTrack.Duration), ListSortDirection.Ascending));
        }
        SortButton.Content = _sortMode switch { 1 => "Sort: title", 2 => "Sort: artist", 3 => "Sort: time", _ => FolderLabel.Text.StartsWith("Telegram · ", StringComparison.Ordinal) ? "Sort: newest first" : "Sort: original" };
    }
    private void EditInfo_Click(object sender, RoutedEventArgs e)
    {
        if (TrackList.SelectedItem is not MusicTrack track) return;
        var panel = new StackPanel { Margin = new Thickness(22) };
        panel.Children.Add(new TextBlock { Text = "Edit track information", FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new Thickness(0,0,0,8) });
        panel.Children.Add(new TextBlock { Text = "Changes are stored locally in Lunar. Audio files stay untouched.", TextWrapping = TextWrapping.Wrap, Foreground = Brushes.LightGray, Margin = new Thickness(0,0,0,12) });
        TextBox Field(string label, string value)
        {
            panel.Children.Add(new TextBlock { Text = label, Foreground = Brushes.LightGray, Margin = new Thickness(0,8,0,5) });
            var input = new TextBox { Text = value, Padding = new Thickness(9), Background = new SolidColorBrush(Color.FromRgb(40,40,40)), Foreground = Brushes.White, CaretBrush = Brushes.White };
            panel.Children.Add(input); return input;
        }
        var title = Field("Title", track.Title); var artist = Field("Artist", track.Artist); var album = Field("Album", track.Album);
        var error = new TextBlock { Foreground = Brushes.Orange, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,8,0,0) }; panel.Children.Add(error);
        var buttons = new WrapPanel { Margin = new Thickness(0,15,0,0) }; panel.Children.Add(buttons);
        var dialog = new Window { Owner = this, Title = "Lunar · Track info", WindowStyle = WindowStyle.None, Width = 420, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, Background = Background, Content = panel };
        Button AddButton(string label) { var b = new Button { Content = label, Style = (Style)Resources[typeof(Button)], Margin = new Thickness(0,0,6,0) }; buttons.Children.Add(b); return b; }
        var save = AddButton("Save"); save.IsDefault = true;
        var reset = AddButton("Restore original"); var cancel = AddButton("Cancel"); cancel.IsCancel = true;
        save.Click += (_, _) => { try { if (string.IsNullOrWhiteSpace(title.Text)) { error.Text = "Title cannot be empty."; return; } track.SaveLocalInfo(title.Text.Trim(), artist.Text.Trim(), album.Text.Trim()); dialog.DialogResult = true; } catch (Exception ex) { error.Text = ex.Message; } };
        reset.Click += (_, _) => { try { track.ResetLocalInfo(); dialog.DialogResult = true; } catch (Exception ex) { error.Text = ex.Message; } };
        dialog.Loaded += (_, _) => title.Focus();
        if (dialog.ShowDialog() == true) { RebuildGroups(); RefreshFilter(); UpdateNowPlaying(_nowTrack); _metadataChanged?.Invoke(); }
    }

    private MusicPlaylist? SelectedPlaylist => PlaylistList.SelectedItem as MusicPlaylist;
    private readonly Action<MusicTrack> _favorite;
    private readonly Action<double> _volume;
    private ICollectionView? _view;
    private bool _initialized;
    private bool _queueMode;
    private readonly ObservableCollection<MusicTrack> _queue;
    private readonly Action _saveQueue;

    public LibraryWindow(IReadOnlyList<MusicTrack> tracks, string folder, double volume,
        Action<int, MusicPlaylist?> play, Action<int> playQueued, Action<MusicTrack> favorite, Action<double> volumeChanged,
        ObservableCollection<MusicTrack> queue, Action saveQueue, List<MusicPlaylist> playlists, Action savePlaylists, Action showStatistics)
    {
        _showStatistics = showStatistics;
        _tracks = tracks; _play = play; _favorite = favorite; _volume = volumeChanged;
        _queue = queue; _saveQueue = saveQueue;
        _playQueued = playQueued; _playlists = playlists; _savePlaylists = savePlaylists;
        _playlistItems = new ObservableCollection<MusicPlaylist>(playlists);
        InitializeComponent();
        Title = "Lunar · Music 0.13";
        QueueList.ItemsSource = _queue;
        PlaylistList.ItemsSource = _playlistItems;
        PlaylistList.SelectedIndex = _playlistItems.Count > 0 ? 0 : -1;
        PlaylistEmpty.Visibility = _playlistItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _queue.CollectionChanged += Queue_Changed;
        Closed += (_, _) => _queue.CollectionChanged -= Queue_Changed;
        FolderLabel.Text = folder; FolderLabel.ToolTip = folder;
        TrackList.ItemsSource = tracks;
        _view = CollectionViewSource.GetDefaultView(TrackList.ItemsSource);
        _view.Filter = Matches;
        VolumeSlider.Value = Math.Clamp(volume, 0, 1) * 100;
        VolumeLabel.Text = $"{VolumeSlider.Value:0}%";
        _initialized = true;
        ApplySort();
        RefreshFilter();
        RefreshQueue();
        UpdateNowPlaying(tracks.FirstOrDefault(t => t.IsCurrent));
        UpdateNavigation();
        Loaded += (_, _) => SearchBox.Focus();
    }
    private void Header_Drag(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            try { DragMove(); } catch (InvalidOperationException) { }
        }
    }
    public event Action? TelegramRequested;
    private void Telegram_Click(object sender, RoutedEventArgs e) => TelegramRequested?.Invoke();
    public void RefreshSource(string label)
    {
        FolderLabel.Text = label; FolderLabel.ToolTip = label;
        if (!_queueMode) { _sortMode = 0; SetTrackSource(); RebuildGroups(); } else RefreshQueue();
        if (_finishPrefs?.HideDuplicates == true) _ = ScanDuplicatesAsync(false);
        UpdateNowPlaying(_tracks.FirstOrDefault(t => t.IsCurrent));
    }
    private void Statistics_Click(object sender, RoutedEventArgs e) => _showStatistics();
    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private bool Matches(object item)
    {
        if (item is not MusicTrack track) return false;
        if (!_playlistMode && IsHiddenDuplicate(track)) return false;
        if (FavoritesOnly.IsChecked == true && !track.IsFavorite) return false;
        if (_collectionMode != 0 && !GroupNames(track).Any(n => string.Equals(n, SelectedGroup, StringComparison.OrdinalIgnoreCase))) return false;
        string query = SearchBox.Text.Trim();
        return query.Length == 0 || (track.Title + " " + track.Artist + " " + track.Album + " " + track.FilePath).Contains(query, StringComparison.OrdinalIgnoreCase);
    }
    private void RefreshFilter()
    {
        if (!_initialized || _view == null) return;
        _view.Refresh();
        int count = TrackList.Items.Count;
        if (!_queueMode) CountLabel.Text = _playlistMode ? $"{count} tracks · {SelectedPlaylist?.Name ?? "No playlist"}" : _collectionMode != 0 ? $"{count} tracks · {SelectedGroup ?? "No collection"}" : $"{count} of {_tracks.Count} tracks";
        EmptyLabel.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (!_queueMode) PlaySelectedButton.IsEnabled = count > 0;
        SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }
    private void Search_Changed(object sender, TextChangedEventArgs e) => RefreshFilter();
    private void Favorites_Changed(object sender, RoutedEventArgs e) { if (!_initialized) return; RefreshFilter(); UpdateNavigation(); }
    private void Favorite_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: MusicTrack track }) { _favorite(track); if (FavoritesOnly.IsChecked == true) RefreshFilter(); }
    }
    private void Track_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source)
        {
            for (var node = source; node != null; node = node is System.Windows.Media.Visual || node is System.Windows.Media.Media3D.Visual3D ? System.Windows.Media.VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
                if (node is Button) return;
        }
        if (sender is ListBoxItem { DataContext: MusicTrack track })
        {
            if (_queueMode) PlayQueueSelection(); else _play(track.Index, PlaybackCollection);
            e.Handled = true;
        }
    }
    private void PlaySelected_Click(object sender, RoutedEventArgs e) => PlaySelected();
    private void TrackList_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { PlaySelected(); e.Handled = true; } }
    private void PlaySelected()
    {
        if (_queueMode) { PlayQueueSelection(); return; }
        if ((TrackList.SelectedItem as MusicTrack ?? TrackList.Items.OfType<MusicTrack>().FirstOrDefault()) is MusicTrack track) _play(track.Index, PlaybackCollection);
    }
    private void Queue_Changed(object? sender, NotifyCollectionChangedEventArgs e) => RefreshQueue();
    private void RefreshQueue()
    {
        QueueTab.Content = $"Queue · {_queue.Count}";
        QueueEmpty.Visibility = _queue.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ClearQueueButton.IsEnabled = _queue.Count > 0;
        if (_queueMode)
        {
            CountLabel.Text = $"{_queue.Count} queued tracks";
            PlaySelectedButton.IsEnabled = _queue.Count > 0;
        }
    }
    private void SetQueueMode(bool enabled, bool playlists = false)
    {
        if (!_initialized) return;
        FavoritesOnly.IsChecked = false;
        _collectionMode = 0; GroupPanel.Visibility = Visibility.Collapsed;
        _queueMode = enabled;
        _playlistMode = !enabled && playlists;
        PlaylistPanel.Visibility = _playlistMode ? Visibility.Visible : Visibility.Collapsed;
        AddPlaylistButton.Visibility = _playlistMode ? Visibility.Collapsed : Visibility.Visible;
        if (!enabled) SetTrackSource();
        TrackList.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
        QueuePanel.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        LibraryTools.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
        QueueTools.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        SearchPanel.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
        ColumnHeader.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
        EmptyLabel.Visibility = Visibility.Collapsed;
        PlaySelectedButton.Content = enabled ? "Play queued" : "Play selected";
        if (enabled) RefreshQueue(); else RefreshFilter();
        SortButton.IsEnabled = !_playlistMode;
        UpdateNavigation(); AnimatePage();
    }
    private void LibraryTab_Click(object sender, RoutedEventArgs e) => SetQueueMode(false);
    private void QueueTab_Click(object sender, RoutedEventArgs e) => SetQueueMode(true);
    private void QueueNext_Click(object sender, RoutedEventArgs e) => Enqueue(true);
    private void QueueAdd_Click(object sender, RoutedEventArgs e) => Enqueue(false);
    private void Enqueue(bool next)
    {
        if (TrackList.SelectedItem is not MusicTrack track) return;
        if (next) _queue.Insert(0, track); else _queue.Add(track);
        _saveQueue();
    }
    private void QueueUp_Click(object sender, RoutedEventArgs e) => MoveQueue(-1);
    private void QueueDown_Click(object sender, RoutedEventArgs e) => MoveQueue(1);
    private void MoveQueue(int delta)
    {
        int index = QueueList.SelectedIndex, target = index + delta;
        if (index < 0 || target < 0 || target >= _queue.Count) return;
        _queue.Move(index, target);
        QueueList.SelectedIndex = target;
        _saveQueue();
    }
    private void QueueRemove_Click(object sender, RoutedEventArgs e)
    {
        int index = QueueList.SelectedIndex;
        if (index < 0) return;
        _queue.RemoveAt(index);
        QueueList.SelectedIndex = Math.Min(index, _queue.Count - 1);
        _saveQueue();
    }
    private void ClearQueue_Click(object sender, RoutedEventArgs e)
    {
        _queue.Clear();
        _saveQueue();
    }
    private void PlayQueueSelection()
    {
        if (_queue.Count == 0) return;
        int index = Math.Max(0, QueueList.SelectedIndex);
        var track = _queue[index];
        _queue.RemoveAt(index);
        _saveQueue();
        _playQueued(track.Index);
    }
    private void PlaylistTab_Click(object sender, RoutedEventArgs e) => SetQueueMode(false, true);
    private void SetTrackSource()
    {
        var byPath = _tracks.ToDictionary(t => t.FilePath, StringComparer.OrdinalIgnoreCase);
        IEnumerable<MusicTrack> source = _tracks;
        if (_playlistMode)
            source = SelectedPlaylist?.Tracks.Where(byPath.ContainsKey).Select(path => byPath[path]).ToList() ?? new List<MusicTrack>();
        TrackList.ItemsSource = source.ToList();
        _view = CollectionViewSource.GetDefaultView(TrackList.ItemsSource);
        _view.Filter = Matches;
        if (_playlistMode) _sortMode = 0;
        ApplySort();
        RefreshFilter();
        UpdateNavigation();
    }
    private void Playlist_Changed(object sender, SelectionChangedEventArgs e)
    { if (_initialized && _playlistMode) SetTrackSource(); }
    private void PersistPlaylists()
    {
        PlaylistEmpty.Visibility = _playlistItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _savePlaylists();
        if (_playlistMode) SetTrackSource();
    }
    private string? AskPlaylistName(string initial, MusicPlaylist? existing = null)
    {
        var input = new TextBox { Text = initial, MaxLength = 80, Padding = new Thickness(9), Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(42,42,42)), Foreground = System.Windows.Media.Brushes.White, CaretBrush = System.Windows.Media.Brushes.White };
        var error = new TextBlock { Foreground = System.Windows.Media.Brushes.LightGray, Margin = new Thickness(0,8,0,4) };
        var ok = new Button { Content = "Save", IsDefault = true, Padding = new Thickness(10), Margin = new Thickness(0,8,0,0) };
        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = "Playlist name", Foreground = System.Windows.Media.Brushes.White, Margin = new Thickness(0,0,0,10) });
        panel.Children.Add(input); panel.Children.Add(error); panel.Children.Add(ok);
        var dialog = new Window { Owner = this, Title = "Lunar · Playlist", Width = 360, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, Background = Background, Content = panel };
        ok.Style = (Style)Resources[typeof(Button)];
        var cancel = new Button { Content = "Cancel", IsCancel = true, Padding = new Thickness(10), Margin = new Thickness(0,6,0,0), Style = (Style)Resources[typeof(Button)] };
        panel.Children.Add(cancel);
        dialog.WindowStyle = WindowStyle.None;
        ok.Click += (_, _) => {
            string name = input.Text.Trim();
            if (name.Length == 0 || _playlists.Any(p => p != existing && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
            { error.Text = "Choose a unique, non-empty name."; return; }
            dialog.DialogResult = true;
        };
        dialog.Loaded += (_, _) => { input.Focus(); input.SelectAll(); };
        return dialog.ShowDialog() == true ? input.Text.Trim() : null;
    }
    private MusicPlaylist? CreatePlaylist()
    {
        string? name = AskPlaylistName("");
        if (name == null) return null;
        var playlist = new MusicPlaylist { Name = name };
        _playlists.Add(playlist); _playlistItems.Add(playlist);
        PlaylistList.SelectedItem = playlist;
        PersistPlaylists();
        return playlist;
    }
    private void NewPlaylist_Click(object sender, RoutedEventArgs e) => CreatePlaylist();
    private void RenamePlaylist_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedPlaylist is not MusicPlaylist playlist) return;
        string? name = AskPlaylistName(playlist.Name, playlist);
        if (name == null) return;
        playlist.Name = name; PersistPlaylists();
    }
    private void DeletePlaylist_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedPlaylist is not MusicPlaylist playlist) return;
        if (MessageBox.Show(this, $"Delete playlist ‘{playlist.Name}’? Audio files will not be deleted.", "Lunar · Playlist", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _playlists.Remove(playlist); _playlistItems.Remove(playlist);
        PlaylistList.SelectedIndex = _playlistItems.Count > 0 ? 0 : -1;
        PersistPlaylists();
    }
    private void AddPlaylist_Click(object sender, RoutedEventArgs e)
    {
        if (TrackList.SelectedItem is not MusicTrack track) return;
        var menu = CreateLunarMenu(AddPlaylistButton);
        foreach (var playlist in _playlists)
        {
            var item = CreateLunarMenuItem(playlist.Name, !playlist.Tracks.Contains(track.FilePath, StringComparer.OrdinalIgnoreCase), "playlist");
            item.Click += (_, _) => AddTrack(playlist, track);
            menu.Items.Add(item);
        }
        if (_playlists.Count > 0) menu.Items.Add(CreateLunarMenuSeparator());
        var create = CreateLunarMenuItem("+ New playlist");
        create.Click += (_, _) => { var playlist = CreatePlaylist(); if (playlist != null) AddTrack(playlist, track); };
        menu.Items.Add(create);
        menu.IsOpen = true;
    }
    private void AddTrack(MusicPlaylist playlist, MusicTrack track)
    {
        if (!playlist.Tracks.Contains(track.FilePath, StringComparer.OrdinalIgnoreCase)) playlist.Tracks.Add(track.FilePath);
        playlist.Notify(); PersistPlaylists();
    }
    private void PlayPlaylist_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedPlaylist is not MusicPlaylist playlist) return;
        var byPath = _tracks.ToDictionary(t => t.FilePath, StringComparer.OrdinalIgnoreCase);
        var first = playlist.Tracks.FirstOrDefault(byPath.ContainsKey);
        if (first != null) _play(byPath[first].Index, playlist);
    }
    private void RemovePlaylistTrack_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedPlaylist is not MusicPlaylist playlist || TrackList.SelectedItem is not MusicTrack track) return;
        playlist.Tracks.RemoveAll(path => string.Equals(path, track.FilePath, StringComparison.OrdinalIgnoreCase));
        playlist.Notify(); PersistPlaylists();
    }
    private void PlaylistTrackUp_Click(object sender, RoutedEventArgs e) => MovePlaylistTrack(-1);
    private void PlaylistTrackDown_Click(object sender, RoutedEventArgs e) => MovePlaylistTrack(1);
    private void MovePlaylistTrack(int delta)
    {
        if (SelectedPlaylist is not MusicPlaylist playlist || TrackList.SelectedItem is not MusicTrack track) return;
        int i = playlist.Tracks.FindIndex(path => string.Equals(path, track.FilePath, StringComparison.OrdinalIgnoreCase));
        int j = i + delta;
        if (i < 0 || j < 0 || j >= playlist.Tracks.Count) return;
        (playlist.Tracks[i], playlist.Tracks[j]) = (playlist.Tracks[j], playlist.Tracks[i]);
        PersistPlaylists(); TrackList.SelectedItem = track;
    }
    private void Volume_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_initialized || _syncing) return;
        VolumeLabel.Text = $"{e.NewValue:0}%"; _volume(e.NewValue / 100);
    }
    public void UpdateNowPlaying(MusicTrack? track)
    {
        _nowTrack = track;
        NowPlayingLabel.Text = TransportTitle.Text = track?.Title ?? "No track selected";
        NowArtist.Text = TransportArtist.Text = track?.Artist ?? "";
        NowAlbum.Text = track?.Album ?? "";
        NowFavorite.IsEnabled = track != null;
        EnsureLyrics();
        SyncPlayback();
    }
}
