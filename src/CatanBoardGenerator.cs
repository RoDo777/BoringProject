using System;
using System.Collections.Generic;
using System.Linq;

namespace CoreWebView2
{
    public static class CatanBoardGenerator
    {
        // 12 Felder des Außenrings - Gegen den Uhrzeigersinn (startend oben links)
        private static readonly (int X, int Y)[] OuterPerimeter = {
            (0, -2),   // Index 0:  Ecke 0 (Oben-Links)
            (-1, -1),  // Index 1:  Kante
            (-2, 0),   // Index 2:  Ecke 1 (Ganz Links)
            (-2, 1),   // Index 3:  Kante
            (-2, 2),   // Index 4:  Ecke 2 (Unten-Links)
            (-1, 2),   // Index 5:  Kante
            (0, 2),    // Index 6:  Ecke 3 (Unten-Rechts)
            (1, 1),    // Index 7:  Kante
            (2, 0),    // Index 8:  Ecke 4 (Ganz Rechts)
            (2, -1),   // Index 9:  Kante
            (2, -2),   // Index 10: Ecke 5 (Oben-Rechts)
            (1, -2)    // Index 11: Kante
        };

        // 6 Felder des Innenrings - Gegen den Uhrzeigersinn
        private static readonly (int X, int Y)[] InnerRing = {
            (0, -1),   // Index 0: Zugehörig zu (0, -2)
            (-1, 0),   // Index 1: Zugehörig zu (-2, 0)
            (-1, 1),   // Index 2: Zugehörig zu (-2, 2)
            (0, 1),    // Index 3: Zugehörig zu (0, 2)
            (1, 0),    // Index 4: Zugehörig zu (2, 0)
            (1, -1)    // Index 5: Zugehörig zu (2, -2)
        };

        // Exakte 19er-Startvorlage aus firstisland.bin (inklusive originaler Unity-Reihenfolge #0 bis #18)
        private static readonly (int X, int Y, string Terrain)[] FirstIslandTemplate = {
            ( 0,  1, "Wood"),   // #0
            (-2,  0, "Wood"),   // #1  (Ecke 0)
            ( 2, -1, "Wood"),   // #2
            ( 0, -2, "Wood"),   // #3  (Ecke 1)
            ( 0,  0, "Desert"), // #4
            (-1,  0, "Clay"),   // #5
            (-2,  2, "Clay"),   // #6  (Ecke 2)
            ( 0,  2, "Clay"),   // #7  (Ecke 3)
            (-1,  1, "Ore"),    // #8
            ( 1,  0, "Ore"),    // #9
            ( 0, -1, "Ore"),    // #10
            ( 1, -2, "Sheep"),  // #11
            ( 2, -2, "Sheep"),  // #12 (Ecke 4)
            ( 1,  1, "Sheep"),  // #13
            (-1,  2, "Sheep"),  // #14
            (-2,  1, "Wheat"),  // #15
            (-1, -1, "Wheat"),  // #16
            ( 1, -1, "Wheat"),  // #17
            ( 2,  0, "Wheat")   // #18 (Ecke 5)
        };

        // Exakte 9 Küstenhäfen aus firstisland.bin (Reihenfolge #0 bis #8)
        private static readonly (int LandX, int LandY, int WaterX, int WaterY, string HarborType)[] FirstIslandHarbors = {
            ( 2, -1,  3, -2, "Generic"), // #0
            ( 1, -2,  2, -3, "Sheep"),   // #1
            ( 0, -2,  0, -3, "Generic"), // #2
            (-1, -1, -2, -1, "Ore"),     // #3
            (-2,  1, -3,  1, "Wheat"),   // #4
            (-2,  2, -3,  3, "Generic"), // #5
            (-1,  2, -1,  3, "Wood"),    // #6
            ( 1,  1,  1,  2, "Clay"),    // #7
            ( 2,  0,  3,  0, "Generic")  // #8
        };

        public static List<CatanHexTile> GenerateFromSeed(int seed)
            => GenerateBoardFromSeed(seed).Tiles;

