using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace Lunar;

public partial class LibraryWindow
{
    private string? _lyricsKey;
    private List<TrackAssets.Line> _lyricLines = new();
    private readonly List<TextBlock> _lyricBlocks = new();
    private int _lyricActive = -2;
    private bool _lyricsExpanded;
    private double _lyricOffset;
    public event Action<MusicTrack>? LyricsRetryRequested;
    private void EnsureLyrics()
    {
        if (LyricsLines == null) return;
        var key = _nowTrack == null ? null : TrackAssets.For(_nowTrack).Key;
        if (_lyricsKey != key) RefreshLyrics();
    }
    public void RefreshLyrics()
    {
        if (LyricsLines == null) return;
        _lyricsKey = _nowTrack == null ? null : TrackAssets.For(_nowTrack).Key;
        LyricsLines.Children.Clear(); _lyricBlocks.Clear(); _lyricLines.Clear(); _lyricActive = -2;
        if (_nowTrack == null) { LyricsStatus.Text = "No track selected"; LyricTimingPanel.Visibility = Visibility.Collapsed; return; }
        var q = TrackAssets.For(_nowTrack);
        _lyricOffset = TrackAssets.ReadOffset(q);
        LyricOffsetLabel.Text = $"{_lyricOffset:+0.0;-0.0;0.0} s";
        LyricTimingPanel.Visibility = Visibility.Collapsed;
        NowCoverFrame.ToolTip = MusicTrack.HasCustomCover(q.Path) ? "Custom cover" : TrackAssets.CoverSource(q) ?? (TrackAssets.MissingCover(q) ? "No matching official artwork · embedded cover or placeholder" : "Looking for official artwork · embedded cover or placeholder");
        var data = TrackAssets.ReadLyrics(q);
        if (data == null) { LyricsStatus.Text = TrackAssets.MissingLyrics(q) ? "No matching lyrics · retry or import LRC" : "Looking for lyrics when online…"; return; }
        _lyricLines = TrackAssets.Parse(data.Synced);
        if (data.Instrumental) { LyricsStatus.Text = "Instrumental · " + data.Source; return; }
        LyricsStatus.Text = (_lyricLines.Count > 0 ? "Synced · " : "Plain text · no timestamps · ") + data.Source + " · Offline";
        if (_lyricLines.Count == 0)
        {
            var block = MakeLyric(!string.IsNullOrWhiteSpace(data.Plain) ? data.Plain : data.Synced ?? "No lyrics");
            block.SetResourceReference(TextBlock.ForegroundProperty,"ToneF5F5F5"); LyricsLines.Children.Add(block);
        }
        else foreach (var line in _lyricLines)
        {
            var b = MakeLyric(line.Text.Length == 0 ? "♪" : line.Text); b.Cursor = Cursors.Hand;
            b.MouseLeftButtonUp += (_, _) => { if (_readPlayback?.Invoke().Ready == true) _seek?.Invoke(Math.Max(0, line.Seconds + _lyricOffset)); };
            _lyricBlocks.Add(b); LyricsLines.Children.Add(b);
        }
        LyricTimingPanel.Visibility = _lyricLines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        LyricsScroll.ScrollToTop();
        if (_readPlayback != null) UpdateLyricPosition(_readPlayback().Position);
    }
    private static TextBlock MakeLyric(string text)
    {
        var b = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 15, Margin = new Thickness(0,0,8,12), FontWeight = FontWeights.Medium };
        b.SetResourceReference(TextBlock.ForegroundProperty,"ToneAAAAAA"); return b;
    }
    private void UpdateLyricPosition(double seconds)
    {
        if (_lyricLines.Count == 0) return;
        seconds -= _lyricOffset;
        int lo = 0, hi = _lyricLines.Count;
        while (lo < hi) { int mid = lo + (hi-lo)/2; if (_lyricLines[mid].Seconds <= seconds) lo = mid+1; else hi = mid; }
        int index = lo-1; if (index == _lyricActive) return;
        if (_lyricActive >= 0 && _lyricActive < _lyricBlocks.Count)
        { var old = _lyricBlocks[_lyricActive]; old.SetResourceReference(TextBlock.ForegroundProperty,"ToneAAAAAA"); old.FontWeight = FontWeights.Medium; }
        _lyricActive = index;
        if (index < 0) { LyricsScroll.ScrollToTop(); return; }
        var active = _lyricBlocks[index]; active.SetResourceReference(TextBlock.ForegroundProperty,"ToneD6E4CC"); active.FontWeight = FontWeights.Bold;
        active.BringIntoView();
    }
    private void AdjustLyrics_Click(object sender, RoutedEventArgs e)
    {
        if (_nowTrack == null || _lyricLines.Count == 0 || sender is not Button b || b.Tag is not string command) return;
        _lyricOffset = command == "reset" ? 0 : Math.Clamp(_lyricOffset + (command == "later" ? .5 : -.5),-30,30);
        try { TrackAssets.SetOffset(TrackAssets.For(_nowTrack),_lyricOffset); }
        catch { LyricsStatus.Text = "Unable to save lyric offset"; }
        LyricOffsetLabel.Text = $"{_lyricOffset:+0.0;-0.0;0.0} s";
        if (_readPlayback != null) UpdateLyricPosition(_readPlayback().Position);
    }
    private void ExpandLyrics_Click(object sender, RoutedEventArgs e)
    {
        _lyricsExpanded = !_lyricsExpanded;
        NowCoverFrame.Visibility = _lyricsExpanded ? Visibility.Collapsed : Visibility.Visible;
        ExpandLyrics.Content = _lyricsExpanded ? "Show cover" : "Expand lyrics";
        if (_lyricActive >= 0 && _lyricActive < _lyricBlocks.Count) _lyricBlocks[_lyricActive].BringIntoView();
    }
    private void ImportLyrics_Click(object sender, RoutedEventArgs e)
    {
        if (_nowTrack == null) return;
        var dialog = new OpenFileDialog { Filter = "Lyrics (*.lrc;*.txt)|*.lrc;*.txt", Title = "Import lyrics" };
        if (dialog.ShowDialog(this) != true) return;
        try { TrackAssets.ImportLyrics(TrackAssets.For(_nowTrack),dialog.FileName); RefreshLyrics(); }
        catch (Exception) { LyricsStatus.Text = "Unable to import lyrics"; }
    }
    private void RetryLyrics_Click(object sender, RoutedEventArgs e)
    {
        if (_nowTrack == null) return;
        LyricsRetryRequested?.Invoke(_nowTrack); RefreshLyrics();
    }
}
