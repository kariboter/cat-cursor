using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Gdi = System.Drawing;
using Gdi2D = System.Drawing.Drawing2D;
using static CatCursor.WinUI.FrameNative;

namespace CatCursor.WinUI;

internal static class FrameContours
{
    internal static Contour Oval(double x, double y, double radiusX, double radiusY)
    {
        double dx = radiusX * .552285;
        double dy = radiusY * .552285;
        return new Contour(x + radiusX, y,
            new(x + radiusX, y + dy, x + dx, y + radiusY, x, y + radiusY),
            new(x - dx, y + radiusY, x - radiusX, y + dy, x - radiusX, y),
            new(x - radiusX, y - dy, x - dx, y - radiusY, x, y - radiusY),
            new(x + dx, y - radiusY, x + radiusX, y - dy, x + radiusX, y));
    }

    internal readonly record struct Curve(Point Control1, Point Control2, Point End)
    {
        public Curve(double x1, double y1, double x2, double y2, double x, double y)
            : this(new Point(x1, y1), new Point(x2, y2), new Point(x, y)) { }
    }

    internal sealed class Contour(Point start, Curve[] curves)
    {
        public Contour(double x, double y, params Curve[] curves) : this(new Point(x, y), curves) { }

        public double MinimumY
        {
            get
            {
                double minimum = start.Y;
                foreach (Curve curve in curves)
                    minimum = Math.Min(minimum, Math.Min(curve.End.Y, Math.Min(curve.Control1.Y, curve.Control2.Y)));
                return minimum;
            }
        }

        public Contour Transform(double scaleX, double scaleY, double pivotX, double pivotY)
        {
            Point Apply(Point point) => new(pivotX + (point.X - pivotX) * scaleX, pivotY + (point.Y - pivotY) * scaleY);
            return new Contour(Apply(start), Array.ConvertAll(curves, curve =>
                new Curve(Apply(curve.Control1), Apply(curve.Control2), Apply(curve.End))));
        }

        public PathGeometry Geometry()
        {
            var figure = new PathFigure { StartPoint = start, IsClosed = true, IsFilled = true };
            foreach (Curve curve in curves)
                figure.Segments.Add(new BezierSegment { Point1 = curve.Control1, Point2 = curve.Control2, Point3 = curve.End });

            var geometry = new PathGeometry { FillRule = FillRule.Nonzero };
            geometry.Figures.Add(figure);
            return geometry;
        }

        public Gdi2D.GraphicsPath DrawingGeometry()
        {
            static Gdi.PointF Convert(Point point) => new((float)point.X, (float)point.Y);
            var path = new Gdi2D.GraphicsPath(Gdi2D.FillMode.Winding);
            Point previous = start;
            foreach (Curve curve in curves)
            {
                path.AddBezier(Convert(previous), Convert(curve.Control1), Convert(curve.Control2), Convert(curve.End));
                previous = curve.End;
            }
            path.CloseFigure();
            return path;
        }

        public PointI[] Flatten(double scale, PointI offset)
        {
            const int samplesPerCurve = 24;
            PointI Project(Point point) => new(offset.X + (int)Math.Round(point.X * scale), offset.Y + (int)Math.Round(point.Y * scale));
            var points = new List<PointI>(1 + curves.Length * samplesPerCurve) { Project(start) };
            Point previous = start;
            foreach (Curve curve in curves)
            {
                for (int step = 1; step <= samplesPerCurve; step++)
                {
                    double t = (double)step / samplesPerCurve;
                    double remaining = 1 - t;
                    double a = remaining * remaining * remaining;
                    double b = 3 * t * remaining * remaining;
                    double c = 3 * t * t * remaining;
                    double d = t * t * t;
                    var position = new Point(a * previous.X + b * curve.Control1.X + c * curve.Control2.X + d * curve.End.X,
                        a * previous.Y + b * curve.Control1.Y + c * curve.Control2.Y + d * curve.End.Y);
                    PointI point = Project(position);
                    if (point.X != points[^1].X || point.Y != points[^1].Y)
                        points.Add(point);
                }
                previous = curve.End;
            }

            return points.ToArray();
        }
    }

    // The closed cubic outlines share the application's 1056 × 700 DIP coordinate space.
    internal static readonly Contour CatEar = new(70, 99,
        new(73, 74, 76, 35, 83, 15),
        new(87, 4, 95, 4, 106, 10),
        new(137, 27, 175, 60, 211, 96));

    internal static readonly Contour MarmaladeEar = new(67, 101,
        new(70, 60, 75, 29, 86, 13),
        new(92, 3, 104, 7, 114, 13),
        new(153, 33, 187, 65, 216, 99));

    internal static readonly Contour TuxedoEar = new(74, 100,
        new(76, 76, 76, 40, 78, 20),
        new(79, 10, 86, 8, 96, 13),
        new(136, 34, 168, 63, 206, 99));

    internal static readonly Contour SiameseEar = new(77, 99,
        new(77, 80, 83, 24, 93, 9),
        new(97, 3, 103, 1, 108, 6),
        new(140, 27, 176, 65, 201, 97));

