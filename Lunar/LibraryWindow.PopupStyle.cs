using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Lunar;

public partial class LibraryWindow
{
    private void CopyMenuTheme(ContextMenu menu)
    {
        foreach (var key in Resources.Keys.OfType<string>().Where(k => k.StartsWith("Tone", StringComparison.Ordinal)))
            menu.Resources[key] = Resources[key];
        if (Resources[typeof(ScrollBar)] is Style scrollStyle)
            menu.Resources[typeof(ScrollBar)] = scrollStyle;
    }

    private ContextMenu CreateLunarMenu(UIElement? target = null)
    {
        var menu = new ContextMenu { Style = (Style)Resources["LunarPopup"], Placement = PlacementMode.Bottom };
        if (target != null) menu.PlacementTarget = target;
        else menu.Placement = PlacementMode.MousePoint;
        CopyMenuTheme(menu);
        menu.Opened += (_, _) => CopyMenuTheme(menu);
        return menu;
    }

    private Separator CreateLunarMenuSeparator() => new() { Style = (Style)Resources["LunarPopupSeparator"] };

    private MenuItem CreateLunarMenuItem(string label, bool enabled = true, string? kind = null)
    {
        var item = new MenuItem { Header = label, Style = (Style)Resources["LunarPopupItem"], IsEnabled = enabled };
        string data = (kind ?? label) switch
        {
            "Play" => "M5,3 L13,8 5,13 Z",
            "Play next" => "M3,3 L10,8 3,13 Z M13,3 V13",
            "Add to queue" => "M2,4 H11 M2,8 H9 M2,12 H8 M12,8 V14 M9,11 H15",
            "Add to favorites" or "Remove from favorites" => "M8,14 L2.8,8.7 C-1,4.6 4,0.6 8,5 C12,0.6 17,4.6 13.2,8.7 Z",
            "Add to playlist…" or "+ New playlist" => "M2,4 H10 M2,8 H10 M2,12 H7 M12,8 V14 M9,11 H15",
            "Remove from playlist" => "M2,4 H12 M2,8 H10 M2,12 H8 M10,12 H15",
            "Edit info…" => "M3,11 L11,3 14,6 6,14 2,15 Z M9,5 L12,8",
            "Choose cover…" or "Choose image…" or "Choose playlist cover…" => "M2,2 H14 V14 H2 Z M3,12 L7,8 10,11 12,9 14,11 M5,5 A1,1 0 1 0 7,5 A1,1 0 1 0 5,5",
            "Restore cover" or "Restore embedded cover" or "Remove custom cover" => "M3,7 A5,5 0 1 1 4,12 M3,3 V7 H7",
            "Copy title and artist" => "M5,5 H14 V14 H5 Z M2,11 V2 H11",
            _ => "M2,4 H13 M2,8 H13 M2,12 H9"
        };
        var icon = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(data), Width = 15, Height = 15, Stretch = Stretch.Uniform,
            StrokeThickness = 1.35, StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
            IsHitTestVisible = false
        };
        icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "ToneBCD0AE");
        item.Icon = icon;
        return item;
    }
}
