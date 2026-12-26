using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Lunar;

public partial class StatisticsWindow : Window
{
    private readonly Func<List<ListeningEntry>> _snapshot;
    private readonly string? _error;
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromSeconds(5) };
    private int _days;
    public sealed record Row(string Name, string Detail, string Value);
    public StatisticsWindow(Func<List<ListeningEntry>> snapshot, string? error)
    {
        _snapshot = snapshot; _error = error;
        InitializeComponent();
        _refresh.Tick += (_, _) => UpdateView();
        Closed += (_, _) => _refresh.Stop();
        UpdateView(); _refresh.Start();
    }
    private static string Duration(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return t.TotalHours >= 1 ? $"{(long)t.TotalHours}h {t.Minutes:00}m" : $"{t.Minutes}m {t.Seconds:00}s";
    }
    private void UpdateView()
    {
        var entries = _snapshot().Where(e => e.Seconds >= 1 && (_days == 0 || e.Started >= DateTimeOffset.Now.AddDays(-_days))).ToList();
        TimeValue.Text = Duration(entries.Sum(e => e.Seconds));
        PlaysValue.Text = entries.Count(e => e.Counted).ToString();
        TracksValue.Text = entries.Select(e => e.FilePath).Distinct(StringComparer.OrdinalIgnoreCase).Count().ToString();
        EmptyMessage.Text = _error ?? (entries.Count == 0 ? "No listening history yet. Play music to get started." : "Ranked by listening time.");
        TopTracks.ItemsSource = entries.GroupBy(e => e.FilePath, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Sum(e => e.Seconds)).Take(5)
            .Select(g => new Row(g.Last().Title, g.Last().Artist, Duration(g.Sum(e => e.Seconds)))).ToList();
        TopArtists.ItemsSource = entries.GroupBy(e => e.Artist, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Sum(e => e.Seconds)).Take(5)
            .Select(g => new Row(g.Key, $"{g.Count(e => e.Counted)} counted plays", Duration(g.Sum(e => e.Seconds)))).ToList();
        Recent.ItemsSource = entries.OrderByDescending(e => e.Started).Take(50).Select(e => new Row(e.Title, $"{e.Artist} · {e.Started.ToLocalTime():dd MMM, HH:mm}", Duration(e.Seconds))).ToList();
        foreach (var b in new[] { AllButton, MonthButton, WeekButton }) b.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(b.Tag.ToString() == _days.ToString() ? "#535353" : "#303030"));
    }
    private void Period_Click(object sender, RoutedEventArgs e) { if (sender is Button b && int.TryParse(b.Tag?.ToString(), out int days)) { _days = days; UpdateView(); } }
    private void Refresh_Click(object sender, RoutedEventArgs e) => UpdateView();
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private void Header_Drag(object sender, MouseButtonEventArgs e) { if (e.LeftButton == MouseButtonState.Pressed) { try { DragMove(); } catch (InvalidOperationException) { } } }
}
