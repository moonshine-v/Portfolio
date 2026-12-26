using System.Collections.Generic;
using System.ComponentModel;

namespace Lunar;

public sealed class MusicPlaylist : INotifyPropertyChanged
{
    private string _name = "New playlist";
    public string Name
    {
        get => _name;
        set { if (_name == value) return; _name = value; Notify(); }
    }
    public List<string> Tracks { get; set; } = new();
    public string? CoverPath { get; set; }
    public int Count => Tracks.Count;
    public event PropertyChangedEventHandler? PropertyChanged;
    public void Notify()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Count)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CoverPath)));
    }
}
