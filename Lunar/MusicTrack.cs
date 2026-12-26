using System;
using System.ComponentModel;
using System.Collections.Generic;
using System.Text.Json;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

namespace Lunar;

public sealed partial class MusicTrack : INotifyPropertyChanged
{
    public string FilePath { get; }
    public string Title { get; private set; }
    public string Artist { get; private set; } = "Unknown artist";
    public string Album { get; private set; } = "";
    public TimeSpan Duration { get; private set; }
    public string DurationLabel => Duration <= TimeSpan.Zero ? "—" : Duration.TotalHours >= 1 ? Duration.ToString(@"h\:mm\:ss") : Duration.ToString(@"m\:ss");
    public int Index { get; set; }
    public string Number => (Index + 1).ToString("00");
    private bool _favorite, _current;
    public bool IsFavorite { get => _favorite; set { if (_favorite == value) return; _favorite = value; Changed(nameof(IsFavorite)); Changed(nameof(FavoriteGlyph)); } }
    public string FavoriteGlyph => IsFavorite ? "♥" : "♡";
    public bool IsCurrent { get => _current; set { if (_current == value) return; _current = value; Changed(nameof(IsCurrent)); Changed(nameof(RowMarker)); } }
    public string RowMarker => IsCurrent ? "♪" : Number;
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    public sealed record LocalInfo(string Title, string Artist, string Album);
    private static readonly object EditLock = new();
    private static readonly string EditsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lunar", "track-info.json");
    private static Dictionary<string, LocalInfo>? _edits;
    private LocalInfo? _original;
    private static Dictionary<string, LocalInfo> Edits
    {
        get
        {
            if (_edits != null) return _edits;
            var loaded = File.Exists(EditsPath) ? JsonSerializer.Deserialize<Dictionary<string, LocalInfo>>(File.ReadAllText(EditsPath)) : null;
            return _edits = new Dictionary<string, LocalInfo>(loaded ?? new(), StringComparer.OrdinalIgnoreCase);
        }
    }
    private void ApplyInfo(LocalInfo info)
    {
        Title = info.Title; Artist = string.IsNullOrWhiteSpace(info.Artist) ? "Unknown artist" : info.Artist; Album = info.Album;
        Changed(nameof(Title)); Changed(nameof(Artist)); Changed(nameof(Album));
    }
    public void SaveLocalInfo(string title, string artist, string album) => PersistInfo(new LocalInfo(title, artist, album));
    public void ResetLocalInfo() => PersistInfo(null);
    private void PersistInfo(LocalInfo? info)
    {
        lock (EditLock)
        {
            var updated = new Dictionary<string, LocalInfo>(Edits, StringComparer.OrdinalIgnoreCase);
            if (info == null) updated.Remove(FilePath); else updated[FilePath] = info;
            Directory.CreateDirectory(Path.GetDirectoryName(EditsPath)!);
            string temp = EditsPath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(updated, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, EditsPath, true);
            _edits = updated;
        }
        ApplyInfo(info ?? _original ?? new LocalInfo(Path.GetFileNameWithoutExtension(FilePath), "Unknown artist", ""));
    }
    public void UpdateDuration(TimeSpan duration)
    { if (duration > TimeSpan.Zero && Duration != duration) { Duration = duration; Changed(nameof(Duration)); Changed(nameof(DurationLabel)); } }
    private MusicTrack(string path) { FilePath = path; Title = Path.GetFileNameWithoutExtension(path); }

    // Normalize display metadata only. Never write changes to the audio file.
    private static string CleanSpacing(string? value) =>
        Regex.Replace(value ?? "", @"\s+", " ").Trim();

    private static string[] CleanArtists(IEnumerable<string> values) => values
        .SelectMany(value => SplitArtists(value ?? ""))
        .Select(value => CleanSpacing(RemovePromo(value)))
        .Select(value => { var parts = Regex.Split(value, @"\s+(?:&|—|–|-)\s+"); return parts.Length > 1 && parts.All(x => x.Equals(parts[0], StringComparison.OrdinalIgnoreCase)) ? parts[0] : value; })
        .Where(value => value.Length > 0 && !value.Equals("<unknown>", StringComparison.OrdinalIgnoreCase) && !value.Equals("unknown artist", StringComparison.OrdinalIgnoreCase))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();

    // Only remove explicit Telegram promotion handles; keep remix/version labels.
    private static string RemovePromo(string value) => Regex.Replace(value ?? "",
        @"\s*(?:\[\s*@\w{3,}\s*\]|\(\s*@\w{3,}\s*\)|(?:https?://)?t\.me/[A-Za-z0-9_]+)(?=\s|$)", "", RegexOptions.IgnoreCase);

