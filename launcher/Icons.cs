using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace GimzzyLauncher
{
    // The approved design's icons: 24-unit strokes (Stroke), the navigation's second tone (Fill, drawn at 22 %), section icons (Section).
    public static class Icons
    {
        public static readonly Dictionary<string, string> Stroke = new Dictionary<string, string>
        {
            ["home"] = "M3.5 10.5 12 4l8.5 6.5M6 9v10.5h4.5v-5h3v5H18V9",
            ["grafica"] = "M3 5.5h18v11H3zM9 20h6M12 16.5V20M6.5 13.5l3.5-3.5 2.5 2.5 2-2 3 3",
            ["controlli"] = "M7 9.5h4M9 7.5v4M15 10h.01M17.5 11.5h.01M6.5 6h11a4 4 0 0 1 3.9 4.9l-1.1 5a2.6 2.6 0 0 1-4.6 1L14 15h-4l-1.7 1.9a2.6 2.6 0 0 1-4.6-1l-1.1-5A4 4 0 0 1 6.5 6z",
            ["avvio"] = "M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18zM10 8.5v7l5.5-3.5z",
            ["aggiornamenti"] = "M12 3.5v11M7.5 10l4.5 4.5 4.5-4.5M4.5 17v3h15v-3",
            ["motore"] = "M12 2.5l8.5 4.8v9.4L12 21.5l-8.5-4.8V7.3zM12 12l8.5-4.7M12 12v9.5M12 12L3.5 7.3",
            ["fix"] = "M14.7 6.3a4 4 0 0 0-5.4 5.4L3 18l3 3 6.3-6.3a4 4 0 0 0 5.4-5.4l-2.5 2.5-2.4-.6-.6-2.4z",
            ["shader"] = "M12 3l9 5-9 5-9-5zM3 13l9 5 9-5M3 17.5l9 5 9-5",
            ["salvataggi"] = "M5 3h11l3 3v15H5zM8 3v5h7V3M8 14h8M8 17.5h5",
            ["hardware"] = "M8 3v3M16 3v3M8 18v3M16 18v3M3 8h3M3 16h3M18 8h3M18 16h3M6 6h12v12H6zM10 10h4v4h-4z",
            ["diagnostica"] = "M3 12h4l2.5-6 4 12 2.5-6H21",
            ["impostazioni"] = "M12 9a3 3 0 1 0 0 6 3 3 0 0 0 0-6zM19.4 13.5l1.6 1.2-2 3.4-1.9-.7a7 7 0 0 1-2 1.2L14.8 21h-4l-.3-2.4a7 7 0 0 1-2-1.2l-1.9.7-2-3.4 1.6-1.2a7 7 0 0 1 0-2.4L4.6 9.9l2-3.4 1.9.7a7 7 0 0 1 2-1.2L10.8 3.6h4l.3 2.4a7 7 0 0 1 2 1.2l1.9-.7 2 3.4-1.6 1.2a7 7 0 0 1 0 2.4z",
            ["azione"] = "M13 3L5 14h6l-1 7 8-11h-6z",
            ["ok"] = "M5 12.5l4.5 4.5L19 7.5",
            ["warn"] = "M12 7v6M12 17h.01",
            ["wait"] = "M12 12h.01",
            ["download"] = "M12 3.5v10M8 9.5l4 4 4-4M4 15.5v3.5h16v-3.5M7 15.5h.01",
            ["porte"] = "M3.5 5h7v6h-7zM13.5 5h7v6h-7zM3.5 13h7v6h-7zM13.5 13h7v6h-7z",
            ["check"] = "M5 12.5l4.5 4.5L19 7.5",
            ["x"] = "M6 6l12 12M18 6 6 18",
            ["pause"] = "M8 5v14M16 5v14",
            ["play"] = "M7 4.5v15l12-7.5z",
            ["restart"] = "M4 12a8 8 0 1 0 2.3-5.6M4 4v4h4",
            ["collapse"] = "M15 6l-6 6 6 6",
            ["expand"] = "M9 6l6 6-6 6",
            ["info"] = "M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18zM12 11v6M12 7.5h.01",
            ["keyb"] = "M3 6h18v12H3zM7 10h.01M11 10h.01M15 10h.01M7 14h10",
            ["film"] = "M4 5h16v14H4zM8 5v14M16 5v14M4 9h4M4 13h4M16 9h4M16 13h4",
            ["bolt"] = "M13 3L5 14h6l-1 7 8-11h-6z",
        };
        public static readonly Dictionary<string, string> Fill = new Dictionary<string, string>
        {
            ["home"] = "M6 9l6-4.6L18 9v10.5h-4.5v-5h-3v5H6z",
            ["grafica"] = "M3 5.5h18v11H3z",
            ["controlli"] = "M6.5 6h11a4 4 0 0 1 3.9 4.9l-1.1 5a2.6 2.6 0 0 1-4.6 1L14 15h-4l-1.7 1.9a2.6 2.6 0 0 1-4.6-1l-1.1-5A4 4 0 0 1 6.5 6z",
            ["avvio"] = "M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18z",
            ["aggiornamenti"] = "M4.5 17h15v3h-15z",
            ["motore"] = "M12 2.5l8.5 4.8L12 12 3.5 7.3z",
            ["fix"] = "M9.3 11.7L3 18l3 3 6.3-6.3z",
            ["shader"] = "M12 3l9 5-9 5-9-5z",
            ["salvataggi"] = "M5 3h11l3 3v15H5z",
            ["hardware"] = "M6 6h12v12H6z",
            ["diagnostica"] = "M3 12h4l2.5-6 4 12 2.5-6H21v8H3z",
            ["impostazioni"] = "M12 9a3 3 0 1 0 0 6 3 3 0 0 0 0-6z",
            ["download"] = "M4 15.5h16V19H4z",
            ["porte"] = "M3.5 5h7v6h-7z",
        };
        public static readonly Dictionary<string, string> Section = new Dictionary<string, string>
        {
            ["qualita"] = "M12 3l2.2 5.3L20 9l-4.4 3.8L17 18.5 12 15.6 7 18.5l1.4-5.7L4 9l5.8-.7z",
            ["schermo"] = "M3 5.5h18v11H3zM9 20h6M12 16.5V20M6.5 13.5l3.5-3.5 2.5 2.5 2-2 3 3",
            ["upscaling"] = "M7 17L17 7M9 7h8v8",
            ["immagine"] = "M4 5h16v14H4zM4 15l5-5 4 4 3-3 4 4M15 9h.01",
            ["memoria"] = "M8 3v3M16 3v3M8 18v3M16 18v3M3 8h3M3 16h3M18 8h3M18 16h3M6 6h12v12H6zM10 10h4v4h-4z",
            ["rt"] = "M12 4V2M12 22v-2M4 12H2M22 12h-2M6 6L4.6 4.6M19.4 19.4L18 18M18 6l1.4-1.4M4.6 19.4L6 18M12 7a5 5 0 1 0 0 10 5 5 0 0 0 0-10z",
            ["driver"] = "M8 3v3M16 3v3M8 18v3M16 18v3M3 8h3M3 16h3M18 8h3M18 16h3M6 6h12v12H6zM10 10h4v4h-4z",
            ["controller"] = "M7 9.5h4M9 7.5v4M15 10h.01M17.5 11.5h.01M6.5 6h11a4 4 0 0 1 3.9 4.9l-1.1 5a2.6 2.6 0 0 1-4.6 1L14 15h-4l-1.7 1.9a2.6 2.6 0 0 1-4.6-1l-1.1-5A4 4 0 0 1 6.5 6z",
            ["mouse"] = "M12 3a6 6 0 0 0-6 6v6a6 6 0 0 0 12 0V9a6 6 0 0 0-6-6zM12 3v6M6 9h12",
            ["avv"] = "M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18zM10 8.5v7l5.5-3.5z",
            ["audio"] = "M4 9h4l5-4v14l-5-4H4zM16.5 8.5a5 5 0 0 1 0 7M19 6a8.5 8.5 0 0 1 0 12",
            ["motoreupd"] = "M12 2.5l8.5 4.8v9.4L12 21.5l-8.5-4.8V7.3zM12 12l8.5-4.7M12 12v9.5M12 12L3.5 7.3",
            ["launcherupd"] = "M12 3.5v11M7.5 10l4.5 4.5 4.5-4.5M4.5 17v3h15v-3",
            ["inst"] = "M12 2.5l8.5 4.8v9.4L12 21.5l-8.5-4.8V7.3zM12 12l8.5-4.7M12 12v9.5M12 12L3.5 7.3",
            ["files"] = "M4 6h6l2 2h8v11H4z",
            ["stato"] = "M5 12.5l4.5 4.5L19 7.5",
            ["comp"] = "M12 3l9 5-9 5-9-5zM3 13l9 5 9-5M3 17.5l9 5 9-5",
            ["spazio"] = "M4 6h16v12H4zM4 14h16M7 17h.01",
            ["pulizia"] = "M4 7h16M9 7V4h6v3M6 7l1 13h10l1-13",
            ["inuso"] = "M5 3h11l3 3v15H5zM8 3v5h7V3M8 14h8M8 17.5h5",
            ["ripristina"] = "M4 12a8 8 0 1 0 2.3-5.6M4 4v4h4",
            ["auto"] = "M12 6v6l4 2M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18z",
            ["now"] = "M8 3v3M16 3v3M8 18v3M16 18v3M3 8h3M3 16h3M18 8h3M18 16h3M6 6h12v12H6zM10 10h4v4h-4z",
            ["bench"] = "M4 18a8 8 0 1 1 16 0M12 18l4-6",
            ["check"] = "M3 12h4l2.5-6 4 12 2.5-6H21",
            ["repair"] = "M14.7 6.3a4 4 0 0 0-5.4 5.4L3 18l3 3 6.3-6.3a4 4 0 0 0 5.4-5.4l-2.5 2.5-2.4-.6-.6-2.4z",
            ["gen"] = "M12 9a3 3 0 1 0 0 6 3 3 0 0 0 0-6zM19.4 13.5l1.6 1.2-2 3.4-1.9-.7a7 7 0 0 1-2 1.2L14.8 21h-4l-.3-2.4a7 7 0 0 1-2-1.2l-1.9.7-2-3.4 1.6-1.2a7 7 0 0 1 0-2.4L4.6 9.9l2-3.4 1.9.7a7 7 0 0 1 2-1.2L10.8 3.6h4l.3 2.4a7 7 0 0 1 2 1.2l1.9-.7 2 3.4-1.6 1.2a7 7 0 0 1 0 2.4z",
            ["aspetto"] = "M12 3a9 9 0 1 0 0 18c1.5 0 2-1 2-2s-1-1.5-1-2.5 1-1.5 2-1.5h2a4 4 0 0 0 4-4c0-4.4-4-8-9-8zM7.5 11h.01M10 7.5h.01M15 7.5h.01",
            ["cartelle"] = "M4 6h6l2 2h8v11H4z",
            ["info"] = "M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18zM12 11v6M12 7.5h.01",
            ["sicurezza"] = "M12 3l7.5 3v6c0 4.5-3.2 7.7-7.5 9-4.3-1.3-7.5-4.5-7.5-9V6zM9 12l2.2 2.2L15.5 10",
            ["novita"] = "M12 3l2.2 5.3L20 9l-4.4 3.8L17 18.5 12 15.6 7 18.5l1.4-5.7L4 9l5.8-.7z",
            ["pacchetti"] = "M12 3l8 4.5v9L12 21l-8-4.5v-9zM4 7.5l8 4.5 8-4.5M12 12v9",
            ["dlopt"] = "M4 7h10M18 7h2M4 17h4M12 17h8M16 5v4M10 15v4",
            ["booster"] = "M13 3L5 14h6l-1 7 8-11h-6z",
            ["perfeng"] = "M4 18a8 8 0 1 1 16 0M12 18l4-6",
            ["access"] = "M12 4.5a1.5 1.5 0 1 0 0 .01M5 8l7 1.5L19 8M12 9.5V14l-3 6M12 14l3 6",
            ["catalog"] = "M4 5h16M4 10h16M4 15h10M4 20h7",
        };

        static readonly Dictionary<string, Geometry> cache = new Dictionary<string, Geometry>();
        public static Geometry Geo(string d)
        {
            if (string.IsNullOrEmpty(d)) return Geometry.Empty;
            if (cache.TryGetValue(d, out var g)) return g;
            g = Geometry.Parse(d); g.Freeze(); cache[d] = g; return g;
        }
        // an icon drawn like the design's inline SVG: viewBox 24, round caps and joins, stroke in the given width
        public static FrameworkElement Draw(string d, double size, Brush stroke, double width = 1.7, string fill = null, double fillOpacity = .22)
        {
            var g = new Grid { Width = size, Height = size, IsHitTestVisible = false };
            var c = new Canvas { Width = 24, Height = 24 };
            if (fill != null) c.Children.Add(new Path { Data = Geo(fill), Fill = stroke, Opacity = fillOpacity });
            c.Children.Add(new Path { Data = Geo(d), Stroke = stroke, StrokeThickness = width, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round });
            g.Children.Add(new Viewbox { Child = c, Stretch = Stretch.Uniform });
            return g;
        }
        public static FrameworkElement Solid(string d, double size, Brush fill)
        {
            var c = new Canvas { Width = 24, Height = 24 };
            c.Children.Add(new Path { Data = Geo(d), Fill = fill });
            return new Viewbox { Child = c, Width = size, Height = size, IsHitTestVisible = false };
        }
    }
}
