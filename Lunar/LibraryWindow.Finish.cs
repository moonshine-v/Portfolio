using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Controls.Primitives;
using Microsoft.Win32;

namespace Lunar;

public partial class LibraryWindow
{
    private MainWindow.Preferences? _finishPrefs;
    private Action? _finishSave, _systemMediaChanged, _coverChanged;
    private Func<Task<(long Total, long Reclaimable, int Count)>>? _cacheInfo, _cacheClean;
    private Func<bool>? _busy;
    private bool _scanningDuplicates;
    private string[] _knownArtists = Array.Empty<string>();
    private readonly Dictionary<string, string> _hashes = new(StringComparer.OrdinalIgnoreCase);
    public void ConnectFinishFeatures(MainWindow.Preferences prefs, Action save,
        Func<Task<(long Total, long Reclaimable, int Count)>> cacheInfo,
        Func<Task<(long Total, long Reclaimable, int Count)>> cacheClean,
        Action mediaChanged, Action coverChanged, Func<bool> busy)
    {
        _finishPrefs = prefs; _finishSave = save; _cacheInfo = cacheInfo; _cacheClean = cacheClean;
        _systemMediaChanged = mediaChanged; _coverChanged = coverChanged; _busy = busy;
        ApplyLibraryTheme();
        TrackList.ContextMenu = CreateLunarMenu();
        RefreshFilter();
        if (prefs.HideDuplicates) _ = ScanDuplicatesAsync(false);
    }
    private bool IsHiddenDuplicate(MusicTrack t) => _finishPrefs?.HideDuplicates == true && _finishPrefs.HiddenDuplicatePaths.Contains(t.FilePath, StringComparer.OrdinalIgnoreCase);
    private IEnumerable<string> GroupArtists(MusicTrack track)
    {
        foreach (var artist in track.ArtistNames)
        {
            // Some Telegram tags contain several artists with no delimiter. Split only
            // if the entire text can be explained by independently known names.
            var rest = artist.Trim(); var parts = new List<string>();
            while (rest.Length > 0)
            {
                var known = _knownArtists.FirstOrDefault(n => !n.Equals(artist, StringComparison.OrdinalIgnoreCase) &&
                    (rest.Equals(n, StringComparison.OrdinalIgnoreCase) || rest.StartsWith(n + " ", StringComparison.OrdinalIgnoreCase)));
                if (known == null) break;
                parts.Add(known); rest = rest[known.Length..].TrimStart();
            }
            if (rest.Length == 0 && parts.Count > 1) { foreach (var part in parts) yield return part; }
            else yield return artist;
        }
    }
    private void RebuildKnownArtists() => _knownArtists = _tracks.SelectMany(t => t.ArtistNames).Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(x => x.Length).ToArray();
    private async Task ScanDuplicatesAsync(bool showResult, Action<string>? report = null)
    {
        if (_finishPrefs == null || _scanningDuplicates) { report?.Invoke("A scan is already in progress."); return; }
        _scanningDuplicates = true;
        bool rescan = false;
        try
        {
            var paths = _tracks.Select(t => t.FilePath).ToArray();
            var old = new Dictionary<string, string>(_hashes, StringComparer.OrdinalIgnoreCase);
            var result = await Task.Run(() =>
            {
                var hidden = new List<string>(); var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var sizes = new Dictionary<long, List<string>>();
                foreach (var path in paths) try { var info = new FileInfo(path); if (!info.Exists) continue; if (!sizes.TryGetValue(info.Length, out var group)) sizes[info.Length] = group = new(); group.Add(path); } catch { }
                foreach (var group in sizes.Values.Where(g => g.Count > 1))
                {
                    var seen = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var path in group) try
                    {
                        var info = new FileInfo(path); string key = path + "|" + info.Length + "|" + info.LastWriteTimeUtc.Ticks;
                        if (!old.TryGetValue(key, out var hash)) { using var stream = File.OpenRead(path); hash = Convert.ToHexString(SHA256.HashData(stream)); }
                        hashes[key] = hash; if (!seen.Add(hash)) hidden.Add(path);
                    } catch { }
                }
                return (hidden, hashes);
            });
            if (!paths.SequenceEqual(_tracks.Select(t => t.FilePath), StringComparer.OrdinalIgnoreCase)) { rescan = true; report?.Invoke("Library changed during scan. Scan again to refresh the result."); return; }
            _hashes.Clear(); foreach (var pair in result.hashes) _hashes[pair.Key] = pair.Value;
            // Keep duplicate paths belonging to the other source; only replace this source's result.
            var source = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase);
            _finishPrefs.HiddenDuplicatePaths = _finishPrefs.HiddenDuplicatePaths.Where(x => !source.Contains(x)).Concat(result.hidden).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            _finishSave?.Invoke(); RefreshFilter(); RebuildGroups();
            if (report != null) report(result.hidden.Count == 0 ? "No identical files found." : $"{result.hidden.Count} identical file(s) found. No files deleted.");
            else if (showResult) MessageBox.Show(this, $"{result.hidden.Count} identical file(s) found. The first copy in original source order is kept in the library. No audio files or Telegram messages were deleted.", "Lunar · Duplicates");
        }
        catch (Exception ex) { if (report != null) report(ex.Message); else if (showResult) MessageBox.Show(this, ex.Message, "Lunar · Duplicates"); }
        finally { _scanningDuplicates = false; if (rescan && IsLoaded && _finishPrefs?.HideDuplicates == true) _ = ScanDuplicatesAsync(false); }
    }
    private string? PickImage()
    {
        var dialog = new OpenFileDialog { Title = "Choose cover art", Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.webp|All files|*.*" };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }
    private void TrackCover_Click(object sender, RoutedEventArgs e)
    {
        if (TrackList.SelectedItem is not MusicTrack track) return;
        var menu = CreateLunarMenu();
        MenuItem Add(string label, Action action) { var item = CreateLunarMenuItem(label); item.Click += (_, _) => action(); menu.Items.Add(item); return item; }
        Add("Choose image…", () => SetTrackCover(track, false));
        Add("Restore embedded cover", () => SetTrackCover(track, true)).IsEnabled = MusicTrack.HasCustomCover(track.FilePath);
        menu.PlacementTarget = sender as UIElement ?? TrackList; menu.Placement = PlacementMode.Bottom; menu.IsOpen = true;
    }
    private void SetTrackCover(MusicTrack track, bool reset)
    {
        try
        {
            if (reset) MusicTrack.ResetCustomCover(track.FilePath);
            else { var file = PickImage(); if (file == null) return; MusicTrack.SetCustomCover(track.FilePath, file); }
            if (track.IsCurrent) _coverChanged?.Invoke();
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Lunar · Cover"); }
    }
    private void PlaylistCover_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedPlaylist is not MusicPlaylist playlist) return;
        var menu = CreateLunarMenu(sender as UIElement);
        var set = CreateLunarMenuItem("Choose playlist cover…");
        set.Click += (_, _) => { try { var file = PickImage(); if (file == null) return; playlist.CoverPath = MusicTrack.ImportPlaylistCover(file); playlist.Notify(); PersistPlaylists(); } catch (Exception ex) { MessageBox.Show(this, ex.Message, "Lunar · Cover"); } };
        var clear = CreateLunarMenuItem("Remove custom cover", playlist.CoverPath != null);
        clear.Click += (_, _) => { playlist.CoverPath = null; playlist.Notify(); PersistPlaylists(); };
        menu.Items.Add(set); menu.Items.Add(clear); menu.IsOpen = true;
    }
    private void TrackRightClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source) return;
        var row = ItemsControl.ContainerFromElement(TrackList, source) as ListBoxItem;
        if (row != null) row.IsSelected = true;
    }
    private void TrackContextOpening(object sender, ContextMenuEventArgs e)
    {
        if (TrackList.SelectedItem is not MusicTrack track) { e.Handled = true; return; }
        var menu = TrackList.ContextMenu; menu.Items.Clear(); CopyMenuTheme(menu);
        void Add(string title, Action action, bool enabled = true) { var item = CreateLunarMenuItem(title, enabled); item.Click += (_, _) => action(); menu.Items.Add(item); }
        Add("Play", () => _play(track.Index, PlaybackCollection)); Add("Play next", () => Enqueue(true)); Add("Add to queue", () => Enqueue(false));
        Add(track.IsFavorite ? "Remove from favorites" : "Add to favorites", () => { _favorite(track); RefreshFilter(); });
        if (!_playlistMode) Add("Add to playlist…", () => AddPlaylist_Click(AddPlaylistButton, new RoutedEventArgs()));
        else Add("Remove from playlist", () => RemovePlaylistTrack_Click(this, new RoutedEventArgs()));
        menu.Items.Add(CreateLunarMenuSeparator());
        Add("Edit info…", () => EditInfo_Click(this, new RoutedEventArgs())); Add("Choose cover…", () => SetTrackCover(track, false));
        Add("Restore cover", () => SetTrackCover(track, true), MusicTrack.HasCustomCover(track.FilePath));
        Add("Copy title and artist", () => { try { Clipboard.SetText(track.Artist + " — " + track.Title); } catch { } });
    }
    private void ApplyLibraryTheme()
    {
        string theme = _finishPrefs?.LibraryTheme ?? "Sage";
        foreach (var key in Resources.Keys.OfType<string>().Where(k => k.StartsWith("Tone", StringComparison.Ordinal)).ToArray())
        {
            var original = (Color)ColorConverter.ConvertFromString("#" + key[4..]);
            var c = original;
            if (theme != "Sage")
            {
                int gray = (int)Math.Round(original.R * .25 + original.G * .55 + original.B * .20);
                bool accent = new[] { "ToneBCD0AE", "ToneD6E4CC", "Tone70836A", "ToneA2AE9B" }.Contains(key);
                if (theme == "Midnight") c = accent ? Color.FromRgb((byte)Math.Max(0,gray-20),(byte)Math.Min(255,gray+5),(byte)Math.Min(255,gray+28)) : Color.FromRgb((byte)Math.Max(0,gray-3),(byte)gray,(byte)Math.Min(255,gray+8));
                else c = Color.FromRgb((byte)gray,(byte)gray,(byte)gray);
            }
            Resources[key] = new SolidColorBrush(c);
        }
        UpdateNavigation();
    }
    private void FinishSettings_Click(object sender, RoutedEventArgs e)
    {
        if (_finishPrefs == null) return;
        var prefs = _finishPrefs;
        var dialog = new MusicSettingsWindow(this);
        dialog.SageTheme.IsChecked = prefs.LibraryTheme != "Graphite" && prefs.LibraryTheme != "Midnight";
        dialog.GraphiteTheme.IsChecked = prefs.LibraryTheme == "Graphite";
        dialog.MidnightTheme.IsChecked = prefs.LibraryTheme == "Midnight";
        dialog.ResumeSwitch.IsChecked = prefs.ResumePosition;
        dialog.SystemSwitch.IsChecked = prefs.SystemMedia;
        dialog.DuplicatesSwitch.IsChecked = prefs.HideDuplicates;
        void SetTheme(string name)
        {
            prefs.LibraryTheme = name; ApplyLibraryTheme(); dialog.ApplyTheme(this); _finishSave?.Invoke();
        }
        dialog.SageTheme.Checked += (_, _) => SetTheme("Sage");
        dialog.GraphiteTheme.Checked += (_, _) => SetTheme("Graphite");
        dialog.MidnightTheme.Checked += (_, _) => SetTheme("Midnight");
        dialog.ResumeSwitch.Click += (_, _) => { prefs.ResumePosition = dialog.ResumeSwitch.IsChecked == true; _finishSave?.Invoke(); };
        dialog.SystemSwitch.Click += (_, _) => { prefs.SystemMedia = dialog.SystemSwitch.IsChecked == true; _systemMediaChanged?.Invoke(); _finishSave?.Invoke(); };
        async Task Scan()
        {
            dialog.ScanButton.IsEnabled = false;
            dialog.ScanStatus.Text = "Comparing files…";
            try { await ScanDuplicatesAsync(false, message => dialog.ScanStatus.Text = message); }
            finally { dialog.ScanButton.IsEnabled = true; }
        }
        dialog.DuplicatesSwitch.Click += async (_, _) =>
        {
            prefs.HideDuplicates = dialog.DuplicatesSwitch.IsChecked == true;
            _finishSave?.Invoke(); RefreshFilter(); RebuildGroups();
            if (prefs.HideDuplicates && dialog.ScanButton.IsEnabled) await Scan();
        };
        dialog.ScanButton.Click += async (_, _) => await Scan();
        string Format(long size) => $"{size / 1048576d:0.0} MB";
        async Task RefreshCache()
        {
            dialog.CleanButton.IsEnabled = false;
            try
            {
                if (_cacheInfo == null) { dialog.CacheLabel.Text = "Cache information unavailable."; return; }
                var info = await _cacheInfo();
                dialog.CacheTotal.Text = Format(info.Total);
                dialog.CacheLabel.Text = $"Unused: {Format(info.Reclaimable)} · {info.Count} files";
                double used = info.Total == 0 ? 0 : Math.Clamp((info.Total - info.Reclaimable) / (double)info.Total, 0, 1);
                dialog.UsedColumn.Width = new GridLength(used, GridUnitType.Star);
                dialog.UnusedColumn.Width = new GridLength(1 - used, GridUnitType.Star);
                dialog.CleanButton.IsEnabled = info.Count > 0;
            }
            catch (Exception ex) { dialog.CacheLabel.Text = ex.Message; }
        }
        dialog.CleanButton.Click += (_, _) => { dialog.ConfirmPanel.Visibility = Visibility.Visible; dialog.CleanButton.IsEnabled = false; };
        dialog.CancelClean.Click += (_, _) => { dialog.ConfirmPanel.Visibility = Visibility.Collapsed; dialog.CleanButton.IsEnabled = true; };
        dialog.ConfirmClean.Click += async (_, _) =>
        {
            dialog.ConfirmPanel.Visibility = Visibility.Collapsed;
            if (_cacheClean == null || _busy?.Invoke() == true) { dialog.CacheLabel.Text = "Sync in progress. Try again afterwards."; dialog.CleanButton.IsEnabled = true; return; }
            try { dialog.CacheLabel.Text = "Cleaning unused files…"; await _cacheClean(); await RefreshCache(); }
            catch (Exception ex) { dialog.CacheLabel.Text = ex.Message; dialog.CleanButton.IsEnabled = true; }
        };
        dialog.Loaded += async (_, _) => await RefreshCache();
        dialog.ShowDialog();
    }
}
