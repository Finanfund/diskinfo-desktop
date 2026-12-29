using System.Windows;
using System.Windows.Media;

namespace DiskInfo
{
    public sealed class DeviceArt : FrameworkElement
    {
        private static readonly DrawingGroup Hdd = CreateDrawing(true);
        private static readonly DrawingGroup M2 = CreateDrawing(false);
        public bool IsHdd { get; set; }

        protected override void OnRender(DrawingContext dc)
        {
            dc.PushTransform(new ScaleTransform(RenderSize.Width / 64, RenderSize.Height / 42));
            dc.DrawDrawing(IsHdd ? Hdd : M2);
            dc.Pop();
        }

        private static DrawingGroup CreateDrawing(bool hdd)
        {
            var drawing = new DrawingGroup();
            using (var dc = drawing.Open())
            {
                if (hdd) DrawHdd(dc);
                else DrawM2(dc);
            }
            drawing.Freeze();
            return drawing;
        }

        private static Color Tint(string hex) => (Color)ColorConverter.ConvertFromString("#" + hex);
        private static Brush Solid(string hex) => new SolidColorBrush(Tint(hex));
        private static Pen Stroke(string hex, double width) => new Pen(Solid(hex), width);
        private static Brush Gradient(double angle, params string[] colors)
        {
            var brush = new LinearGradientBrush { StartPoint = new Point(0, 0) };
            double radians = angle * System.Math.PI / 180;
            brush.EndPoint = new Point(System.Math.Cos(radians), System.Math.Sin(radians));
            for (int i = 0; i < colors.Length; i++)
                brush.GradientStops.Add(new GradientStop(Tint(colors[i]), (double)i / (colors.Length - 1)));
            return brush;
        }

        private static void DrawM2(DrawingContext dc)
        {
            // A cutout for the screw at left and an M-key at right.
            var board = Geometry.Parse("M5,10 H56 V11 H61 V24 H57 V26 H61 V30 H56 V31 H5 Q3,31 3,29 V24 A3.5,3.5 0 0 0 3,17 V12 Q3,10 5,10 Z");
            dc.PushTransform(new TranslateTransform(0, 2));
            dc.DrawGeometry(Solid("43000000"), Stroke("18000000", 1.6), board);
            dc.Pop();
            dc.PushTransform(new TranslateTransform(0, 1));
            dc.DrawGeometry(Solid("062927"), null, board);
            dc.Pop();
            dc.DrawGeometry(Gradient(90, "117F73", "075850", "063E3D"), Stroke("459C8F", .7), board);
            dc.DrawGeometry(null, Stroke("F1CE77", 1.6), Geometry.Parse("M3,24.5 A4,4 0 0 0 3,16.5"));
            var gold = Gradient(0, "B37B2D", "FFE69F", "DFAC48");
            for (int i = 0; i < 15; i++)
            {
                if (i == 10 || i == 11) continue;
                dc.DrawRectangle(gold, null, new Rect(56, 11.3 + i * 1.25, 5, .94));
            }
            dc.DrawGeometry(null, Stroke("5CC1A0", .5), Geometry.Parse(
                "M5,12 H12 L15,15 H32 M8,29 H22 L24,27 H35 L38,30 H52 L55,27 " +
                "M36,13 L38,11.5 H48 L52,15 H55 M7,27 H16 L19,24 M51,19 H54 L56,17"));
            var chip = Gradient(65, "424E58", "242D35", "151A20");
            foreach (var rect in new[] { new Rect(9,14,11,13), new Rect(22,14,11,13), new Rect(39,15,11,11) })
            {
                dc.DrawRoundedRectangle(chip, Stroke("091618", .9), rect, 1, 1);
                dc.DrawLine(Stroke("869BA4", .55), new Point(rect.Left + .8, rect.Top + .4),
                    new Point(rect.Right - .8, rect.Top + .4));
                dc.DrawEllipse(Solid("839298"), null, new Point(rect.Left + 1.8, rect.Bottom - 1.8), .52, .52);
            }
            foreach (int x in new[] { 35, 52 })
                for (int y = 15; y <= 27; y += 3)
                    dc.DrawRectangle(Gradient(0, "F7E4B9", "9D7849", "FAECCB"), null, new Rect(x, y, 2.3, 1.2));
            for (int i = 0; i < 6; i++)
                dc.DrawEllipse(Solid("E3C06D"), null, new Point(10 + 2.7 * i, 11.9), .58, .58);
        }

        private static void DrawHdd(DrawingContext dc)
        {
            var steel = Gradient(65, "F1F7FD", "94A7B6", "526675", "DAE5F0");
            dc.DrawRoundedRectangle(Solid("44000000"), Stroke("16000000", 2), new Rect(6, 6, 52, 33), 4, 4);
            dc.DrawRoundedRectangle(Solid("25313C"), Stroke("121C24", 1), new Rect(6, 5, 52, 33), 4, 4);
            dc.DrawRoundedRectangle(steel, Stroke("A8B5BF", .75), new Rect(6, 3, 52, 33), 4, 4);
            dc.DrawRoundedRectangle(Gradient(90, "16212C", "405362"), Stroke("283641", .9),
                new Rect(8, 5, 48, 29), 3, 3);
            var center = new Point(24, 19.5);
            var platter = Gradient(25, "5A7188", "B8D1E5", "F5FBFF", "91ACC5", "5D7E9A");
            dc.DrawEllipse(platter, Stroke("0F1B25", 1.4), center, 14.7, 14.7);
            dc.DrawGeometry(Solid("66FFFFFF"), null, Geometry.Parse(
                "M24,19.5 L11,13.4 A14.4,14.4 0 0 1 16,7.5 Z M24,19.5 L37,25.6 A14.4,14.4 0 0 1 32,31.5 Z"));
            dc.DrawEllipse(null, Stroke("B5FFFFFF", .7), center, 14, 14);
            dc.DrawEllipse(null, Stroke("554A6681", .6), center, 12.6, 12.6);
            dc.DrawEllipse(steel, Stroke("374C5E", 1), center, 5, 5);
            dc.DrawEllipse(Solid("2F4255"), Stroke("F7FAFF", .75), center, 2.3, 2.3);
            dc.DrawGeometry(Gradient(90, "ACBBC9", "516270"), Stroke("16232F", .9),
                Geometry.Parse("M42,9 H51 L54,12 V23 L51,26 H42 L40,21 V12 Z"));
            dc.DrawGeometry(Solid("172630"), null, Geometry.Parse("M44,11 H51 V21 H44 Z"));
            dc.DrawGeometry(Gradient(90, "FFF4CF", "D3A354", "805227"), null,
                Geometry.Parse("M46,17 L51,11 Q55,16 52,21 L47,21 Z"));
            dc.DrawGeometry(steel, Stroke("1B303F", .8),
                Geometry.Parse("M31,12 L47,15 L49,20 L45,23 L40,19 L30,14 Z"));
            dc.DrawLine(Stroke("FEFFFF", .85), new Point(31, 12.6), new Point(44, 15.3));
            dc.DrawEllipse(steel, Stroke("243442", 1), new Point(46, 19), 4.2, 4.2);
            dc.DrawEllipse(Solid("243442"), null, new Point(46, 19), 1.8, 1.8);
            foreach (int x in new[] { 10, 54 })
                foreach (int y in new[] { 7, 32 })
                    dc.DrawEllipse(Solid("253542"), Stroke("C0D1DC", .7), new Point(x, y), 1.1, 1.1);
        }
    }
}
