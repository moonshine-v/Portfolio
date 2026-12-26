using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace Lunar;

// Independent, read-only metadata enrichment. No Telegram credentials or audio are sent.
internal static class TrackAssets
{
    internal sealed record Query(string Key, string Path, string Title, string Artist, string Album, double Seconds);
    internal sealed record Lyrics(string? Synced, string? Plain, bool Instrumental, string Source, string? Album = null);
    internal sealed record Line(double Seconds, string Text);
    internal sealed record Result(bool CoverChanged, bool LyricsChanged, bool Retry);
    private static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lunar", "TrackAssets");
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(18) };
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static DateTime _lastMb = DateTime.MinValue;
    static TrackAssets() { Http.DefaultRequestHeaders.UserAgent.ParseAdd("LunarMusic/0.13.1 (personal desktop player)"); }
    internal static Query For(MusicTrack track)
    {
        string title = track.Title, artist = track.Artist;
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(track.FilePath.ToUpperInvariant() + "\n" + title + "\n" + artist + "\n" + track.Album)));
        return new(key, track.FilePath, title, artist, track.Album, track.Duration.TotalSeconds);
    }
    private static string FileFor(Query q, string suffix) => Path.Combine(Root, q.Key + suffix);
    private static bool Recent(string path) => File.Exists(path) && DateTime.UtcNow - File.GetLastWriteTimeUtc(path) < TimeSpan.FromHours(12);
    private static void Save(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Root);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllBytes(temp, bytes); File.Move(temp, path, true); }
        finally { try { File.Delete(temp); } catch { } }
    }
    internal static Lyrics? ReadLyrics(Query q)
    {
        try
        {
            var local = FileFor(q, ".local.json");
            if (File.Exists(local)) return JsonSerializer.Deserialize<Lyrics>(File.ReadAllText(local));
            foreach (var extension in new[] { ".lrc", ".txt" })
            {
                string path = Path.ChangeExtension(q.Path, extension);
                if (File.Exists(path) && new FileInfo(path).Length <= 512 * 1024)
                {
                    string text = File.ReadAllText(path);
                    return new(extension == ".lrc" ? text : null, text, false, "Local file");
                }
            }
            var cache = FileFor(q, ".lyrics.json");
            if (File.Exists(cache)) return JsonSerializer.Deserialize<Lyrics>(File.ReadAllText(cache));
        }
        catch { }
        return null;
    }
    internal static void ImportLyrics(Query q, string path)
    {
        if (new FileInfo(path).Length > 512 * 1024) throw new InvalidDataException("Lyrics file is too large.");
        string text = File.ReadAllText(path);
        bool lrc = Path.GetExtension(path).Equals(".lrc", StringComparison.OrdinalIgnoreCase);
        Save(FileFor(q, ".local.json"), JsonSerializer.SerializeToUtf8Bytes(new Lyrics(lrc ? text : null, text, false, "Imported file")));
    }
    internal static BitmapSource? ReadCover(Query q)
    {
        try
        {
            var path = FileFor(q, ".cover.jpg"); if (!File.Exists(path)) return null;
            using var stream = File.OpenRead(path);
            var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad;
            b.DecodePixelWidth = 512; b.StreamSource = stream; b.EndInit(); b.Freeze(); return b;
        }
        catch { return null; }
    }
    internal static string? CoverSource(Query q)
    {
        try { var p = FileFor(q, ".cover.source"); return File.Exists(p) && File.Exists(FileFor(q, ".cover.jpg")) ? File.ReadAllText(p) : null; }
        catch { return null; }
    }
    internal static bool MissingCover(Query q) => Recent(FileFor(q, ".cover.v2.missing"));
    internal static bool MissingLyrics(Query q) => Recent(FileFor(q, ".lyrics.v2.missing"));
    private static bool NeedsLyrics(Query q)
    {
        var data = ReadLyrics(q);
        return q.Seconds > 0 && !MissingLyrics(q) && (data == null || (data.Source == "LRCLIB" && !data.Instrumental && Parse(data.Synced).Count == 0));
    }
    internal static bool Needs(Query q) => NeedsLyrics(q) || (ReadCover(q) == null && !Recent(FileFor(q, ".cover.v2.missing")));
    internal static double ReadOffset(Query q)
    { try { return double.TryParse(File.ReadAllText(FileFor(q,".offset")), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? Math.Clamp(v,-30,30) : 0; } catch { return 0; } }
    internal static void SetOffset(Query q, double seconds) => Save(FileFor(q,".offset"), Encoding.UTF8.GetBytes(Math.Clamp(seconds,-30,30).ToString(CultureInfo.InvariantCulture)));
    private static void Log(Query q, string stage, string detail)
    {
        try { Directory.CreateDirectory(Root); var path = Path.Combine(Root,"lookup.log"); if (File.Exists(path) && new FileInfo(path).Length > 1024*1024) File.Delete(path);
            File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} | {stage} | {q.Title} | {q.Artist} | {detail}\n"); } catch { }
    }
    internal static void RetryMissing(Query q)
    { foreach (var suffix in new[] { ".lyrics.v2.missing", ".cover.v2.missing" }) try { File.Delete(FileFor(q, suffix)); } catch { } }
    private static string Norm(string? s) => Regex.Replace((s ?? "").Normalize(NormalizationForm.FormKC).ToLowerInvariant(), @"[^\p{L}\p{N}]", "");
    private static string Text(JsonElement e, string key) => e.TryGetProperty(key, out var x) && x.ValueKind == JsonValueKind.String ? x.GetString() ?? "" : "";
    private static double Number(JsonElement e, string key) => e.TryGetProperty(key, out var x) && x.ValueKind == JsonValueKind.Number && x.TryGetDouble(out var d) ? d : 0;
    private static bool True(JsonElement e, string key) => e.TryGetProperty(key, out var x) && x.ValueKind == JsonValueKind.True;
    private static string U(string s) => Uri.EscapeDataString(s);
    private static string Quote(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    private static bool Same(string a, string b) => Norm(a).Length > 0 && Norm(a) == Norm(b);
    private static bool ArtistMatches(string a, string b)
    {
        if (Same(a, b)) return true;
        string[] Split(string s) => Regex.Split(s, @"\s*(?:,|;|\s+&\s+|\s+feat\.?\s+|\s+ft\.?\s+)\s*", RegexOptions.IgnoreCase).Select(Norm).Where(x => x.Length > 0).Distinct().OrderBy(x => x).ToArray();
        var x = Split(a); var y = Split(b); return x.Length > 0 && x.SequenceEqual(y);
    }
    private static async Task<byte[]?> Get(string url, int limit, CancellationToken ct)
    {
        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > limit) throw new InvalidDataException("Response too large.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromSeconds(20));
        using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        using var output = new MemoryStream(); var buffer = new byte[8192];
        int count; while ((count = await stream.ReadAsync(buffer.AsMemory(), timeout.Token).ConfigureAwait(false)) != 0)
        { if (output.Length + count > limit) throw new InvalidDataException("Response too large."); output.Write(buffer, 0, count); }
        return output.ToArray();
    }
    internal static async Task<Result> Fetch(Query q, CancellationToken ct)
    {
        await Gate.WaitAsync(ct).ConfigureAwait(false);
        bool lyrics = false, cover = false, retry = false;
        try
        {
            if (NeedsLyrics(q))
            {
                try
                {
                    var previous = ReadLyrics(q);
                    var data = await FindLyrics(q, ct).ConfigureAwait(false);
                    if (data == null || (previous != null && Parse(data.Synced).Count == 0)) throw new NoMatch();
                    Save(FileFor(q,".lyrics.json"), JsonSerializer.SerializeToUtf8Bytes(data)); lyrics = true;
                    Log(q,"lyrics",data.Instrumental ? "instrumental" : Parse(data.Synced).Count > 0 ? "synced" : "plain only");
                    if (!data.Instrumental && Parse(data.Synced).Count == 0) Save(FileFor(q,".lyrics.v2.missing"), Array.Empty<byte>());
                }
                catch (NoMatch) { Save(FileFor(q,".lyrics.v2.missing"), Array.Empty<byte>()); lyrics = true; Log(q,"lyrics","no matching timed result"); }
                catch (Exception ex) when (!ct.IsCancellationRequested) { retry = true; Log(q,"lyrics",ex.GetType().Name + ": " + ex.Message); }
            }
            if (ReadCover(q) == null && !Recent(FileFor(q,".cover.v2.missing")))
            {
                try { cover = await FindCover(q,ct).ConfigureAwait(false); if (!cover) throw new NoMatch(); }
                catch (NoMatch) { Save(FileFor(q,".cover.v2.missing"),Array.Empty<byte>()); Log(q,"cover","no matching official release artwork"); }
                catch (Exception ex) when (!ct.IsCancellationRequested) { retry = true; Log(q,"cover",ex.GetType().Name + ": " + ex.Message); }
            }
            return new(cover,lyrics,retry);
        }
        finally { Gate.Release(); }
    }
    private static bool Unknown(string artist) => string.IsNullOrWhiteSpace(artist) || Same(artist,"Unknown artist") || Same(artist,"unknown");
    private static Query SearchQuery(Query q)
    {
        // The cache key remains based on the original track; inferred metadata is for search only.
        if (!Unknown(q.Artist)) return q;
        var parts = Regex.Split(q.Title, @"\s+[-–—]\s+", RegexOptions.None, TimeSpan.FromMilliseconds(200));
        return parts.Length == 2 && parts.All(x => !string.IsNullOrWhiteSpace(x)) ? q with { Artist = parts[0].Trim(), Title = parts[1].Trim() } : q;
    }
    private static bool Variant(string title) => Regex.IsMatch(title, @"\b(remix|mix|live|sped\s*up|slowed|acoustic|instrumental|edit|version|remaster|nightcore|cover|ремикс|версия)\b", RegexOptions.IgnoreCase);
    private static async Task<Lyrics?> FindLyrics(Query original, CancellationToken ct)
    {
        var q = SearchQuery(original);
        if (q.Seconds <= 0 || Unknown(q.Artist)) return null;
        var candidates = new List<JsonElement>();
        var baseUrl = "https://lrclib.net/api/";
        var args = "track_name=" + U(q.Title) + "&artist_name=" + U(q.Artist);
        if (!string.IsNullOrWhiteSpace(q.Album))
        {
            var exact = await Get(baseUrl + "get?" + args + "&album_name=" + U(q.Album) + "&duration=" + Math.Round(q.Seconds).ToString(CultureInfo.InvariantCulture), 2*1024*1024,ct).ConfigureAwait(false);
            if (exact != null) { using var doc = JsonDocument.Parse(exact); if (doc.RootElement.ValueKind == JsonValueKind.Object) candidates.Add(doc.RootElement.Clone()); }
        }
        async Task Search(string url)
        {
            var bytes = await Get(url,2*1024*1024,ct).ConfigureAwait(false); if (bytes == null) return;
            using var doc = JsonDocument.Parse(bytes); if (doc.RootElement.ValueKind == JsonValueKind.Array) candidates.AddRange(doc.RootElement.EnumerateArray().Select(e => e.Clone()));
        }
        bool Valid(JsonElement e) => Same(Text(e,"trackName"),q.Title) && ArtistMatches(Text(e,"artistName"),q.Artist) && Number(e,"duration") > 0 && Math.Abs(Number(e,"duration")-q.Seconds) <= (Variant(q.Title) ? 2 : 4);
        if (!candidates.Any(e => Valid(e) && (Parse(Text(e,"syncedLyrics")).Count > 0 || True(e,"instrumental")))) await Search(baseUrl+"search?"+args).ConfigureAwait(false);
        if (!candidates.Any(e => Valid(e) && (Parse(Text(e,"syncedLyrics")).Count > 0 || True(e,"instrumental"))))
            await Search(baseUrl+"search?q="+U(q.Title+" "+q.Artist)).ConfigureAwait(false);
        var matches = candidates.Where(Valid).Where(e => True(e,"instrumental") || Parse(Text(e,"syncedLyrics")).Count > 0 || !string.IsNullOrWhiteSpace(Text(e,"plainLyrics")))
            .OrderByDescending(e => Parse(Text(e,"syncedLyrics")).Count > 0).ThenByDescending(e => Same(Text(e,"albumName"),q.Album)).ThenBy(e=>Math.Abs(Number(e,"duration")-q.Seconds)).ToList();
        if (matches.Count == 0) return null;
        var m = matches[0]; return new(Text(m,"syncedLyrics"),Text(m,"plainLyrics"),True(m,"instrumental"),"LRCLIB",Text(m,"albumName"));
    }
    private static async Task<bool> FindCover(Query original, CancellationToken ct)
    {
        var q = SearchQuery(original); if (Unknown(q.Artist)) return false;
        string? lyricAlbum = ReadLyrics(original)?.Album;
        string searchArtist = Regex.Split(q.Artist, @"\s*(?:,|;|\s+&\s+|\s+feat\.?\s+|\s+ft\.?\s+)\s*", RegexOptions.IgnoreCase).First();
        var delay = TimeSpan.FromMilliseconds(1200) - (DateTime.UtcNow - _lastMb);
        if (delay > TimeSpan.Zero) await Task.Delay(delay,ct).ConfigureAwait(false);
        _lastMb = DateTime.UtcNow;
        var bytes = await Get("https://musicbrainz.org/ws/2/recording/?fmt=json&limit=50&query=" + U("recording:" + Quote(q.Title) + " AND artist:" + Quote(searchArtist)),3*1024*1024,ct).ConfigureAwait(false);
        if (bytes == null) return false;
        using var json = JsonDocument.Parse(bytes);
        var releases = new List<(string Id,string Title,string Group,string Type,string Date)>();
        foreach (var r in json.RootElement.GetProperty("recordings").EnumerateArray())
        {
            double length = Number(r,"length")/1000;
            if (!Same(Text(r,"title"),q.Title) || (q.Seconds>0 && length>0 && Math.Abs(length-q.Seconds)>(Variant(q.Title)?3:5)) || !r.TryGetProperty("artist-credit",out var credit)) continue;
            var names = string.Join(", ",credit.EnumerateArray().Select(a=>Text(a,"name")));
            if (!ArtistMatches(names,q.Artist) || !r.TryGetProperty("releases",out var rs)) continue;
            foreach (var rel in rs.EnumerateArray())
            {
                if (!Text(rel,"status").Equals("Official",StringComparison.OrdinalIgnoreCase)) continue;
                string id=Text(rel,"id"), title=Text(rel,"title"); if (!Guid.TryParse(id,out _)) continue;
                bool hasGroup=rel.TryGetProperty("release-group",out var rg);
                if (hasGroup && rg.TryGetProperty("secondary-types",out var types) && types.ValueKind==JsonValueKind.Array && types.EnumerateArray().Any(t=>t.GetString() is "Compilation" or "Live" or "Remix") && !Same(title,q.Album)) continue;
                releases.Add((id,title,hasGroup?Text(rg,"id"):"",hasGroup?Text(rg,"primary-type"):"",Text(rel,"date")));
            }
        }
        var exactAlbum = releases.Where(r=>Same(r.Title,q.Album)).ToList();
        var single = releases.Where(r=>Same(r.Title,q.Title)).ToList();
        if (exactAlbum.Count>0) releases=exactAlbum;
        else if (!string.IsNullOrWhiteSpace(lyricAlbum) && releases.Any(r=>Same(r.Title,lyricAlbum))) releases=releases.Where(r=>Same(r.Title,lyricAlbum)).ToList();
        else if (single.Count>0) releases=single;
        else if (releases.Select(r=>Norm(r.Title)).Distinct().Count()!=1) return false;
        var endpoints = releases.OrderBy(r=>string.IsNullOrEmpty(r.Date)?"9999":r.Date).Select(r=>($"release/{r.Id}",r.Id)).Distinct().Take(5).ToList();
        endpoints.AddRange(releases.Where(r=>Guid.TryParse(r.Group,out _)).Select(r=>($"release-group/{r.Group}",r.Id)).DistinctBy(x=>x.Item1).Take(3));
        foreach (var endpoint in endpoints)
        {
            var art = await Get("https://coverartarchive.org/"+endpoint.Item1+"/front-500",8*1024*1024,ct).ConfigureAwait(false);
            if (art==null) continue;
            try { using var stream=new MemoryStream(art); var decoder=BitmapDecoder.Create(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad); if(decoder.Frames.Count==0) continue; }
            catch (Exception ex) when (ex is NotSupportedException or FileFormatException or ArgumentException) { continue; }
            Save(FileFor(original,".cover.jpg"),art); Save(FileFor(original,".cover.source"),Encoding.UTF8.GetBytes("https://musicbrainz.org/"+endpoint.Item1)); Log(original,"cover",endpoint.Item1); return true;
        }
        return false;
    }
    private sealed class NoMatch : Exception { }
    internal static List<Line> Parse(string? lrc)
    {
        var result = new List<Line>(); if (string.IsNullOrWhiteSpace(lrc)) return result;
        var offsetMatch = Regex.Match(lrc,@"\[offset:([+-]?\d+)\]",RegexOptions.IgnoreCase);
        double offset = offsetMatch.Success && double.TryParse(offsetMatch.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture,out var o) ? o / 1000 : 0;
        foreach (var raw in lrc.Replace("\r", "").Split('\n'))
        {
            var stamps = Regex.Matches(raw,@"\[(\d{1,4}):(\d{2})(?:[.:](\d{1,3}))?\]");
            if (stamps.Count == 0) continue;
            var last = stamps[stamps.Count-1]; string text = raw[(last.Index+last.Length)..].Trim();
            foreach (Match m in stamps)
            {
                double minutes = double.Parse(m.Groups[1].Value,CultureInfo.InvariantCulture), seconds = double.Parse(m.Groups[2].Value,CultureInfo.InvariantCulture);
                double fraction = m.Groups[3].Success ? double.Parse("0." + m.Groups[3].Value,CultureInfo.InvariantCulture) : 0;
                result.Add(new(Math.Max(0,minutes*60+seconds+fraction+offset),text));
            }
        }
        return result.OrderBy(l => l.Seconds).ToList();
    }
}
