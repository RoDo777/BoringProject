using System.Drawing.Drawing2D;
using System.ComponentModel;
using System.Diagnostics;

namespace CoreWebView2
{
    public class CatanHexTile
    {
        public int X { get; set; }
        public int Y { get; set; }
        public string TerrainType { get; set; } = string.Empty;
        public int DiceNumber { get; set; }
        public bool HasRobber { get; set; }
    }

    public class CatanBuilding
    {
        public int X { get; set; }
        public int Y { get; set; }
        public int CornerIndex { get; set; } // 0 bis 5
        public int PlayerId { get; set; }
        public bool IsCity { get; set; }
    }

    public class CatanRoad
    {
        public int X1 { get; set; }
        public int Y1 { get; set; }
        public int CornerIndex1 { get; set; }
        public int CornerIndex2 { get; set; }
        public int PlayerId { get; set; }
    }

    public class CatanBoardControl : Control
    {
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public List<CatanHexTile> Tiles { get; set; } = new();

        public CatanBoardControl()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
            BackColor = Color.FromArgb(70, 130, 180);
        }

        public void MoveRobberTo(int targetX, int targetY)
        {
            foreach (var tile in Tiles)
            {
                tile.HasRobber = (tile.X == targetX && tile.Y == targetY);
                if (tile.HasRobber)
                {
                    Debug.WriteLine($"[[Robber]] {DateTime.Now:HH:mm:ss} Räuber bewegt sich auf Feld ({targetX}, {targetY})");
                }
            }
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            if (Tiles == null || Tiles.Count == 0) return;

            // Optimalen Radius aus verfügbarer Breite und Höhe berechnen (mit 20px Rand)
            float padding = 20f;
            float availW = Math.Max(100f, Width - padding * 2f);
            float availH = Math.Max(100f, Height - padding * 2f);

            float radiusByW = availW / (5f * (float)Math.Sqrt(3));
            float radiusByH = availH / 8f;
            float radius = Math.Max(16f, Math.Min(radiusByW, radiusByH));

            float originX = Width / 2f;
            float originY = Height / 2f;

            foreach (var tile in Tiles)
            {
                float cx = originX + radius * ((float)Math.Sqrt(3) * tile.X + (float)Math.Sqrt(3) / 2f * tile.Y);
                float cy = originY + radius * (1.5f * tile.Y);

                PointF[] corners = GetHexCorners(cx, cy, radius);

                using var brush = new SolidBrush(GetTerrainColor(tile.TerrainType));
                g.FillPolygon(brush, corners);

                using var pen = new Pen(Color.FromArgb(40, 40, 40), Math.Max(1.2f, radius * 0.03f));
                g.DrawPolygon(pen, corners);

                if (tile.DiceNumber > 0)
                {
                    DrawNumberChit(g, cx, cy, tile.DiceNumber, radius);
                }

                if (tile.HasRobber)
                {
                    DrawRobber(g, cx, cy, radius);
                }
            }
        }

        private PointF[] GetHexCorners(float cx, float cy, float radius)
        {
            var points = new PointF[6];
            for (int i = 0; i < 6; i++)
            {
                double deg = 60 * i - 30;
                double rad = Math.PI / 180.0 * deg;
                points[i] = new PointF(
                    cx + radius * (float)Math.Cos(rad),
                    cy + radius * (float)Math.Sin(rad)
                );
            }
            return points;
        }