    public IEnumerable<string> ArtistNames => SplitArtists(Artist);

    private static string CleanTitle(string value, string[] artists)
    {
        string title = CleanSpacing(RemovePromo(value));
        if (title.Length == 0) title = CleanSpacing(value);
        // Remove identical title blocks separated by an explicit delimiter,
        // but preserve repeated words, punctuation and remix/version suffixes.
        foreach (string separator in new[] { " - ", " | ", " – ", " — " })
        {
            var parts = title.Split(separator, StringSplitOptions.TrimEntries);
            if (parts.Length > 1 && parts[0].Length > 0 &&
                parts.All(part => string.Equals(part, parts[0], StringComparison.OrdinalIgnoreCase)))
                title = parts[0];
        }
        // A known performer is sometimes duplicated in the title tag.
        // Strip only an exact known prefix/suffix separated by a dash.
        foreach (string artist in artists.Append(string.Join(", ", artists)).Where(a => a.Length > 0).OrderByDescending(a => a.Length))
        {
            foreach (string separator in new[] { " - ", " – ", " — " })
            {
                string prefix = artist + separator;
                string suffix = separator + artist;
                if (title.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && title.Length > prefix.Length)
                    return title[prefix.Length..].Trim();
                if (title.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && title.Length > suffix.Length)
                    return title[..^suffix.Length].Trim();
            }
        }
        return title;
    }

    public static MusicTrack Read(string path)
    {
        var track = new MusicTrack(path);
        string[] artists = Array.Empty<string>();
        try
        {
            using var file = TagLib.File.Create(path);
            if (!string.IsNullOrWhiteSpace(file.Tag.Title)) track.Title = file.Tag.Title.Trim();
            artists = CleanArtists(file.Tag.Performers);
            if (artists.Length == 0) artists = CleanArtists(file.Tag.AlbumArtists);
            if (artists.Length > 0) track.Artist = string.Join(", ", artists);
            track.Album = file.Tag.Album ?? "";
            track.Duration = file.Properties.Duration;
        }
        catch (Exception) { /* Metadata failure must not prevent playback. */ }
        var original = track.Title;
        if (artists.Length == 0) InferFilename(ref original, ref artists, track);
        track.Title = CleanTitle(original, artists);
        if (string.IsNullOrWhiteSpace(track.Title)) track.Title = original;
        track._original = new LocalInfo(track.Title, track.Artist, track.Album);
        try { lock (EditLock) if (Edits.TryGetValue(path, out var info)) track.ApplyInfo(info); } catch (Exception) { /* Keep original tags when local overrides cannot be read. */ }
        return track;
    }

    internal static MusicTrack ReadTelegram(string path, TelegramMusicService.Entry entry)
    {
        var track = Read(path);
        var embedded = track._original!;
        string originalName = CleanSpacing(Path.GetFileNameWithoutExtension(entry.OriginalName));
        string title = !string.IsNullOrWhiteSpace(entry.Title) ? entry.Title : embedded.Title;
        if (string.Equals(title, Path.GetFileNameWithoutExtension(path), StringComparison.OrdinalIgnoreCase) && originalName.Length > 0) title = originalName;
        var artists = CleanArtists(new[] { entry.Artist });
        if (artists.Length == 0) artists = CleanArtists(new[] { embedded.Artist });
        if (artists.Length == 0) InferFilename(ref title, ref artists, track);
        string artist = artists.Length == 0 ? "Unknown artist" : string.Join(", ", artists);
        track._original = new LocalInfo(CleanTitle(title, artists), artist, embedded.Album);
        track.ApplyInfo(track._original);
        if (entry.Duration > 0) track.UpdateDuration(TimeSpan.FromSeconds(entry.Duration));
        try { lock (EditLock) if (Edits.TryGetValue(path, out var info)) track.ApplyInfo(info); } catch { }
        return track;
    }

    public static BitmapSource? ReadCover(string path)
    {
        try
        {
            var custom = ReadCustomCover(path);
            if (custom != null) return custom;
            using var file = TagLib.File.Create(path);
            var pictures = file.Tag.Pictures;
            var picture = pictures.FirstOrDefault(p => p.Type == TagLib.PictureType.FrontCover) ?? pictures.FirstOrDefault();
            if (picture == null || picture.Data.Count == 0 || picture.Data.Count > 16 * 1024 * 1024) return null;
            using var stream = new MemoryStream(picture.Data.Data, false);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = 320;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception) { return null; }
    }
}
