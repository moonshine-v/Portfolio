using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Media;
using Windows.Storage.Streams;

namespace Lunar;

public partial class MainWindow
{
    private double _pendingResume;
    private bool _restorePaused, _skipResumeCapture;
    private DateTime _lastResumeSave = DateTime.MinValue;
    private SystemMediaTransportControls? _systemMedia;
    private string _publishedMedia = "";
    private string? _systemCover;
    private string ResumePath { get => _telegramActive ? _prefs.TelegramResumePath : _prefs.LocalResumePath; set { if (_telegramActive) _prefs.TelegramResumePath = value; else _prefs.LocalResumePath = value; } }
    private double ResumeSeconds { get => _telegramActive ? _prefs.TelegramResumeSeconds : _prefs.LocalResumeSeconds; set { if (_telegramActive) _prefs.TelegramResumeSeconds = value; else _prefs.LocalResumeSeconds = value; } }
    private void InitializeFinishFeatures() { _prefs.HiddenDuplicatePaths ??= new(); }
    private void CaptureResume()
    {
        if (_skipResumeCapture || !_prefs.ResumePosition || !_ready || _index < 0 || _index >= _tracks.Count) return;
        ResumePath = _tracks[_index]; ResumeSeconds = Math.Max(0, _player.Position.TotalSeconds);
    }
    private void PeriodicResumeSave()
    {
        if ((DateTime.UtcNow - _lastResumeSave).TotalSeconds < 5) return;
        _lastResumeSave = DateTime.UtcNow; CaptureResume(); SaveSettings(); UpdateSystemMedia();
    }
    private void PrepareResume()
    {
        _pendingResume = _prefs.ResumePosition && _index >= 0 && _index < _tracks.Count && string.Equals(_tracks[_index], ResumePath, StringComparison.OrdinalIgnoreCase) ? Math.Max(0, ResumeSeconds) : 0;
    }
    private void RestorePausedTrack()
    {
        if (_pendingResume <= 0 || _index < 0 || _index >= _tracks.Count) return;
        _restorePaused = true; _skipResumeCapture = true;
        try { PlayTrack(_index); } finally { _restorePaused = false; _skipResumeCapture = false; }
    }
    private void ApplyPendingResume()
    {
        if (_pendingResume <= 0) return;
        var seconds = Math.Clamp(_pendingResume, 0, Math.Max(0, _player.NaturalDuration.TimeSpan.TotalSeconds - 1));
        _pendingResume = 0; _player.Position = TimeSpan.FromSeconds(seconds);
        _updating = true; ProgressSlider.Value = seconds; CurrentTimeText.Text = FormatTime(_player.Position); _updating = false;
    }
    private void ClearResumeForCurrent()
    {
        ResumePath = ""; ResumeSeconds = 0; _skipResumeCapture = true;
        // Next track is opened synchronously from MediaEnded; skip recording its predecessor's end position.
        Dispatcher.BeginInvoke(new Action(() => _skipResumeCapture = false)); SaveSettings();
    }
    private void RefreshCurrentCover()
    {
        if (_index >= 0 && _index < _tracks.Count) _ = UpdateCoverAsync(_tracks[_index]);
    }
    private bool HiddenInLibrary(MusicTrack t) => _prefs.HideDuplicates && _prefs.HiddenDuplicatePaths.Contains(t.FilePath, StringComparer.OrdinalIgnoreCase);
    private int RelativeVisible(int delta, bool shuffle)
    {
        var choices = _library.Where(t => !HiddenInLibrary(t)).Select(t => t.Index).ToList();
        if (choices.Count == 0) return (_index + delta + _tracks.Count) % _tracks.Count;
        if (shuffle && choices.Count > 1) { var others = choices.Where(i => i != _index).ToList(); return others[Random.Shared.Next(others.Count)]; }
        return delta > 0 ? choices.FirstOrDefault(i => i > _index, choices[0]) : choices.LastOrDefault(i => i < _index, choices[^1]);
    }
    private async Task<(long Total, long Reclaimable, int Count)> CacheInfoAsync()
    {
        var keep = CacheKeepPaths();
        return await Task.Run(() => InspectCache(keep, false));
    }
    private async Task<(long Total, long Reclaimable, int Count)> CleanCacheAsync()
    {
        if (_telegramBusy || _loading) throw new InvalidOperationException("Wait for the current sync to finish.");
        _telegramBusy = true;
        try { var keep = CacheKeepPaths(); return await Task.Run(() => InspectCache(keep, true)); }
        finally { _telegramBusy = false; }
    }
    private HashSet<string> CacheKeepPaths()
    {
        var catalog = TelegramMusicService.ReadCatalog() ?? throw new InvalidOperationException("No readable Telegram catalog. Cache cleanup disabled.");
        var keep = new HashSet<string>(catalog.Tracks.Select(e => Path.GetFullPath(TelegramMusicService.TrackPath(catalog.ChannelId, e))), StringComparer.OrdinalIgnoreCase);
        foreach (var path in _tracks.Concat(_prefs.Favorites ?? new()).Concat(_prefs.Queue ?? new()).Concat(_prefs.TelegramQueue ?? new()).Concat(_prefs.Playlists.SelectMany(p => p.Tracks)).Append(_prefs.LastTrack).Append(_prefs.TelegramLastTrack).Append(_prefs.TelegramResumePath).Append(_prefs.LocalResumePath))
            if (!string.IsNullOrWhiteSpace(path)) keep.Add(Path.GetFullPath(path));
        return keep;
    }
    private static (long Total, long Reclaimable, int Count) InspectCache(HashSet<string> keep, bool clean)
    {
        string root = Path.Combine(TelegramMusicService.Root, "Cache"); long total = 0, reclaimable = 0; int count = 0;
        if (!Directory.Exists(root)) return (0,0,0);
        foreach (var file in Directory.EnumerateFiles(root, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System }))
        {
            if (!Formats.Contains(Path.GetExtension(file))) continue;
            try { long size = new FileInfo(file).Length; total += size;
                if (keep.Contains(Path.GetFullPath(file))) continue;
                reclaimable += size; count++;
                if (clean) File.Delete(file);
            } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        return (total,reclaimable,count);
    }
    private void ConfigureSystemMedia()
    {
        ReleaseSystemMedia();
        if (_prefs.SystemMedia && _widgetHandle != IntPtr.Zero)
        {
            try
            {
                var media = SystemMediaTransportControlsInterop.GetForWindow(_widgetHandle);
                media.IsEnabled = true; media.IsPlayEnabled = media.IsPauseEnabled = media.IsNextEnabled = media.IsPreviousEnabled = true;
                media.ButtonPressed += SystemMediaButtonPressed;
                _systemMedia = media; _publishedMedia = ""; UpdateSystemMedia();
                if (_index >= 0 && _index < _tracks.Count && CoverArt.Background is ImageBrush { ImageSource: BitmapSource bitmap }) UpdateSystemMediaCover(bitmap, _tracks[_index]);
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex.Message); ReleaseSystemMedia(); }
        }
        ConfigureMediaKeys(); _libraryWindow?.SetMediaKeysStatus(MediaKeysStatus);
    }
    private void ReleaseSystemMedia()
    {
        var media = _systemMedia; _systemMedia = null; _publishedMedia = "";
        if (media == null) return;
        try { media.ButtonPressed -= SystemMediaButtonPressed; media.PlaybackStatus = MediaPlaybackStatus.Closed; media.IsEnabled = false; media.DisplayUpdater.ClearAll(); media.DisplayUpdater.Update(); } catch { }
    }
    private void SystemMediaButtonPressed(SystemMediaTransportControls sender, SystemMediaTransportControlsButtonPressedEventArgs args)
    {
        var button = args.Button;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_closing || _tracks.Count == 0 || _loading || !ReferenceEquals(sender, _systemMedia)) return;
            switch (button)
            {
                case SystemMediaTransportControlsButton.Play: if (!_playing) Play_Click(this, new RoutedEventArgs()); break;
                case SystemMediaTransportControlsButton.Pause: if (_playing) Play_Click(this, new RoutedEventArgs()); break;
                case SystemMediaTransportControlsButton.Next: PlayNext(); break;
                case SystemMediaTransportControlsButton.Previous: Previous_Click(this, new RoutedEventArgs()); break;
            }
        }));
    }
    private void UpdateSystemMedia()
    {
        var media = _systemMedia; if (media == null || _closing) return;
        try
        {
            var t = _index >= 0 && _index < _library.Count ? _library[_index] : null;
            if (t == null) { media.PlaybackStatus = MediaPlaybackStatus.Closed; return; }
            string key = t.FilePath + "\n" + t.Title + "\n" + t.Artist + "\n" + t.Album;
            if (_publishedMedia != key)
            {
                var info = media.DisplayUpdater; info.ClearAll(); info.Type = MediaPlaybackType.Music;
                info.MusicProperties.Title = t.Title; info.MusicProperties.Artist = t.Artist; info.MusicProperties.AlbumTitle = t.Album; info.Update(); _publishedMedia = key;
            }
            media.PlaybackStatus = _playing ? MediaPlaybackStatus.Playing : MediaPlaybackStatus.Paused;
            if (_ready && _player.NaturalDuration.HasTimeSpan)
            {
                var duration = _player.NaturalDuration.TimeSpan;
                media.UpdateTimelineProperties(new SystemMediaTransportControlsTimelineProperties { StartTime = TimeSpan.Zero, EndTime = duration, MinSeekTime = TimeSpan.Zero, MaxSeekTime = duration, Position = _player.Position });
            }
        } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex.Message); }
    }
    private void ClearSystemMediaCover()
    {
        try { if (_systemMedia != null) { _systemMedia.DisplayUpdater.Thumbnail = null; _systemMedia.DisplayUpdater.Update(); } } catch { }
    }
    private async void UpdateSystemMediaCover(BitmapSource image, string path)
    {
        var media = _systemMedia; if (media == null || _index < 0 || _index >= _tracks.Count || !string.Equals(path, _tracks[_index], StringComparison.OrdinalIgnoreCase)) return;
        try
        {
            string dir = Path.Combine(Path.GetDirectoryName(SettingsPath)!, "Covers", "System"); Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".png");
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image)); using (var stream = File.Create(file)) encoder.Save(stream);
            var storageFile = await Windows.Storage.StorageFile.GetFileFromPathAsync(file);
            if (_closing || !ReferenceEquals(media, _systemMedia) || _index < 0 || _index >= _tracks.Count || !string.Equals(path, _tracks[_index], StringComparison.OrdinalIgnoreCase) || !ReferenceEquals((CoverArt.Background as ImageBrush)?.ImageSource, image)) { try { File.Delete(file); } catch { } return; }
            media.DisplayUpdater.Thumbnail = RandomAccessStreamReference.CreateFromFile(storageFile); media.DisplayUpdater.Update();
            var previous = _systemCover; _systemCover = file; if (previous != null) { try { File.Delete(previous); } catch { } }
        } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex.Message); }
    }
}