    internal static readonly Contour SmokeEar = new(69, 100,
        new(67, 80, 71, 66, 75, 54),
        new(76, 57, 78, 59, 81, 60),
        new(80, 48, 80, 26, 91, 17),
        new(103, 6, 126, 16, 145, 30),
        new(171, 49, 194, 73, 214, 98));

    internal static readonly Contour CatInner = new(86, 96,
        new(90, 72, 90, 42, 98, 29),
        new(101, 24, 105, 25, 112, 30),
        new(139, 49, 164, 71, 185, 95));

    internal static readonly Contour CatEarSheen = new(91, 77,
        new(93, 60, 94, 41, 101, 34),
        new(106, 31, 112, 36, 119, 43),
        new(111, 40, 104, 40, 102, 52),
        new(99, 64, 96, 72, 91, 77));

    internal static readonly Contour CatStripe = new(126, 43,
        new(143, 49, 162, 63, 170, 72),
        new(155, 70, 139, 63, 126, 62),
        new(133, 58, 130, 53, 126, 43));

    internal static readonly Contour CalicoPatch = new(95, 50,
        new(111, 58, 123, 53, 139, 59),
        new(145, 61, 160, 69, 171, 81),
        new(148, 77, 132, 83, 118, 80),
        new(108, 78, 98, 82, 91, 89),
        new(92, 79, 95, 61, 95, 50));

    internal static readonly Contour SantaEar = new(75, 98,
        new(77, 72, 86, 50, 93, 32),
        new(80, 20, 91, 5, 107, 3),
        new(120, 1, 128, 10, 128, 22),
        new(154, 30, 180, 39, 193, 63),
        new(204, 65, 215, 83, 217, 96));

    internal static readonly Contour SantaShadow = new(111, 28,
        new(126, 26, 149, 34, 166, 46),
        new(153, 43, 135, 47, 123, 55),
        new(123, 44, 119, 36, 111, 28));

    internal static readonly Contour SantaTrim = new(85, 88,
        new(90, 74, 102, 66, 121, 67),
        new(132, 60, 141, 63, 153, 63),
        new(166, 58, 180, 62, 187, 67),
        new(201, 68, 208, 81, 210, 94),
        new(165, 97, 124, 92, 85, 88));

    internal static readonly Contour FoxEar = new(65, 99,
        new(70, 66, 70, 29, 79, 9),
        new(83, 1, 88, 1, 96, 6),
        new(132, 27, 166, 55, 181, 67),
        new(194, 76, 208, 86, 215, 98));

    internal static readonly Contour FoxTip = new(73, 56,
        new(76, 37, 76, 19, 83, 10),
        new(87, 4, 90, 5, 96, 9),
        new(107, 16, 123, 28, 138, 39),
        new(118, 38, 101, 48, 94, 58),
        new(86, 55, 80, 54, 73, 56));

    internal static readonly Contour FoxInner = new(87, 96,
        new(91, 76, 92, 53, 98, 36),
        new(100, 29, 105, 28, 111, 31),
        new(135, 45, 154, 64, 164, 69),
        new(174, 76, 189, 84, 198, 96));

    internal static readonly Contour BunnyEar = new(123, 99,
        new(113, 84, 105, 61, 104, 38),
        new(103, 17, 107, 2, 125, 1),
        new(144, 0, 157, 13, 167, 30),
        new(181, 53, 185, 77, 181, 99));

    internal static readonly Contour BunnyInner = new(136, 93,
        new(125, 75, 119, 51, 119, 32),
        new(119, 19, 123, 14, 131, 15),
        new(144, 16, 155, 28, 161, 41),
        new(171, 61, 176, 73, 171, 93));

    internal static readonly Contour BunnyHighlight = new(129, 25,
        new(139, 29, 147, 42, 152, 55),
        new(142, 49, 135, 40, 129, 25));

    internal static readonly Contour BearEar = Oval(136, 74, 53, 54);
    internal static readonly Contour BearInner = Oval(136, 74, 33, 34);

    internal static readonly Contour PuppyEar = new(191, 93,
        new(170, 94, 137, 104, 112, 104),
        new(88, 104, 72, 99, 69, 85),
        new(67, 65, 79, 39, 94, 24),
        new(107, 11, 124, 9, 146, 12),
        new(179, 17, 208, 57, 214, 85),
        new(209, 90, 200, 92, 191, 93));

    internal static readonly Contour PuppyInner = new(126, 96,
        new(105, 98, 83, 96, 81, 83),
        new(84, 63, 95, 44, 114, 35),
        new(131, 28, 144, 34, 151, 42),
        new(135, 52, 127, 67, 126, 96));

    internal static readonly Contour FrogEye = Oval(135, 64, 53, 49);

    internal static readonly Contour CatTail = new(939, 564,
        new(991, 566, 1015, 548, 1008, 505),
        new(1004, 483, 990, 453, 989, 430),
        new(987, 395, 1007, 373, 1025, 363),
        new(1046, 351, 1060, 381, 1039, 396),
        new(1025, 408, 1021, 423, 1024, 439),
        new(1029, 462, 1046, 485, 1050, 513),
        new(1060, 574, 1016, 616, 941, 614));

