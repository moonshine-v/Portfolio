using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

namespace Lunar;

public sealed partial class MusicTrack
{
    private static string CoversRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lunar", "Covers");
    private static string CoverKey(string path) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path.ToUpperInvariant())));
    private static string TrackCoverPath(string path) => Path.Combine(CoversRoot, "Tracks", CoverKey(path) + ".png");
    public static bool HasCustomCover(string path) => File.Exists(TrackCoverPath(path));
    public static BitmapSource? ReadCustomCover(string path) => ReadImage(TrackCoverPath(path));
    private static BitmapSource? ReadImage(string path)
    {
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length > 32L * 1024 * 1024) return null;
            using var stream = File.OpenRead(path);
            var bitmap = new BitmapImage(); bitmap.BeginInit(); bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = 512; bitmap.StreamSource = stream; bitmap.EndInit(); bitmap.Freeze(); return bitmap;
        }
        catch { return null; }
    }
    private static void WriteCover(string source, string target)
    {
        var image = ReadImage(source) ?? throw new InvalidDataException("Choose a valid image under 32 MB.");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image));
        using (var stream = File.Create(target + ".tmp")) encoder.Save(stream);
        File.Move(target + ".tmp", target, true);
    }
    public static void SetCustomCover(string path, string source) => WriteCover(source, TrackCoverPath(path));
    public static void ResetCustomCover(string path) => File.Delete(TrackCoverPath(path));
    public static string ImportPlaylistCover(string source)
    {
        var target = Path.Combine(CoversRoot, "Playlists", Guid.NewGuid().ToString("N") + ".png"); WriteCover(source, target); return target;
    }
    private static string[] SplitArtists(string value) => Regex.Split(value, @"\s*(?:,|;|\s+&\s+|\s+feat\.?\s+|\s+ft\.?\s+|\s+featuring\s+|\s+[×x]\s+)\s*", RegexOptions.IgnoreCase)
        .Select(CleanSpacing).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    private static void InferFilename(ref string title, ref string[] artists, MusicTrack track)
    {
        // Only explicit artist - title convention when performer metadata is absent.
        var parts = Regex.Split(title, @"\s+[-–—]\s+");
        if (parts.Length != 2 || parts.Any(string.IsNullOrWhiteSpace)) return;
        var inferred = CleanArtists(new[] { parts[0] });
        if (inferred.Length == 0 || parts[0].Length > 100) return;
        artists = inferred; title = parts[1].Trim(); track.Artist = string.Join(", ", artists);
    }
}
