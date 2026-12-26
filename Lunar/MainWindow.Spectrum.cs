using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Lunar;

public partial class MainWindow
{
    private readonly DispatcherTimer _spectrumTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(50) };
    private readonly double[] _smoothBands = new double[SpectrumAnalyzer.Bands];
    private CancellationTokenSource? _spectrumCancel;
    private SpectrumAnalyzer? _spectrum;
    private string? _spectrumFile;
    private int _spectrumRequest;
    private bool _spectrumInitialized;

    private void InitializeSpectrum()
    {
        _spectrumInitialized = true;
        _spectrumTimer.Tick += SpectrumTick;
        ApplySpectrumSetting();
    }

    private void ApplySpectrumSetting()
    {
        // The setting is also saved alongside the other music preferences.
        SpectrumMenu.IsChecked = _prefs.ShowSpectrum;
        SpectrumPath.Visibility = _prefs.ShowSpectrum ? Visibility.Visible : Visibility.Collapsed;
        RefreshSpectrumPlayback();
    }

    private void SpectrumToggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem menu) _prefs.ShowSpectrum = menu.IsChecked;
        ApplySpectrumSetting();
        SaveSettings();
    }

    private void RefreshSpectrumPlayback()
    {
        if (!_spectrumInitialized || _closing) return;
        if (!_prefs.ShowSpectrum)
        {
            _spectrumTimer.Stop(); CancelSpectrum(); ClearSpectrum(); return;
        }
        string? path = _index >= 0 && _index < _tracks.Count ? _tracks[_index] : null;
        if (!string.Equals(path, _spectrumFile, StringComparison.OrdinalIgnoreCase))
        { CancelSpectrum(); ClearSpectrum(); }
        if (!_playing || path == null)
        { _spectrumTimer.Stop(); ClearSpectrum(); return; }
        if (_spectrumFile == null) _ = AnalyzeSpectrumAsync(path);
        if (_spectrum != null) _spectrumTimer.Start();
    }

    private async Task AnalyzeSpectrumAsync(string path)
    {
        int request = ++_spectrumRequest;
        _spectrumFile = path;
        var cancel = new CancellationTokenSource();
        _spectrumCancel = cancel;
        SpectrumPath.ToolTip = "Analyzing track…";
        try
        {
            var analysis = await Task.Run(() => SpectrumAnalyzer.Read(path, cancel.Token), cancel.Token);
            if (_closing || request != _spectrumRequest || !_prefs.ShowSpectrum) return;
            _spectrum = analysis;
            SpectrumPath.ToolTip = "Track spectrum";
            if (_playing) _spectrumTimer.Start();
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            if (!_closing && request == _spectrumRequest)
            { SpectrumPath.ToolTip = "Spectrum unavailable for this track"; ClearSpectrum(); }
        }
        finally
        {
            if (ReferenceEquals(_spectrumCancel, cancel)) _spectrumCancel = null;
            cancel.Dispose();
        }
    }

    private void CancelSpectrum()
    {
        ++_spectrumRequest;
        _spectrumCancel?.Cancel();
        _spectrumCancel = null;
        _spectrum = null;
        _spectrumFile = null;
    }

    private void ClearSpectrum()
    {
        Array.Clear(_smoothBands, 0, _smoothBands.Length);
        SpectrumPath.Data = Geometry.Empty;
    }

    private void SpectrumTick(object? sender, EventArgs e)
    {
        if (_closing || !_playing || !_prefs.ShowSpectrum || _spectrum == null)
        { _spectrumTimer.Stop(); return; }
        if (!_ready || _failed) return;
        double width = SpectrumPath.ActualWidth, height = SpectrumPath.ActualHeight;
        if (width < 1 || height < 1) return;
        double position = _player.Position.TotalSeconds;
        double step = width / SpectrumAnalyzer.Bands;
        double barWidth = Math.Max(1, step * 0.52);
        var geometry = new GeometryGroup();
        for (int i = 0; i < SpectrumAnalyzer.Bands; i++)
        {
            double value = _spectrum.LevelAt(position, i);
            _smoothBands[i] += (value - _smoothBands[i]) * (value > _smoothBands[i] ? 0.68 : 0.32);
            double h = Math.Clamp(_smoothBands[i] * height, 0, height);
            if (h < 0.7) continue;
            geometry.Children.Add(new RectangleGeometry(new Rect(i*step+(step-barWidth)/2, (height-h)/2, barWidth, h), barWidth/2, barWidth/2));
        }
        geometry.Freeze();
        SpectrumPath.Data = geometry;
    }

    private void StopSpectrum()
    {
        _spectrumTimer.Stop();
        CancelSpectrum();
    }
}
