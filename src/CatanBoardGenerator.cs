//=========================================================== 16:12 16:46 =
using CoreWebView2;
// --- START CatanBoardGenerator.cs ---
using System;
using System.Collections.Generic;
using System.Linq;

namespace CoreWebView2
{
    public static class CatanBoardGenerator
    {
        // Exakte Start-Vorlage der 19 Landkacheln aus firstisland.bin (3-4 Spieler Grundspiel)
        private static readonly (int X, int Y, string Terrain)[] FirstIslandTemplate = {
            ( 0,  1, "Wood"),    // # 0
            (-2,  0, "Wood"),    // # 1  (Ecke 0)
            ( 2, -1, "Wood"),    // # 2
            ( 0, -2, "Wood"),    // # 3  (Ecke 1)
            ( 0,  0, "Desert"),  // # 4
            (-1,  0, "Clay"),    // # 5
            (-2,  2, "Clay"),    // # 6  (Ecke 2)
            ( 0,  2, "Clay"),    // # 7  (Ecke 3)
            (-1,  1, "Ore"),     // # 8
            ( 1,  0, "Ore"),     // # 9
            ( 0, -1, "Ore"),     // #10
            ( 1, -2, "Sheep"),   // #11
            ( 2, -2, "Sheep"),   // #12  (Ecke 4)
            ( 1,  1, "Sheep"),   // #13
            (-1,  2, "Sheep"),   // #14
            (-2,  1, "Wheat"),   // #15
            (-1, -1, "Wheat"),   // #16
            ( 1, -1, "Wheat"),   // #17
            ( 2,  0, "Wheat")    // #18  (Ecke 5)
        };

