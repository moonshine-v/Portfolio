using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using TL;

namespace Lunar;

internal sealed class TelegramMusicService
{
    internal sealed record Credentials(int ApiId, string ApiHash, string Phone, long ChannelId = 0, string ChannelTitle = "Music");
    internal sealed record Entry(int MessageId, long DocumentId, string FileName, string OriginalName, string Title, string Artist, double Duration);
    internal sealed record Catalog(long ChannelId, string ChannelTitle, List<Entry> Tracks);
    internal sealed record ChannelChoice(long Id, string Title);
    internal static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lunar", "Telegram");
    private static string CredentialsFile => Path.Combine(Root, "account.dat");
    private static string Manifest => Path.Combine(Root, "catalog.json");
    private static string Session => Path.Combine(Root, "telegram.session");
    internal static bool Configured => File.Exists(CredentialsFile);
    internal static Credentials? ReadCredentials() => !Configured ? null : JsonSerializer.Deserialize<Credentials>(ProtectedData.Unprotect(File.ReadAllBytes(CredentialsFile), null, DataProtectionScope.CurrentUser));
    private static void SaveCredentials(Credentials value)
    {
        Directory.CreateDirectory(Root);
        AtomicWrite(CredentialsFile, ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(value), null, DataProtectionScope.CurrentUser));
    }
    internal static Catalog? ReadCatalog() => !File.Exists(Manifest) ? null : JsonSerializer.Deserialize<Catalog>(File.ReadAllBytes(Manifest));
    internal static string TrackPath(long channel, Entry entry) => Path.Combine(Root, "Cache", channel.ToString(), Path.GetFileName(entry.FileName));
    private static void AtomicWrite(string file, byte[] data) { File.WriteAllBytes(file + ".tmp", data); File.Move(file + ".tmp", file, true); }
    private static readonly HashSet<string> Formats = new(StringComparer.OrdinalIgnoreCase) { ".mp3", ".wav", ".m4a", ".aac", ".wma", ".flac" };
    private static string Extension(Document doc, string name)
    {
        var ext = Path.GetExtension(name);
        if (Formats.Contains(ext)) return ext.ToLowerInvariant();
        return (doc.mime_type ?? "").ToLowerInvariant() switch { "audio/mpeg" => ".mp3", "audio/mp4" or "audio/x-m4a" => ".m4a", "audio/aac" => ".aac", "audio/flac" or "audio/x-flac" => ".flac", "audio/wav" or "audio/x-wav" => ".wav", "audio/x-ms-wma" => ".wma", _ => "" };
    }
    // One authenticated connection for the whole Telegram mode, not one per sync.
    private WTelegram.Client? _client;
    private Credentials? _connectedAccount;
    private InputPeer? _peer;
    private long _channelId;
    private Catalog? _lastCatalog;
    private int _headId;
    private DateTime _lastFullScanUtc = DateTime.MinValue;
    internal event Action? ChannelChanged;

    private Task OnTelegramUpdates(UpdatesBase updates)
    {
        long channel = Interlocked.Read(ref _channelId);
        if (channel == 0) return Task.CompletedTask;
        foreach (var update in updates.UpdateList)
        {
            bool changed = update switch
            {
                UpdateNewChannelMessage u => u.message.Peer?.ID == channel,
                UpdateEditChannelMessage u => u.message.Peer?.ID == channel,
                UpdateDeleteChannelMessages u => u.channel_id == channel,
                UpdateChannelTooLong u => u.channel_id == channel,
                _ => false
            };
            if (changed) { ChannelChanged?.Invoke(); break; }
        }
        return Task.CompletedTask;
    }

    // Called only when no sync is active, or from that sync's catch/finally.
    internal void Disconnect()
    {
        Interlocked.Exchange(ref _channelId, 0);
        var client = _client;
        _client = null; _connectedAccount = null; _peer = null;
        _lastCatalog = null; _headId = 0; _lastFullScanUtc = DateTime.MinValue;
        if (client != null)
        {
            client.OnUpdates -= OnTelegramUpdates;
            client.Dispose();
        }
    }

    internal async Task<Catalog> SyncAsync(Credentials config, bool interactive,
        Func<string, bool, string?> prompt, Func<IReadOnlyList<ChannelChoice>, long?> pick,
        IProgress<string> status, CancellationToken token, bool force = true)
    {
        try
        {
            return await SyncCoreAsync(config, interactive, prompt, pick, status, token, force);
        }
        catch
        {
            Disconnect();
            throw;
        }
    }

    private async Task<Catalog> SyncCoreAsync(Credentials config, bool interactive,
        Func<string, bool, string?> prompt, Func<IReadOnlyList<ChannelChoice>, long?> pick,
        IProgress<string> status, CancellationToken token, bool force)
    {
        Directory.CreateDirectory(Root);
        // Never log account credentials or Telegram message payloads to the console.
        WTelegram.Helpers.Log = (level, message) => { };
        if (_client != null && (_connectedAccount == null ||
            _connectedAccount.ApiId != config.ApiId || _connectedAccount.ApiHash != config.ApiHash ||
            _connectedAccount.Phone != config.Phone || _connectedAccount.ChannelId != config.ChannelId))
            Disconnect();
        if (_client == null)
        {
            _client = new WTelegram.Client(config.ApiId, config.ApiHash, Session);
            _client.OnUpdates += OnTelegramUpdates;
            _connectedAccount = config;
            status.Report("Connecting to Telegram…");
        }
        var client = _client;
        string? answer = config.Phone;
        for (int step = 0; client.User == null; step++)
        {
            token.ThrowIfCancellationRequested();
            if (step > 12) throw new InvalidOperationException("Login did not complete.");
            var need = await client.Login(answer);
            if (client.User != null) break;
            if (!interactive) throw new InvalidOperationException("Telegram sign-in required. Open Telegram music to reconnect.");
            answer = need switch
            {
                "verification_code" => prompt("Telegram login code", true),
                "password" => prompt("Telegram two-step verification password", true),
                "email" => prompt("Telegram login email", false),
                "email_verification_code" => prompt("Email verification code", true),
                "phone_number" => prompt("Phone number with country code", false),
                _ => throw new InvalidOperationException("Unsupported login step: " + need)
            };
            if (answer == null) throw new OperationCanceledException();
        }
        if (_peer == null)
        {
            status.Report("Reading your channels…");
            var chats = await client.Messages_GetAllChats();
            var choices = chats.chats.Where(pair => pair.Value is Channel && pair.Value.IsActive)
                .Select(pair => new ChannelChoice(pair.Key, pair.Value.Title)).OrderBy(x => x.Title).ToList();
            long chosenId = config.ChannelId;
            if (chosenId == 0 || !choices.Any(x => x.Id == chosenId))
            {
                if (!interactive) throw new InvalidOperationException("Select a Telegram channel again.");
                chosenId = pick(choices) ?? throw new OperationCanceledException();
            }
            var choice = choices.First(x => x.Id == chosenId);
            config = config with { ChannelId = choice.Id, ChannelTitle = choice.Title };
            SaveCredentials(config);
            _connectedAccount = config;
            _peer = chats.chats[chosenId];
            Interlocked.Exchange(ref _channelId, chosenId);
        }
        long channelId = _connectedAccount!.ChannelId;
        string channelTitle = _connectedAccount.ChannelTitle;
        InputPeer peer = _peer!;
        // Cheap fallback: compare the latest message instead of scanning all tracks.
        // A full scan every three minutes also catches older edits/deletions or missed updates.
        if (!force && _lastCatalog != null && DateTime.UtcNow - _lastFullScanUtc < TimeSpan.FromMinutes(3))
        {
            token.ThrowIfCancellationRequested();
            var head = await client.Messages_GetHistory(peer, limit: 1);
            int latest = head.Messages.Select(m => m.ID).DefaultIfEmpty(0).Max();
            if (latest == _headId) return _lastCatalog;
        }
        var items = new SortedDictionary<int, (Document Doc, Entry Entry)>();
        int offset = 0;
        int scannedHead = 0;
        // History arrives newest first. Message ID restores channel chronology, including albums.
        for (;;)
        {
            token.ThrowIfCancellationRequested();
            var page = await client.Messages_GetHistory(peer, offset_id: offset, limit: 100);
            if (page.Messages.Length == 0) break;
            if (offset == 0) scannedHead = page.Messages.Max(m => m.ID);
            foreach (var msg in page.Messages.OfType<Message>())
            {
                if (msg.media is not MessageMediaDocument { document: Document doc }) continue;
                var audio = doc.attributes.OfType<DocumentAttributeAudio>().FirstOrDefault();
                if (audio != null && (((uint)audio.flags & (1u << 10)) != 0)) continue;
                var name = doc.attributes.OfType<DocumentAttributeFilename>().FirstOrDefault()?.file_name ?? "";
                var ext = Extension(doc, name);
                if (ext.Length == 0) continue;
                var file = $"{msg.ID:D10}_{doc.id}{ext}";
                items[msg.ID] = (doc, new Entry(msg.ID, doc.id, file, name, audio?.title ?? "", audio?.performer ?? "", audio?.duration ?? 0));
            }
            int next = page.Messages.Min(m => m.ID);
            if (next <= 0 || (offset != 0 && next >= offset)) break;
            offset = next;
            status.Report($"Found {items.Count} supported tracks…");
        }
        if (items.Count == 0) throw new InvalidOperationException("No supported music found in this channel.");
        int count = 0;
        foreach (var pair in items.Values)
        {
            token.ThrowIfCancellationRequested();
            var path = TrackPath(channelId, pair.Entry);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            status.Report($"Syncing {++count}/{items.Count} · {channelTitle}");
            if (File.Exists(path) && new FileInfo(path).Length == pair.Doc.size) continue;
            var temp = path + ".part";
            try
            {
                using (var stream = File.Create(temp))
                    await client.DownloadFileAsync(pair.Doc, stream, progress: (_, _) => token.ThrowIfCancellationRequested());
                if (new FileInfo(temp).Length != pair.Doc.size) throw new IOException("Incomplete audio download.");
                File.Move(temp, path, true);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        var catalog = new Catalog(channelId, channelTitle, items.Values.Select(x => x.Entry).ToList());
        AtomicWrite(Manifest, JsonSerializer.SerializeToUtf8Bytes(catalog, new JsonSerializerOptions { WriteIndented = true }));
        _lastCatalog = catalog;
        _headId = scannedHead;
        _lastFullScanUtc = DateTime.UtcNow;
        return catalog;
    }
}
