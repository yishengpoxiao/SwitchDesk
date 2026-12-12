using System.Windows;
using System.Windows.Media;

namespace SwitchDesk.App;

/// <summary>Shared vector illustrations for the first-run screen and games without a cover.</summary>
public static class DawnArtwork
{
    private static readonly DrawingImage[] Covers =
    [
        Landscape(0, "#53899A", "#FFE1A1", "#81AD9F", "#3C7475", "#153F47"),
        Landscape(1, "#29285F", "#EC8B87", "#955A91", "#504276", "#211E4A"),
        Landscape(2, "#5D91CD", "#FFDFB8", "#9FA6C7", "#55699A", "#243961"),
        Landscape(0, "#CA5962", "#FFD578", "#D16C4D", "#974054", "#462540"),
        Landscape(2, "#32858E", "#FFE5AD", "#6FB0A6", "#287884", "#124057"),
        Landscape(1, "#172753", "#71C2CD", "#508DA9", "#285986", "#142E54"),
        Landscape(0, "#316270", "#CCEB9F", "#79AE83", "#40766B", "#173F42"),
        Landscape(2, "#BD6285", "#FFCA8B", "#BA6A80", "#843E62", "#46274C")
    ];

    public static DrawingImage Handheld { get; } = Draw(400, 190, dc =>
    {
        var ink = Paint("#242939");
        dc.DrawEllipse(Paint("#160F223F"), null, new(200, 164), 148, 10);
        dc.DrawRoundedRectangle(ink, null, new(66, 20, 268, 140), 32, 32);
        dc.DrawRoundedRectangle(Paint("#FF8052"), null, new(67, 20, 266, 135), 30, 30);
        dc.DrawRoundedRectangle(Paint("#FC5737"), null, new(245, 20, 88, 135), 30, 30);
        dc.DrawRectangle(ink, null, new(111, 20, 178, 138));
        dc.DrawRoundedRectangle(Paint("#121827"), null, new(117, 29, 166, 117), 8, 8);
        dc.PushClip(new RectangleGeometry(new(122, 34, 156, 107), 5, 5));
        dc.DrawImage(Covers[3], new(122, 7, 156, 156));
        dc.Pop();
        foreach (var p in new Point[] { new(89, 60), new(311, 111) })
        {
            dc.DrawEllipse(Paint("#5B2026"), null, p + new Vector(0, 2), 13, 13);
            dc.DrawEllipse(ink, null, p, 13, 13);
            dc.DrawEllipse(Paint("#40475A"), new Pen(Paint("#545D74"), 1), p, 9, 9);
        }
        foreach (var delta in new Vector[] { new(-10, 0), new(10, 0), new(0, -10), new(0, 10) })
        {
            dc.DrawEllipse(ink, null, new Point(311, 63) + delta, 4, 4);
            dc.DrawEllipse(ink, null, new Point(89, 108) + delta, 4, 4);
        }
        dc.DrawRoundedRectangle(ink, null, new(96, 34, 10, 3), 1, 1);
        dc.DrawRectangle(ink, null, new(294, 35, 10, 3));
        dc.DrawRectangle(ink, null, new(297.5, 31.5, 3, 10));
        foreach (var p in new Point[] { new(33, 78), new(356, 35), new(374, 121) })
        {
            dc.PushTransform(new TranslateTransform(p.X, p.Y));
            Shape(dc, Paint("#FF955E"), "M0,-11 Q1,-1 10,0 Q1,1 0,11 Q-1,1 -10,0 Q-1,-1 0,-11Z");
            dc.Pop();
        }
    });

    public static ImageSource Cover(string key)
    {
        uint seed = 0;
        foreach (var c in key) seed = unchecked(seed * 31 + c);
        return Covers[seed % Covers.Length];
    }

    private static SolidColorBrush Paint(string value) => new((Color)ColorConverter.ConvertFromString(value));
    private static void Shape(DrawingContext dc, Brush fill, string data) => dc.DrawGeometry(fill, null, Geometry.Parse(data));

    private static DrawingImage Draw(int width, int height, Action<DrawingContext> paint)
    {
        var group = new DrawingGroup { ClipGeometry = new RectangleGeometry(new Rect(0, 0, width, height)) };
        using (var dc = group.Open())
        {
            dc.DrawRectangle(Brushes.Transparent, null, new(0, 0, width, height));
            paint(dc);
        }
        var image = new DrawingImage(group);
        image.Freeze();
        return image;
    }