        // Exakte 9 Hafen-Kanten aus firstisland.bin (MAP Root.10.2.15) in Unitys Original-Reihenfolge
        private static readonly (int LandX, int LandY, int WaterX, int WaterY, string DefaultType)[] FirstIslandHarbors = {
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

        // 12 Felder des Außenrings - Gegen den Uhrzeigersinn (startend oben links)
        private static readonly (int X, int Y)[] OuterPerimeter = {
            (0, -2),   // Index 0:  Ecke Oben-Links
            (-1, -1),  // Index 1
            (-2, 0),   // Index 2:  Ecke Ganz Links
            (-2, 1),   // Index 3
            (-2, 2),   // Index 4:  Ecke Unten-Links
            (-1, 2),   // Index 5
            (0, 2),    // Index 6:  Ecke Unten-Rechts
            (1, 1),    // Index 7
            (2, 0),    // Index 8:  Ecke Ganz Rechts
            (2, -1),   // Index 9
            (2, -2),   // Index 10: Ecke Oben-Rechts
            (1, -2)    // Index 11
        };

        // 6 Felder des Innenrings - Gegen den Uhrzeigersinn
        private static readonly (int X, int Y)[] InnerRing = {
            (0, -1),   // Index 0: zu (0, -2)
            (-1, 0),   // Index 1: zu (-2, 0)
            (-1, 1),   // Index 2: zu (-2, 2)
            (0, 1),    // Index 3: zu (0, 2)
            (1, 0),    // Index 4: zu (2, 0)
            (1, -1)    // Index 5: zu (2, -2)
        };

        // Die 18 festen Catan-Zahlen entlang der Schnecke (ShuffleMode.Screw)
        private static readonly int[] SortedValueChips = {
            5, 2, 6, 3, 8, 10, 9, 12, 11, 4, 8, 10, 9, 4, 5, 6, 3, 11
        };

        public static (List<CatanHexTile> Tiles, List<CatanHarbor> Harbors) GenerateBoardFromSeed(int seed)
        {
            // 1. Generator 1 direkt aus Match-Seed (CreateRNG(seed) ohne vorheriges StepRNG)
            var base1 = new FastRandom(seed);
            uint x1 = base1.NextUInt();
            uint y1 = base1.NextUInt();
            uint z1 = base1.NextUInt();
            uint w1 = base1.NextUInt() + (uint)seed;
            var rng = new FastRandom(x1, y1, z1, w1);

            // 2. Exakte 19 Kacheln aus firstisland.bin anlegen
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

            // 3. Exakt wie in Unity: BaseShuffleMapRule.ShuffleLand 2x rückwärts (nur (X, Y) tauschen)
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

            // 4. Startecke ziehen: GetRandomIslandCorner (6 Ecken in FirstIslandTemplate-Reihenfolge)
            int cornerChoice = rng.Next(0, 6);

            var desertTile = tiles.FirstOrDefault(t => t.TerrainType == "Desert");
            System.Diagnostics.Debug.WriteLine(
                $"[[FINAL]] Seed: {seed} -> Wüste auf ({desertTile?.X}, {desertTile?.Y}), cornerChoice: {cornerChoice}");

            // Zuordnung der 6 Ecken aus FirstIslandTemplate auf unseren Gegen-Uhrzeigersinn-Pfad:
            // 0:(-2,0)->1, 1:(0,-2)->0, 2:(-2,2)->2, 3:(0,2)->3, 4:(2,-2)->5, 5:(2,0)->4
            int[] unityCornerToInnerIdx = { 1, 0, 2, 3, 5, 4 };
            int innerOffset = unityCornerToInnerIdx[cornerChoice];
            int outerOffset = innerOffset * 2;

            var spiralOrder = new List<(int X, int Y)>(19);
            spiralOrder.AddRange(OuterPerimeter.Skip(outerOffset).Concat(OuterPerimeter.Take(outerOffset)));
            spiralOrder.AddRange(InnerRing.Skip(innerOffset).Concat(InnerRing.Take(innerOffset)));
            spiralOrder.Add((0, 0));

            // 5. Die 18 festen Catan-Zahlen entlang der Spirale verteilen (Wüste überspringen)
            var tileDict = tiles.ToDictionary(t => (t.X, t.Y));
            int numIdx = 0;
            foreach (var pos in spiralOrder)
            {
                if (tileDict.TryGetValue(pos, out var tile) && tile.TerrainType != "Desert" && numIdx < SortedValueChips.Length)
                {
                    tile.DiceNumber = SortedValueChips[numIdx];
                    numIdx++;
                }
            }

            // 6. Exakt wie in Unity: BaseShuffleMapRule.ShuffleHarbors 1x rückwärts mit demselben rng
            var harborTypes = FirstIslandHarbors.Select(h => h.DefaultType).ToArray();
            int hi = harborTypes.Length;
            while (hi > 1)
            {
                hi--;
                int hIndex = rng.Next(hi + 1);
                string tmp = harborTypes[hIndex];
                harborTypes[hIndex] = harborTypes[hi];
                harborTypes[hi] = tmp;
            }

            var harbors = new List<CatanHarbor>(FirstIslandHarbors.Length);
            for (int k = 0; k < FirstIslandHarbors.Length; k++)
            {
                var h = FirstIslandHarbors[k];
                harbors.Add(new CatanHarbor
                {
                    LandX = h.LandX,
                    LandY = h.LandY,
                    WaterX = h.WaterX,
                    WaterY = h.WaterY,
                    HarborType = harborTypes[k]
                });
            }

            return (tiles, harbors);
        }

        // Rückwärtskompatibler Wrapper, falls irgendwo nur die Kacheln abgefragt werden
        public static List<CatanHexTile> GenerateFromSeed(int seed)
        {
            return GenerateBoardFromSeed(seed).Tiles;
        }

        // Exakte Nachbildung von Unitys ColorHelper.GeneratePlayerToColorDict mit S0 -> StepRNG() -> S1 -> CreateRNG(colorSeed)
        public static int[] ComputePlayerColors(int gameSeed, int colorSeed, (int prefColor, bool isAi)[] players)
        {
            // S0 -> StepRNG() (CreateRNG(0)) -> S1
            var s0 = new FastRandom(gameSeed);
            uint s1X = s0.NextUInt();
            uint s1Y = s0.NextUInt();
            uint s1Z = s0.NextUInt();
            uint s1W = s0.NextUInt();

            // CreateRNG(colorSeed) aus S1
            var s1 = new FastRandom(s1X, s1Y, s1Z, s1W);
            uint cx = s1.NextUInt();
            uint cy = s1.NextUInt();
            uint cz = s1.NextUInt();
            uint cw = s1.NextUInt() + (uint)colorSeed;
            var colorRng = new FastRandom(cx, cy, cz, cw);

            // Exakte 8er-Pool-Reihenfolge von ColorHelper.GetAvailablePlayerColors im Grundspiel:
            // 0=Red, 1=Blue, 2=Orange, 3=CremeWhite(Silber), 4=Brown, 5=Green, 12=Pink, 13=Purple
            var available = new List<int> { 0, 1, 2, 3, 4, 5, 12, 13 };

            // Durchlauf 1: Wunschfarben aller menschlichen Spieler aus dem Restpool entfernen
            for (int i = 0; i < players.Length; i++)
            {
                if (!players[i].isAi && players[i].prefColor >= 0)
                {
                    available.Remove(players[i].prefColor);
                }
            }

            // Durchlauf 2: Sitz 0..N-1 der Reihe nach vergeben (Kollisionen & KI aus Restpool ziehen)
            var used = new HashSet<int>();
            var result = new int[players.Length];
            for (int i = 0; i < players.Length; i++)
            {
                int chosen = players[i].prefColor;
                if (players[i].isAi || chosen < 0 || used.Contains(chosen))
                {
                    if (available.Count > 0)
                    {
                        chosen = available[colorRng.Next(available.Count)];
                    }
                    else
                    {
                        chosen = i % 6;
                    }
                }

                available.Remove(chosen);
                used.Add(chosen);
                result[i] = chosen;
            }

            return result;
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

        public uint NextUInt()
        {
            uint num = this.x ^ (this.x << 11);
            this.x = this.y;
            this.y = this.z;
            this.z = this.w;
            return this.w = (this.w ^ (this.w >> 19) ^ (num ^ (num >> 8)));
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
// --- ENDE CatanBoardGenerator.cs ---

//======================================================================