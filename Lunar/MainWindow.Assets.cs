using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Lunar;

public partial class MainWindow
{
    private readonly CancellationTokenSource _assetsCancel = new();
    private readonly Dictionary<string, DateTime> _assetsDue = new();
    private readonly DispatcherTimer _assetsTimer = new() { Interval = TimeSpan.FromMinutes(1) };
    private bool _assetsRunning, _assetsStarted;
    private void QueueTrackAssets()
    {
        if (_closing) return;
        if (!_assetsStarted)
        {
            _assetsStarted = true;
            _assetsTimer.Tick += (_, _) => QueueTrackAssets();
            _assetsTimer.Start();
        }
        if (!_assetsRunning) _ = ProcessTrackAssets();
    }
    private void RetryTrackAssets(MusicTrack track)
    {
        var q = TrackAssets.For(track);
        TrackAssets.RetryMissing(q); _assetsDue.Remove(q.Key); QueueTrackAssets();
    }
    private async Task ProcessTrackAssets()
    {
        _assetsRunning = true;
        var ct = _assetsCancel.Token;
        var visited = new HashSet<string>();
        int consecutiveFailures = 0;
        try
        {
            while (!_closing && !ct.IsCancellationRequested)
            {
                // Re-read on every iteration: a new Telegram track gets priority over older work.
                var current = _index >= 0 && _index < _library.Count ? _library[_index] : null;
                var snapshot = _library.OrderByDescending(t => ReferenceEquals(t,current)).Select(TrackAssets.For).ToArray();
                var now = DateTime.UtcNow;
                var eligible = snapshot.Where(q => !visited.Contains(q.Key) && (!_assetsDue.TryGetValue(q.Key,out var due) || due <= now)).ToArray();
                if (eligible.Length == 0) break;
                var q = eligible[0];
                visited.Add(q.Key);
                _assetsDue[q.Key] = now.AddMinutes(10);
                // Artwork can be found even if duration is not known yet.
                if (!await Task.Run(() => TrackAssets.Needs(q), ct)) continue;
                var result = await Task.Run(() => TrackAssets.Fetch(q, ct),ct);
                if (_closing) break;
                if (result.Retry) _assetsDue[q.Key] = DateTime.UtcNow.AddMinutes(2);
                if (_index >= 0 && _index < _library.Count && TrackAssets.For(_library[_index]).Key == q.Key)
                {
                    if (result.CoverChanged) RefreshCurrentCover();
                    _libraryWindow?.RefreshLyrics();
                }
                // Pace requests; isolate per-track errors but back off on consecutive failures.
                // A failure for one track must not starve the rest of the collection.
                consecutiveFailures = result.Retry ? consecutiveFailures + 1 : 0;
                if (consecutiveFailures >= 3) break;
                if (result.Retry) await Task.Delay(1800,ct);
                await Task.Delay(1200,ct);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception) { /* Enrichment must never interrupt playback or Telegram. */ }
        finally { _assetsRunning = false; }
    }
    private void StopTrackAssets() { _assetsTimer.Stop(); _assetsCancel.Cancel(); }
}