        public static (List<CatanHexTile> Tiles, List<CatanHarbor> Harbors) GenerateBoardFromSeed(int seed)
        {
            // 1. Direkt Generator 1 (ohne StepRNG, da Phase 1 nur für 6-Spieler läuft)
            var base1 = new FastRandom(seed);
            uint x1 = base1.NextUInt();
            uint y1 = base1.NextUInt();
            uint z1 = base1.NextUInt();
            uint w1 = base1.NextUInt() + (uint)seed;
            var rng = new FastRandom(x1, y1, z1, w1);

            // 2. Die 19 Kacheln in exakt Unitys gespeicherter Reihenfolge laden
            var tiles = new List<CatanHexTile>(19);
            foreach (var t in FirstIslandTemplate)
            {
                tiles.Add(new CatanHexTile
                {
                    X = t.X,
                    Y = t.Y,
                    TerrainType = t.Terrain,
                    DiceNumber = 0,
                    HasRobber = (t.Terrain == "Desert")
                });
            }

            // 3. Exakt wie in Unity: 2x ShuffleLand (vertauscht die (X, Y)-Positionen der Kacheln)
            for (int run = 0; run < 2; run++)
            {
                int i = tiles.Count;
                while (i > 1)
                {
                    i--;
                    int index = rng.Next(i + 1);

                    int tempX = tiles[index].X;
                    int tempY = tiles[index].Y;
                    tiles[index].X = tiles[i].X;
                    tiles[index].Y = tiles[i].Y;
                    tiles[i].X = tempX;
                    tiles[i].Y = tempY;
                }
            }

            var tileDict = tiles.ToDictionary(t => (t.X, t.Y));

            // 4. Startecke für die Zahlenchips ziehen (0 bis 5)
            int cornerChoice = rng.Next(0, 6);

            var desertTile = tiles.FirstOrDefault(t => t.TerrainType == "Desert");
            System.Diagnostics.Debug.WriteLine(
                $"[[FINAL]] Seed: {seed} -> Wüste auf ({desertTile?.X}, {desertTile?.Y}), cornerChoice: {cornerChoice}");

            // 5. Zuordnung der 6 Ecken aus firstisland.bin auf unseren Gegen-Uhrzeigersinn-Pfad
            int[] unityCornerToInnerIdx = { 1, 0, 2, 3, 5, 4 };
            int innerOffset = unityCornerToInnerIdx[cornerChoice];
            int outerOffset = innerOffset * 2;

            var spiralOrder = new List<(int X, int Y)>();
            spiralOrder.AddRange(OuterPerimeter.Skip(outerOffset).Concat(OuterPerimeter.Take(outerOffset)));
            spiralOrder.AddRange(InnerRing.Skip(innerOffset).Concat(InnerRing.Take(innerOffset)));
            spiralOrder.Add((0, 0));

            // 6. Die 18 festen Catan-Zahlen verteilen (Wüste überspringen)
            int[] sortedValueChips = { 5, 2, 6, 3, 8, 10, 9, 12, 11, 4, 8, 10, 9, 4, 5, 6, 3, 11 };
            int numIdx = 0;
            foreach (var pos in spiralOrder)
            {
                if (tileDict.TryGetValue(pos, out var tile))
                {
                    if (tile.TerrainType != "Desert" && numIdx < sortedValueChips.Length)
                    {
                        tile.DiceNumber = sortedValueChips[numIdx];
                        numIdx++;
                    }
                }
            }

            // 7. Exakt wie in Unity: ShuffleHarbors (tauscht nur den HarborType auf den 9 festen Küstenkanten)
            var harbors = new List<CatanHarbor>(FirstIslandHarbors.Length);
            foreach (var h in FirstIslandHarbors)
            {
                harbors.Add(new CatanHarbor
                {
                    LandX = h.LandX,
                    LandY = h.LandY,
                    WaterX = h.WaterX,
                    WaterY = h.WaterY,
                    HarborType = h.HarborType
                });
            }

            int hi = harbors.Count;
            while (hi > 1)
            {
                hi--;
                int index = rng.Next(hi + 1);
                string tmpType = harbors[index].HarborType;
                harbors[index].HarborType = harbors[hi].HarborType;
                harbors[hi].HarborType = tmpType;
            }

            return (tiles, harbors);
        }
    }

    // Der originale Marsaglia Xorshift-128 PRNG aus Catan Universe
    public class FastRandom
    {
        private uint x, y, z, w;

        public FastRandom(int seed)
        {
            this.x = (uint)seed;
            this.y = 842502087U;
            this.z = 3579807591U;
            this.w = 273326509U;
        }

        public FastRandom(uint x, uint y, uint z, uint w)
        {
            this.x = x;
            this.y = y;
            this.z = z;
            this.w = w;
        }

        public uint NextUInt()
        {
            uint num = this.x ^ (this.x << 11);
            this.x = this.y;
            this.y = this.z;
            this.z = this.w;
            return this.w = (this.w ^ (this.w >> 19) ^ (num ^ (num >> 8)));
        }

        public int Next()
        {
            uint num = this.x ^ (this.x << 11);
            this.x = this.y;
            this.y = this.z;
            this.z = this.w;
            this.w = (this.w ^ (this.w >> 19) ^ (num ^ (num >> 8)));
            uint num2 = this.w & 2147483647U;
            if (num2 == 2147483647U) return this.Next();
            return (int)num2;
        }

        public int Next(int upperBound)
        {
            if (upperBound <= 0) return 0;
            uint num = this.x ^ (this.x << 11);
            this.x = this.y;
            this.y = this.z;
            this.z = this.w;
            return (int)(4.656612873077393E-10 * (double)(2147483647U & (this.w = (this.w ^ (this.w >> 19) ^ (num ^ (num >> 8))))) * (double)upperBound);
        }

        public int Next(int lowerBound, int upperBound)
        {
            int diff = upperBound - lowerBound;
            if (diff <= 0) return lowerBound;
            return lowerBound + this.Next(diff);
        }

        public void ShuffleList<T>(List<T> l)
        {
            int count = l.Count;
            for (int i = 0; i < count; i++)
            {
                int index = this.Next(i, count);
                T temp = l[i];
                l[i] = l[index];
                l[index] = temp;
            }
        }
    }
}