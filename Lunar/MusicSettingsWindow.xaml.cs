using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Lunar;

public partial class MusicSettingsWindow : Window
{
    public MusicSettingsWindow(LibraryWindow owner)
    {
        InitializeComponent();
        Owner = owner;
        MaxHeight = SystemParameters.WorkArea.Height * 0.94;
        ApplyTheme(owner);
        if (owner.Resources[typeof(ScrollBar)] is Style scrollStyle)
            Resources[typeof(ScrollBar)] = scrollStyle;
    }

    public void ApplyTheme(LibraryWindow source)
    {
        foreach (var key in source.Resources.Keys.OfType<string>().Where(k => k.StartsWith("Tone", System.StringComparison.Ordinal)))
            Resources[key] = source.Resources[key];
    }

    private void Header_Drag(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { e.Handled = true; Close(); }
    }
}
