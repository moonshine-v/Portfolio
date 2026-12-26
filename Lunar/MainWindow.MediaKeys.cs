using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Lunar;

public partial class MainWindow
{
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    private readonly HashSet<int> _registeredMediaKeys = new();
    private IntPtr _mediaKeysHandle;
    private const int MediaPlayPauseId = 0x4C01, MediaNextId = 0x4C02, MediaPreviousId = 0x4C03;
    private string MediaKeysStatus => _systemMedia != null ? "Media keys: Windows" : !_prefs.MediaKeys ? "Media keys: off" : _registeredMediaKeys.Count == 3 ? "Media keys: on" : $"Media keys: {_registeredMediaKeys.Count}/3";

    private void ConfigureMediaKeys()
    {
        ReleaseMediaKeys();
        if (_systemMedia != null || !_prefs.MediaKeys || _widgetHandle == IntPtr.Zero) return;
        _mediaKeysHandle = _widgetHandle;
        foreach (var (id, key) in new (int, uint)[] { (MediaPlayPauseId, 0xB3), (MediaNextId, 0xB0), (MediaPreviousId, 0xB1) })
            if (RegisterHotKey(_mediaKeysHandle, id, 0x4000, key)) _registeredMediaKeys.Add(id);
    }
    private void ReleaseMediaKeys()
    {
        if (_mediaKeysHandle != IntPtr.Zero)
            foreach (int id in _registeredMediaKeys) UnregisterHotKey(_mediaKeysHandle, id);
        _registeredMediaKeys.Clear();
        _mediaKeysHandle = IntPtr.Zero;
    }
    private void ToggleMediaKeys()
    {
        if (_systemMedia != null) { _prefs.SystemMedia = false; ReleaseSystemMedia(); _prefs.MediaKeys = false; }
        else _prefs.MediaKeys = !_prefs.MediaKeys;
        ConfigureMediaKeys();
        SaveSettings();
        _libraryWindow?.SetMediaKeysStatus(MediaKeysStatus);
    }
    private IntPtr MediaKeyWindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != 0x0312 || _closing || !_registeredMediaKeys.Contains(wParam.ToInt32())) return IntPtr.Zero;
        handled = true;
        if (_loading || _tracks.Count == 0) return IntPtr.Zero;
        switch (wParam.ToInt32())
        {
            case MediaPlayPauseId: Play_Click(this, new RoutedEventArgs()); break;
            case MediaNextId: PlayNext(); break;
            case MediaPreviousId: Previous_Click(this, new RoutedEventArgs()); break;
        }
        return IntPtr.Zero;
    }
}