    internal static readonly Contour CatTailTip = new(991, 418,
        new(994, 397, 1007, 377, 1026, 365),
        new(1044, 355, 1057, 378, 1038, 394),
        new(1028, 403, 1024, 414, 1023, 424),
        new(1018, 418, 1016, 426, 1011, 422),
        new(1005, 416, 1001, 421, 991, 418));

    internal static readonly Contour CatTailHighlight = new(997, 412,
        new(1002, 390, 1017, 378, 1028, 375),
        new(1037, 372, 1040, 378, 1033, 382),
        new(1017, 389, 1007, 401, 997, 412));

    internal static readonly Contour CalicoTailPatch = new(1005, 487,
        new(1015, 488, 1018, 476, 1024, 478),
        new(1035, 481, 1040, 496, 1046, 508),
        new(1049, 523, 1050, 531, 1050, 536),
        new(1038, 529, 1024, 534, 1011, 532),
        new(1012, 517, 1008, 500, 1005, 487));

    internal static readonly Contour SantaTailRibbon = new(991, 421,
        new(1001, 420, 1015, 423, 1023, 430),
        new(1022, 435, 1023, 442, 1025, 446),
        new(1013, 438, 1000, 433, 990, 434));

    internal static readonly Contour FluffyTail = new(941, 550,
        new(975, 549, 994, 529, 994, 502),
        new(994, 479, 980, 455, 980, 430),
        new(979, 399, 994, 371, 1021, 365),
        new(1046, 359, 1058, 377, 1045, 394),
        new(1033, 406, 1028, 418, 1031, 438),
        new(1034, 464, 1054, 493, 1054, 521),
        new(1054, 574, 1009, 611, 941, 607));

    internal static readonly Contour TailStripeHigh = new(982, 418,
        new(988, 411, 1000, 410, 1016, 414),
        new(1022, 415, 1029, 420, 1029, 423),
        new(1019, 424, 998, 426, 981, 435));

    internal static readonly Contour TailStripeMiddle = new(986, 456,
        new(997, 446, 1021, 445, 1033, 449),
        new(1036, 455, 1038, 460, 1039, 464),
        new(1020, 460, 1003, 465, 990, 470));

    internal static readonly Contour TailStripeLow = new(995, 495,
        new(1011, 490, 1039, 491, 1051, 505),
        new(1052, 510, 1053, 515, 1053, 520),
        new(1037, 511, 1008, 508, 995, 510));

    internal static readonly Contour FoxTail = new(938, 523,
        new(968, 517, 968, 475, 976, 431),
        new(983, 387, 1008, 347, 1041, 333),
        new(1047, 331, 1051, 333, 1051, 338),
        new(1049, 362, 1048, 382, 1053, 402),
        new(1056, 418, 1056, 437, 1051, 456),
        new(1042, 507, 1016, 580, 941, 595));

    internal static readonly Contour FoxTailTip = new(978, 433,
        new(986, 393, 1008, 350, 1042, 335),
        new(1046, 333, 1049, 335, 1049, 339),
        new(1047, 362, 1047, 383, 1051, 403),
        new(1054, 419, 1053, 436, 1050, 449),
        new(1038, 446, 1027, 443, 1015, 448),
        new(1017, 441, 1018, 436, 1018, 429),
        new(1009, 433, 997, 437, 984, 439),
        new(984, 436, 982, 434, 978, 433));

    internal static readonly Contour BunnyTail = new(941, 524,
        new(956, 512, 966, 506, 976, 510),
        new(988, 502, 1007, 507, 1012, 517),
        new(1026, 520, 1033, 537, 1028, 550),
        new(1033, 563, 1023, 580, 1011, 584),
        new(1004, 596, 985, 599, 975, 593),
        new(964, 598, 952, 594, 943, 586));

    internal static readonly Contour BunnyTailShade = new(952, 566,
        new(974, 579, 1009, 578, 1025, 553),
        new(1028, 565, 1019, 579, 1009, 582),
        new(999, 593, 987, 596, 975, 590),
        new(968, 594, 956, 592, 951, 587));

    internal static readonly Contour PuppyTail = new(945, 560,
        new(971, 557, 990, 541, 1000, 513),
        new(1006, 499, 1012, 478, 1027, 477),
        new(1040, 476, 1045, 488, 1042, 501),
        new(1032, 550, 995, 586, 945, 598));

    internal static readonly Contour PuppyTailTip = new(1001, 515,
        new(1007, 500, 1013, 480, 1027, 479),
        new(1038, 478, 1043, 489, 1040, 501),
        new(1039, 506, 1036, 515, 1033, 520),
        new(1024, 519, 1014, 511, 1001, 515));

    internal static readonly Contour FrogFoot = new(940, 578,
        new(958, 569, 966, 555, 976, 553),
        new(989, 549, 997, 561, 990, 574),
        new(1000, 565, 1008, 574, 1006, 585),
        new(1018, 581, 1023, 595, 1015, 603),
        new(1006, 616, 981, 616, 941, 615));
}