    private static DrawingImage Landscape(int scene, string sky, string horizon, string far, string near, string foreground) =>
        Draw(256, 256, dc =>
        {
            var light = Paint("#FFF0C3");
            var distant = Paint(far);
            var middle = Paint(near);
            var front = Paint(foreground);
            dc.DrawRectangle(new LinearGradientBrush(Paint(sky).Color, Paint(horizon).Color, new(0, 0), new(0, .63)), null, new(0, 0, 256, 256));
            if (scene == 1)
            {
                for (var i = 0; i < 70; i++)
                {
                    var r = i % 7 == 0 ? 1.2 : .56;
                    dc.DrawEllipse(Brushes.White, null, new((i * 43 + 17) % 256, (i * i * 19 + 17 * i) % 117), r, r);
                }
                dc.PushTransform(new RotateTransform(-24, 134, 89));
                dc.DrawEllipse(null, new Pen(light, 4), new(134, 89), 99, 13);
                dc.DrawEllipse(new LinearGradientBrush(light.Color, Paint("#EB7C72").Color, 50), null, new(134, 89), 55, 55);
                Shape(dc, Paint("#4CFFFADE"), "M81,74 Q132,90 185,68 L188,81 Q140,101 79,87Z");
                Shape(dc, light, "M35,89 C45,112 225,112 233,89 C210,102 61,102 35,89Z");
                dc.Pop();
                Shape(dc, distant, "M0,150 L43,113 92,162 130,145 172,167 220,129 256,140 V256 H0Z");
                Shape(dc, middle, "M0,126 L77,176 109,165 149,192 207,158 256,167 V256 H0Z");
                Shape(dc, front, "M0,230 L47,201 76,206 102,218 154,198 191,192 235,166 256,165 V256 H0Z");
                Shape(dc, front, "M182,197 L188,142 192,153 198,187 199,196Z M154,202 L164,174 172,202Z");
                return;
            }
            var sun = scene == 2 ? new Point(82, 105) : new Point(149, 92);
            dc.DrawEllipse(Paint("#29FFF9CF"), null, sun, 63, 63);
            dc.DrawEllipse(Paint("#37FFF9CF"), null, sun, 51, 51);
            dc.DrawEllipse(light, null, sun, 39, 39);
            Shape(dc, Paint("#8AFFF4DD"), "M-5,63 H102 Q98,58 82,59 C72,47 57,48 54,54 Q26,51 22,61Z M170,83 H260 V76 Q243,72 235,76 Q211,62 200,78Z");
            Shape(dc, middle, "M60,35 Q67,33 71,39 Q76,32 84,32 Q73,38 71,44 Q68,39 60,35Z M91,45 Q96,43 99,48 Q102,44 108,44 L99,51Z");
            if (scene == 2)
            {
                Shape(dc, distant, "M0,143 L30,116 52,128 102,146 146,131 176,115 216,140 256,123 V256 H0Z");
                dc.DrawRectangle(new LinearGradientBrush(distant.Color, middle.Color, 90), null, new(0, 149, 256, 107));
                for (var i = 0; i < 16; i++)
                    dc.DrawRectangle(light, null, new(61 + i * 13 % 31, 150 + i * 5, 35 - i, 1.6));
                Shape(dc, front, "M128,172 L165,144 210,138 231,121 256,115 V256 H0 V216 L43,226 76,214 137,208 176,183Z");
                Shape(dc, light, "M172,147 L179,85 H193 L201,143Z");
                Shape(dc, Paint("#D84E3A"), "M174,128 L176,112 197,103 199,119Z M172,77 L186,65 200,77Z");
                Shape(dc, front, "M173,91 H199 V86 H195 V77 H191 V86 H181 V77 H177 V86 H173Z M184,69 H188 V57 H184Z");
                return;
            }
            Shape(dc, distant, "M0,127 L44,87 74,119 105,100 145,130 193,86 226,108 256,90 V256 H0Z");
            Shape(dc, middle, "M0,104 L39,128 82,142 106,154 147,157 184,142 212,135 256,109 V256 H0Z");
            Shape(dc, Paint(horizon), "M128,158 Q186,169 116,179 Q69,185 130,192 Q222,204 170,231 L92,256 H20 Q231,211 107,198 Q43,184 110,176 Q166,169 128,158Z");
            Shape(dc, front, "M0,147 L61,197 105,208 0,245Z M256,161 L207,201 163,229 70,256 H256Z");
            for (var i = 0; i < 24; i++)
            {
                var x = i % 2 == 0 ? i * 4 : 256 - i * 3;
                var h = (107 - i * 4) * (i % 3 == 0 ? 1 : .68);
                dc.PushTransform(new TranslateTransform(x, 169 + i * 2.4));
                dc.PushTransform(new ScaleTransform(h / 90, h / 90));
                Shape(dc, front, "M0,-90 L-10,-56 -5,-59 -15,-34 -7,-39 -20,-8 -2,-13 -2,4 2,4 2,-13 20,-8 7,-39 15,-34 5,-59 10,-56Z");
                dc.Pop(); dc.Pop();
            }
        });
}
