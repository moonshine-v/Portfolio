using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Lunar;

public sealed class ListeningEntry
{
    public string FilePath { get; set; } = "";
    public string Title { get; set; } = "";
    public string Artist { get; set; } = "";
    public DateTimeOffset Started { get; set; }
    public double Seconds { get; set; }
    public double Threshold { get; set; } = 30;
    public bool Counted => Seconds >= Threshold;
}

internal sealed class ListeningHistory
{
    private static readonly string FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lunar", "history.json");
    private readonly List<ListeningEntry> _entries = new();
    private ListeningEntry? _active;
    private double? _position;
    private long _stamp;
    private long _lastSave = Stopwatch.GetTimestamp();
    private bool _dirty;
    public string? Error { get; private set; }
    public ListeningHistory()
    {
        try { if (File.Exists(FileName)) _entries = JsonSerializer.Deserialize<List<ListeningEntry>>(File.ReadAllText(FileName)) ?? new(); }
        catch (Exception ex) { Error = "History could not be read: " + ex.Message; }
    }
    public void Begin(MusicTrack track, double duration)
    {
        End();
        _active = new ListeningEntry { FilePath = track.FilePath, Title = track.Title, Artist = track.Artist, Started = DateTimeOffset.Now, Threshold = duration > 0 ? Math.Min(30, duration / 2) : 30 };
    }
    public void ResetSample() { _position = null; }
    public void Sample(double position)
    {
        if (_active == null) return;
        long now = Stopwatch.GetTimestamp();
        if (_position is double old)
        {
            double elapsed = Stopwatch.GetElapsedTime(_stamp, now).TotalSeconds;
            double moved = position - old;
            if (elapsed > 0 && elapsed <= 3 && moved > 0 && moved <= elapsed + 0.6)
            {
                _active.Seconds += Math.Min(elapsed, moved);
                _dirty = true;
                if (_active.Seconds >= 1 && !_entries.Contains(_active)) _entries.Add(_active);
            }
        }
        _position = position;
        _stamp = now;
        if (Stopwatch.GetElapsedTime(_lastSave, now).TotalSeconds >= 15) Save();
    }
    public void End() { _active = null; ResetSample(); Save(); }
    public List<ListeningEntry> Snapshot() => _entries.ToList();
    private void Save()
    {
        _lastSave = Stopwatch.GetTimestamp();
        if (!_dirty || Error != null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FileName)!);
            File.WriteAllText(FileName + ".tmp", JsonSerializer.Serialize(_entries.Where(e => e.Seconds >= 1).ToList()));
            File.Move(FileName + ".tmp", FileName, true);
            _dirty = false;
        }
        catch (Exception ex) { Debug.WriteLine(ex); }
    }
}