        private void DrawNumberChit(Graphics g, float cx, float cy, int number, float radius)
        {
            // Wertigkeit: 6/8 -> 5, 5/9 -> 4, 4/10 -> 3, 3/11 -> 2, 2/12 -> 1
            int strength = 6 - Math.Abs(7 - number);

            // Kreisgröße abgestuft nach Wertigkeit
            float circleFactor = strength switch
            {
                5 => 0.45f,
                4 => 0.41f,
                3 => 0.37f,
                2 => 0.33f,
                _ => 0.29f
            };
            float chitRadius = radius * circleFactor;
            var chitRect = new RectangleF(cx - chitRadius, cy - chitRadius, chitRadius * 2f, chitRadius * 2f);

            // Strichstärke des Kreis-Rands: 5px, 4px, 3px, 2px, 1px (leicht an Fenstergröße skaliert)
            float scale = Math.Max(0.75f, radius / 60f);
            float borderWidth = Math.Max(1f, strength * scale);

            using var bgBrush = new SolidBrush(Color.FromArgb(245, 238, 218));
            using var borderPen = new Pen(Color.FromArgb(65, 55, 45), borderWidth);
            g.FillEllipse(bgBrush, chitRect);
            g.DrawEllipse(borderPen, chitRect);

            // Schriftgröße abgestuft nach Wertigkeit: 15, 13, 11, 10, 9
            float baseFontSize = strength switch
            {
                5 => 15f,
                4 => 13f,
                3 => 11f,
                2 => 10f,
                _ => 9f
            };

            bool isHotNumber = (number == 6 || number == 8);
            Color textColor = isHotNumber ? Color.Crimson : Color.Black;

            using var font = new Font("Arial", baseFontSize * scale, FontStyle.Bold);
            using var textBrush = new SolidBrush(textColor);

            var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(number.ToString(), font, textBrush, cx, cy + 0.5f, sf);
        }


        // Robber als Sechseck (statt Kreis)
        private void DrawRobber(Graphics g, float cx, float cy, float radius)
        {
            // Immer gleich großes inneres Sechseck um den Zahlenkreis, mit Luft bis zu den Straßen-Kanten
            float robberRadius = radius * 0.78f;
            float ringThickness = Math.Max(4f, radius * 0.11f);

            using var pen = new Pen(Color.FromArgb(235, 15, 15, 15), ringThickness);
            pen.LineJoin = LineJoin.Miter;
            g.DrawPolygon(pen, GetHexCorners(cx, cy, robberRadius));
        }

        private Color GetTerrainColor(string terrain) => terrain switch
        {
            "Wood" => Color.FromArgb(34, 112, 34),
            "Clay" => Color.FromArgb(196, 88, 45),
            "Sheep" => Color.FromArgb(144, 214, 82),
            "Wheat" => Color.FromArgb(245, 204, 55),
            "Ore" => Color.FromArgb(120, 130, 140),
            "Desert" => Color.FromArgb(235, 215, 165),
            _ => Color.White
        };

        public void LoadDemoBoard()
        {
            Tiles.Clear();

            // Echte Catan-Schnecke gegen den Uhrzeigersinn (Start oben links bei 5, Wüste im Zentrum)
            (int x, int y, string res, int num)[] demo = {
                // Reihe 1
                (0, -2, "Wood", 5), (1, -2, "Clay", 10), (2, -2, "Sheep", 8),
                // Reihe 2
                (-1, -1, "Sheep", 2), (0, -1, "Wheat", 9), (1, -1, "Wheat", 11), (2, -1, "Wood", 4),
                // Reihe 3
                (-2, 0, "Wheat", 6), (-1, 0, "Ore", 4), (0, 0, "Desert", 0), (1, 0, "Sheep", 3), (2, 0, "Ore", 8),
                // Reihe 4
                (-2, 1, "Clay", 3), (-1, 1, "Clay", 5), (0, 1, "Wood", 6), (1, 1, "Wheat", 12),
                // Reihe 5
                (-2, 2, "Ore", 8), (-1, 2, "Wood", 10), (0, 2, "Sheep", 9)
            };

            foreach (var d in demo)
            {
                Tiles.Add(new CatanHexTile
                {
                    X = d.x,
                    Y = d.y,
                    TerrainType = d.res,
                    DiceNumber = d.num,
                    HasRobber = (d.res == "Desert")
                });
            }
            Invalidate();
        }
    }
}