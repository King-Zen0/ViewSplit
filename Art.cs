using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ViewSplit
{
    static class Art
    {
        public static SolidColorBrush Color(string hex)
        {
            SolidColorBrush brush = new SolidColorBrush((System.Windows.Media.Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }

        private static void Fill(DrawingContext d, string color, string path)
        {
            d.DrawGeometry(Color(color), null, Geometry.Parse(path));
        }

        private static RenderTargetBitmap Render(Visual visual, int w, int h)
        {
            RenderTargetBitmap bmp = new RenderTargetBitmap(w, h, 96.0, 96.0, PixelFormats.Pbgra32);
            bmp.Render(visual);
            bmp.Freeze();
            return bmp;
        }

        public static void Welcome(Canvas host)
        {
            DrawingVisual visual = new DrawingVisual();
            using (DrawingContext d = visual.RenderOpen())
            {
                string dark = "#322C69";
                string mid = "#4C4095";
                string light = "#9A87F0";
                string skin = "#FFCEAB";
                string shade = "#DE886E";
                string coat = "#7461DA";

                for (int i = 0; i < 4; i++)
                {
                    double tx = 6 + i * 70;
                    double ty = (i == 0 || i == 3) ? 13 : 7;
                    d.PushTransform(new TranslateTransform(tx, ty));
                    d.PushTransform(new RotateTransform((i - 1.5) * 3.6, 31.0, 46.0));

                    Rect card = new Rect(0.0, 0.0, 62.0, 92.0);
                    d.DrawRoundedRectangle(Color("#1C373171"), null, new Rect(0.0, 4.0, 62.0, 92.0), 9.0, 9.0);
                    d.DrawRoundedRectangle(Color("White"), new Pen(Color("#D6D2ED"), 1.0), card, 9.0, 9.0);
                    d.PushClip(new RectangleGeometry(new Rect(4.0, 4.0, 54.0, 84.0), 6.0, 6.0));
                    d.DrawRectangle(Color((i % 2 == 0) ? "#E9E7FF" : "#E2DFFA"), null, card);

                    if (i == 3)
                    {
                        d.PushTransform(new MatrixTransform(-1.0, 0.0, 0.0, 1.0, 62.0, 0.0));
                    }

                    d.DrawEllipse(Color(dark), null, new Point(34.0, 21.0), 10.0, 10.0);
                    d.DrawEllipse(Color(mid), null, new Point(35.0, 18.0), 7.0, 6.0);
                    Fill(d, "#FD9767", "M24,24 L42,22 L43,27 L24,28 Z");
                    Fill(d, dark, "M13,53 Q7,22 31,24 Q56,23 50,56 L54,66 L9,68 Z");

                    if (i == 0)
                    {
                        Fill(d, skin, "M24,50 H38 V63 L47,69 L30,82 L16,69 L24,63 Z");
                        Fill(d, shade, "M24,53 L38,54 L38,61 L25,69 Z");
                        d.DrawEllipse(Color(skin), null, new Point(31.0, 44.0), 15.0, 17.0);
                        Fill(d, dark, "M12,49 Q8,26 29,25 Q50,22 50,51 Q40,46 38,34 Q34,44 17,44 L15,53 Z");
                        Fill(d, mid, "M15,39 Q16,24 37,27 Q30,36 15,39 Z");
                        Fill(d, dark, "M20,46 L28,47 L26,49 L22,49 Z M42,46 L34,47 L36,49 L40,49 Z");
                        Fill(d, shade, "M30,49 L28,53 L32,53 Z M28,56 H34 L30,57 Z");
                        Fill(d, coat, "M-2,90 L3,73 L22,62 L31,75 L40,62 L58,73 L64,90 Z");
                        Fill(d, dark, "M15,66 L23,60 L35,76 L31,83 Z M24,91 L39,60 L47,67 L34,91 Z");
                        Fill(d, "#F79B6D", "M29,77 L33,73 L37,77 L33,82 Z");
                    }
                    else if (i == 2)
                    {
                        Fill(d, mid, "M14,42 Q14,24 30,26 Q49,26 48,45 Q43,34 39,32 L41,46 L31,33 L26,49 L24,36 Z");
                        Fill(d, coat, "M-3,90 L3,73 L22,62 H40 L59,73 L65,90 Z");
                        Fill(d, light, "M11,68 L16,60 H46 L51,68 L31,82 Z");
                        Fill(d, dark, "M12,50 L19,36 L29,47 L44,40 L51,50 L38,60 L31,71 L24,60 Z");
                        Fill(d, "#F79B6D", "M26,80 L31,74 L36,80 L31,86 Z");
                    }
                    else
                    {
                        Fill(d, skin, "M16,33 L39,34 L40,64 L25,70 L24,59 L14,58 L14,52 L9,50 L14,42 Z");
                        Fill(d, shade, "M24,59 L38,47 L40,61 L26,70 Z");
                        Fill(d, dark, "M11,44 Q11,21 33,25 Q56,26 50,56 L54,64 L40,59 L34,49 L28,40 L28,34 Q20,42 11,44 Z");
                        Fill(d, mid, "M14,39 Q17,22 38,28 L29,30 Z M32,30 Q49,28 48,47 Z");
                        Fill(d, dark, "M15,45 L22,45 L17,48 Z");
                        d.DrawEllipse(Color(skin), null, new Point(32.0, 45.0), 3.5, 4.5);
                        d.DrawEllipse(Color("#F89965"), null, new Point(33.0, 50.0), 2.0, 2.0);
                        Fill(d, coat, "M5,91 L11,75 L23,65 L45,61 L58,76 L64,91 Z");
                        Fill(d, dark, "M16,68 L23,60 L25,66 L43,54 L51,63 L22,76 Z");
                        Fill(d, light, "M23,91 Q31,65 49,76 L58,91 Z");
                    }

                    if (i == 3)
                    {
                        d.Pop();
                    }

                    d.Pop();
                    d.Pop();
                    d.Pop();
                }
            }

            Image img = new Image();
            img.Source = Render(visual, 284, 112);
            img.Width = 284.0;
            img.Height = 112.0;
            host.Children.Add(img);
        }
    }
}
