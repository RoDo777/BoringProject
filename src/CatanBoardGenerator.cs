using Microsoft.VisualBasic.Logging;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CoreWebView2
{
    public static class CatanBoardGenerator
    {
        public static void InspectScenarioBin(string binPath)
        {
            if (!File.Exists(binPath))
            {
                System.Diagnostics.Debug.WriteLine($"[[BIN]] Nicht gefunden: {binPath}");
                return;
            }
            List<string> log = new();
            byte[] data = File.ReadAllBytes(binPath);
            string firstBytes = BitConverter.ToString(data, 0, Math.Min(16, data.Length));
            System.Diagnostics.Debug.WriteLine($"[[BIN]] Geladen: {Path.GetFileName(binPath)} ({data.Length} Bytes) | Header: {firstBytes}");

            int pos = 0;
            byte ReadByte() => data[pos++];
            short ReadI16() { short v = (short)((data[pos] << 8) | data[pos + 1]); pos += 2; return v; }
            int ReadI32() { int v = (data[pos] << 24) | (data[pos + 1] << 16) | (data[pos + 2] << 8) | data[pos + 3]; pos += 4; return v; }

            void SkipValue(byte type)
            {
                switch (type)
                {
                    case 2: case 3: pos += 1; break;
                    case 6: pos += 2; break;
                    case 8: pos += 4; break;
                    case 4: case 10: pos += 8; break;
                    case 11: int slen = ReadI32(); pos += slen; break;
                    case 12:
                        while (true)
                        {
                            byte ft = ReadByte();
                            if (ft == 0) break;
                            ReadI16();
                            SkipValue(ft);
                        }
                        break;
                    case 13:
                        byte kt = ReadByte(); byte vt = ReadByte(); int mc = ReadI32();
                        for (int i = 0; i < mc; i++) { SkipValue(kt); SkipValue(vt); }
                        break;
                    case 14:
                    case 15:
                        byte et = ReadByte(); int lc = ReadI32();
                        for (int i = 0; i < lc; i++) SkipValue(et);
                        break;
                }
            }

            void CollectInts(byte type, string path, List<string> ints)
            {
                if (type == 8) { ints.Add($"{path}={ReadI32()}"); return; }
                if (type == 12)
                {
                    while (true)
                    {
                        byte ft = ReadByte();
                        if (ft == 0) break;
                        short fid = ReadI16();
                        CollectInts(ft, $"{path}.{fid}", ints);
                    }
                    return;
                }
                SkipValue(type);
            }

            void WalkStruct(string path)
            {
                while (pos < data.Length)
                {
                    byte ft = ReadByte();
                    if (ft == 0) break;
                    short fid = ReadI16();
                    string childPath = $"{path}.{fid}";

                    if (ft == 12)
                    {
                        WalkStruct(childPath);
                    }
                    else if (ft == 11)
                    {
                        int slen = ReadI32();
                        if (slen > 0 && slen <= 100 && pos + slen <= data.Length)
                        {
                            string s = System.Text.Encoding.UTF8.GetString(data, pos, slen);
                            System.Diagnostics.Debug.WriteLine($"[[STR]] {childPath} = \"{s}\"");
                        }
                        pos += slen;
                    }
                    else if (ft == 13)
                    {
                        byte kt = ReadByte();
                        byte vt = ReadByte();
                        int count = ReadI32();
                        System.Diagnostics.Debug.WriteLine($"[[MAP]] Pfad {childPath} | kt={kt}, vt={vt}, count={count}");

                        if (kt == 12 && vt == 12 && count >= 19 && count <= 500)
                        {
                            int savePos = pos;
                            var keyInts = new List<string>();
                            CollectInts(12, "K", keyInts);
                            bool looksLikeFacePos = keyInts.Count == 2 && keyInts[0].StartsWith("K.1=") && keyInts[1].StartsWith("K.2=");
                            pos = savePos;

                            if (looksLikeFacePos)
                            {
                                int landIdx = 0;
                                for (int i = 0; i < count; i++)
                                {
                                    var kInts = new List<string>();
                                    CollectInts(12, "K", kInts);
                                    int tx = 0, ty = 0;
                                    foreach (var kv in kInts)
                                    {
                                        if (kv.StartsWith("K.1=")) tx = int.Parse(kv.Substring(4));
                                        else if (kv.StartsWith("K.2=")) ty = int.Parse(kv.Substring(4));
                                    }

                                    var vInts = new List<string>();
                                    CollectInts(12, "V", vInts);

                                    if (Math.Abs(tx) <= 2 && Math.Abs(ty) <= 2 && Math.Abs(tx + ty) <= 2)
                                    {
                                        System.Diagnostics.Debug.WriteLine($"[[TILE]] #{landIdx,2}: ({tx,2},{ty,2}) | {string.Join(", ", vInts)}");
                                        landIdx++;
                                    }
                                }
                                continue;
                            }
                        }

                        for (int i = 0; i < count; i++) { SkipValue(kt); SkipValue(vt); }
                    }
                    else if (ft == 14 || ft == 15)
                    {
                        byte et = ReadByte();
                        int count = ReadI32();
                        System.Diagnostics.Debug.WriteLine($"[[LIST]] Pfad {childPath} | et={et}, count={count}");

                        if (et == 12 && count >= 15 && count <= 500)
                        {
                            for (int i = 0; i < count; i++)
                            {
                                var vInts = new List<string>();
                                CollectInts(12, "E", vInts);
                                System.Diagnostics.Debug.WriteLine($"[[ITEM]] #{i,2}: {string.Join(", ", vInts)}");
                            }
                        }
                        else
                        {
                            for (int i = 0; i < count; i++) SkipValue(et);
                        }
                    }
                    else
                    {
                        SkipValue(ft);
                    }
                }
            }

            try
            {
                WalkStruct("Root");
                System.Diagnostics.Debug.WriteLine($"[[BIN]] Fertig bei pos={pos}/{data.Length}");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[[BIN-FEHLER]] {ex.Message} bei pos={pos}");
            }
            File.WriteAllLines(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dumps", "tiles_result.txt"), log);
        }
        public static void DumpScenariosFromUnity(string resourcesAssetsPath)
        {
            if (!File.Exists(resourcesAssetsPath))
            {
                System.Diagnostics.Debug.WriteLine($"[[SCAN]] Datei nicht gefunden: {resourcesAssetsPath}");
                return;
            }

            byte[] data = File.ReadAllBytes(resourcesAssetsPath);
            string outDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dumps", "scenarios");
            Directory.CreateDirectory(outDir);

            int found = 0;
            for (int pos = 0; pos <= data.Length - 64; pos += 4)
            {
                int nameLen = BitConverter.ToInt32(data, pos);
                if (nameLen < 3 || nameLen > 60) continue;

                int nameStart = pos + 4;
                if (nameStart + nameLen + 8 >= data.Length) continue;

                bool validName = true;
                for (int i = 0; i < nameLen; i++)
                {
                    byte b = data[nameStart + i];
                    if (b < 32 || b > 126) { validName = false; break; }
                }
                if (!validName) continue;

                // Auf 4-Byte-Grenze ausrichten
                int dataLenPos = nameStart + nameLen;
                if (dataLenPos % 4 != 0) dataLenPos += 4 - (dataLenPos % 4);
                if (dataLenPos + 4 >= data.Length) continue;

                int textLen = BitConverter.ToInt32(data, dataLenPos);
                if (textLen < 2000 || textLen > 500000) continue;

                int textStart = dataLenPos + 4;
                if (textStart + textLen > data.Length) continue;

                // Prüfen, ob die ersten 64 Zeichen Base64 sind
                bool isBase64 = true;
                for (int i = 0; i < 64; i++)
                {
                    byte b = data[textStart + i];
                    bool ok = (b >= 'A' && b <= 'Z') || (b >= 'a' && b <= 'z') ||
                              (b >= '0' && b <= '9') || b == '+' || b == '/' || b == '=' ||
                              b == '\r' || b == '\n';
                    if (!ok) { isBase64 = false; break; }
                }
                if (!isBase64) continue;

                string name = System.Text.Encoding.ASCII.GetString(data, nameStart, nameLen);
                string b64 = System.Text.Encoding.ASCII.GetString(data, textStart, textLen);

                try
                {
                    byte[] decoded = Convert.FromBase64String(b64);
                    if (decoded.Length > 500)
                    {
                        string safeName = string.Concat(name.Split(Path.GetInvalidFileNameChars()));
                        File.WriteAllBytes(Path.Combine(outDir, $"{safeName}.bin"), decoded);
                        System.Diagnostics.Debug.WriteLine($"[[SCENARIO]] Gefunden: '{name}' ({decoded.Length} Bytes)");
                        found++;
                        pos = ((textStart + textLen + 3) & ~3) - 4;
                    }
                }
                catch { }
            }

            System.Diagnostics.Debug.WriteLine($"[[SCAN]] Fertig. {found} Szenarien extrahiert nach: {outDir}");
        }
        public static void Test5Seeds()
        {
            int[] seeds = { 550083253, 108775649, -238421, 76192198, -170448 };
            string[] expected = { "(-2,0)", "(-2,0)", "(-2,0)", "(0,2)", "(2,0)" };

            for (int s = 0; s < seeds.Length; s++)
            {
                int seed = seeds[s];

                // Direkt Generator 1 (ohne StepRNG), da Phase 1 nur für 6P läuft:
                var base1 = new FastRandom(seed);
                uint x1 = base1.NextUInt();
                uint y1 = base1.NextUInt();
                uint z1 = base1.NextUInt();
                uint w1 = base1.NextUInt() + (uint)seed;
                var rng = new FastRandom(x1, y1, z1, w1);

                // 2x 18 ShuffleLand-Ziehungen
                for (int run = 0; run < 2; run++)
                {
                    int i = 19;
                    while (i > 1)
                    {
                        i--;
                        rng.Next(i + 1);
                    }
                }

                int corner = rng.Next(0, 6);
                System.Diagnostics.Debug.WriteLine($"[[5-SEED-TEST]] Seed: {seed,10} | Erwartet: {expected[s],7} | cornerChoice: {corner}");
            }
        }



        private static readonly (int X, int Y)[] Unity19Positions = {
    (-2, 0), (-2, 1), (-2, 2),
    (-1, -1), (-1, 0), (-1, 1), (-1, 2),
    (0, -2), (0, -1), (0, 0), (0, 1), (0, 2),
    (1, -2), (1, -1), (1, 0), (1, 1),
    (2, -2), (2, -1), (2, 0)
};

        public static void RecoverBaseTemplate()
        {
            // Reale Kacheln aus Screenshot Seed -238421 (22:12 Uhr)
            var boardA = new Dictionary<(int, int), string>
            {
                [(0, -2)] = "Ore",
                [(1, -2)] = "Clay",
                [(2, -2)] = "Clay",
                [(-1, -1)] = "Sheep",
                [(0, -1)] = "Ore",
                [(1, -1)] = "Wheat",
                [(2, -1)] = "Sheep",
                [(-2, 0)] = "Clay",
                [(-1, 0)] = "Wheat",
                [(0, 0)] = "Wood",
                [(1, 0)] = "Wood",
                [(2, 0)] = "Sheep",
                [(-2, 1)] = "Wood",
                [(-1, 1)] = "Ore",
                [(0, 1)] = "Sheep",
                [(1, 1)] = "Wheat",
                [(-2, 2)] = "Desert",
                [(-1, 2)] = "Wheat",
                [(0, 2)] = "Wood"
            };

            // Reale Kacheln aus Screenshot Seed 108775649 (20:20 Uhr)
            var boardB = new Dictionary<(int, int), string>
            {
                [(0, -2)] = "Wheat",
                [(1, -2)] = "Desert",
                [(2, -2)] = "Wheat",
                [(-1, -1)] = "Wheat",
                [(0, -1)] = "Wood",
                [(1, -1)] = "Ore",
                [(2, -1)] = "Clay",
                [(-2, 0)] = "Sheep",
                [(-1, 0)] = "Sheep",
                [(0, 0)] = "Clay",
                [(1, 0)] = "Wood",
                [(2, 0)] = "Ore",
                [(-2, 1)] = "Wood",
                [(-1, 1)] = "Wood",
                [(0, 1)] = "Clay",
                [(1, 1)] = "Sheep",
                [(-2, 2)] = "Sheep",
                [(-1, 2)] = "Wheat",
                [(0, 2)] = "Ore"
            };

            PrintRecovered(-238421, boardA);
            PrintRecovered(108775649, boardB);
        }

        private static void PrintRecovered(int seed, Dictionary<(int, int), string> realBoard)
        {
            var base1 = new FastRandom(seed);
            uint x1 = base1.NextUInt();
            uint y1 = base1.NextUInt();
            uint z1 = base1.NextUInt();
            uint w1 = base1.NextUInt() + (uint)seed;
            var rng = new FastRandom(x1, y1, z1, w1);

            // Positionen der 19 Kacheln durch 2x ShuffleLand verfolgen
            int[] posOfTile = Enumerable.Range(0, 19).ToArray();
            for (int run = 0; run < 2; run++)
            {
                int i = 19;
                while (i > 1)
                {
                    i--;
                    int index = rng.Next(i + 1);
                    int tmp = posOfTile[index];
                    posOfTile[index] = posOfTile[i];
                    posOfTile[i] = tmp;
                }
            }

            // Für jede Ursprungs-Kachel k nachschauen, welche Landschaft an ihrer Endposition gelandet ist
            var recovered = new string[19];
            for (int k = 0; k < 19; k++)
            {
                recovered[k] = realBoard[Unity19Positions[posOfTile[k]]];
            }

            System.Diagnostics.Debug.WriteLine($"[[TEMPLATE]] Seed {seed,10}: {string.Join(", ", recovered)}");
        }   

        // Datei-Logging: Bei jedem Start eine neue Datei mit Zeitstempel im Programmordner
        private static readonly string _logFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, $"catan_log_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
        private static readonly object _fileLock = new object();

        private static void LogToFile(string category, string content)
        {
            try
            {
                lock (_fileLock)
                {
                    File.AppendAllText(_logFile, $"=== [X:{DateTime.Now:HH:mm:ss}] {category} ===\n{content}\n\n");
                }
            }
            catch { }
        }

        // Die 18 festen Catan-Zahlen der Spirale (A bis R)
        private static readonly int[] SpiralNumbers = {
            5, 2, 6, 3, 8, 10, 9, 12, 11, 4, 8, 10, 9, 4, 5, 6, 3, 11
        };

        // Die 19 festen Positionen der Insel (Reihe 1 bis 5: 3 - 4 - 5 - 4 - 3)
        private static readonly (int X, int Y)[] Fixed19Positions = {
            // Reihe 1 (oben, 3 Felder):
            (0, -2), (1, -2), (2, -2),
            // Reihe 2 (4 Felder):
            (-1, -1), (0, -1), (1, -1), (2, -1),
            // Reihe 3 (Mitte, 5 Felder):
            (-2, 0), (-1, 0), (0, 0), (1, 0), (2, 0),
            // Reihe 4 (4 Felder):
            (-2, 1), (-1, 1), (0, 1), (1, 1),
            // Reihe 5 (unten, 3 Felder):
            (-2, 2), (-1, 2), (0, 2)
        };

        // 12 Felder des Außenrings - Gegen den Uhrzeigersinn (startend oben links)
        // Die 6 Außenecken liegen exakt bei Index 0, 2, 4, 6, 8, 10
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
        // Index 0 bis 5 korrespondiert direkt mit cornerChoice (0 bis 5)
        private static readonly (int X, int Y)[] InnerRing = {
            (0, -1),   // Index 0: Zugehörig zu Ecke 0
            (-1, 0),   // Index 1: Zugehörig zu Ecke 1
            (-1, 1),   // Index 2: Zugehörig zu Ecke 2
            (0, 1),    // Index 3: Zugehörig zu Ecke 3
            (1, 0),    // Index 4: Zugehörig zu Ecke 4
            (1, -1)    // Index 5: Zugehörig zu Ecke 5
        };

        // Die 19 Standard-Landschaften vor dem Mischen
        private static List<string> GetDefaultTileTypes() => new() {
            "Wood", "Wood", "Wood", "Wood",          // 4x Wald
            "Sheep", "Sheep", "Sheep", "Sheep",      // 4x Weide
            "Wheat", "Wheat", "Wheat", "Wheat",      // 4x Acker
            "Clay", "Clay", "Clay",                  // 3x Lehm
            "Ore", "Ore", "Ore",                     // 3x Gebirge
            "Desert"                                 // 1x Wüste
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
        public static List<CatanHexTile> GenerateFromSeed(int seed)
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

            // 5. Zuordnung der 6 Ecken aus firstisland.bin auf unseren Gegen-Uhrzeigersinn-Pfad:
            // 0:(-2,0)->1, 1:(0,-2)->0, 2:(-2,2)->2, 3:(0,2)->3, 4:(2,-2)->5, 5:(2,0)->4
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

            return tiles;
        }

        public static List<CatanHexTile> GenerateFromSeedALT4(int seed)
        {
            // --- Phase 1: Generator 1 für die initiale Zuweisung ---
            var base1 = new FastRandom(seed);
            uint x1 = base1.NextUInt();
            uint y1 = base1.NextUInt();
            uint z1 = base1.NextUInt();
            uint w1 = base1.NextUInt() + (uint)seed;
            var tileRng = new FastRandom(x1, y1, z1, w1);

            // 19 Kacheln in Unity-Enum-Reihenfolge (Desert zuerst)
            var terrains = GetDefaultTileTypes();
            tileRng.ShuffleList(terrains);

            // Liste der 19 Kachel-Objekte anlegen (analog zu Unitys PositionedGamePiece-Liste)
            var tiles = new List<CatanHexTile>(19);
            for (int i = 0; i < 19; i++)
            {
                var pos = Fixed19Positions[i];
                string terrain = terrains[i];
                bool isDesert = (terrain == "Desert");

                tiles.Add(new CatanHexTile
                {
                    X = pos.X,
                    Y = pos.Y,
                    TerrainType = terrain,
                    DiceNumber = 0,
                    HasRobber = isDesert
                });
            }

            // --- Phase 2: StepRNG() berechnet den Folgezustand S1 ---
            var baseStep = new FastRandom(seed);
            uint s1X = baseStep.NextUInt();
            uint s1Y = baseStep.NextUInt();
            uint s1Z = baseStep.NextUInt();
            uint s1W = baseStep.NextUInt() + 0U;

            // Generator 2 für die Schnecke und ShuffleLand (aus S1 mit variant = seed)
            var s1Base = new FastRandom(s1X, s1Y, s1Z, s1W);
            uint x2 = s1Base.NextUInt();
            uint y2 = s1Base.NextUInt();
            uint z2 = s1Base.NextUInt();
            uint w2 = s1Base.NextUInt() + (uint)seed;
            var screwRng = new FastRandom(x2, y2, z2, w2);

            // 2x ShuffleLand exakt wie in Unity: Koordinaten (X, Y) der Kacheln tauschen
            for (int run = 0; run < 2; run++)
            {
                int i = tiles.Count;
                while (i > 1)
                {
                    i--;
                    int index = screwRng.Next(i + 1);

                    int tempX = tiles[index].X;
                    int tempY = tiles[index].Y;
                    tiles[index].X = tiles[i].X;
                    tiles[index].Y = tiles[i].Y;
                    tiles[i].X = tempX;
                    tiles[i].Y = tempY;
                }
            }

            // Jetzt das Dictionary nach den endgültigen (X, Y)-Positionen aufbauen
            var tileDict = tiles.ToDictionary(t => (t.X, t.Y));

            // Startecke für die Zahlenchips ziehen (0 bis 5)
            int cornerChoice = screwRng.Next(0, 6);

            var desertTile = tiles.FirstOrDefault(t => t.TerrainType == "Desert");
            System.Diagnostics.Debug.WriteLine(
                $"[[EXAKT]] Seed: {seed} -> Wüste auf ({desertTile?.X}, {desertTile?.Y}), cornerChoice: {cornerChoice}");

            // Unity-Ecken-Index in den Gegen-Uhrzeigersinn-Pfad übersetzen
            int outerOffset = (cornerChoice == 0) ? 0 : (6 - cornerChoice) * 2;
            int innerOffset = (cornerChoice == 0) ? 0 : (6 - cornerChoice);

            var spiralOrder = new List<(int X, int Y)>();
            spiralOrder.AddRange(OuterPerimeter.Skip(outerOffset).Concat(OuterPerimeter.Take(outerOffset)));
            spiralOrder.AddRange(InnerRing.Skip(innerOffset).Concat(InnerRing.Take(innerOffset)));
            spiralOrder.Add((0, 0));

            // Die 18 festen Catan-Zahlen entlang der Spirale verteilen (endgültige Wüste überspringen)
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

            return tiles;
        }

        public static List<CatanHexTile> GenerateFromSeedALT3(int seed)
        {
            // --- Phase 1: Generator 1 für Kacheln (aus Basis-Zustand mit variant = seed) ---
            var base1 = new FastRandom(seed);
            uint x1 = base1.NextUInt();
            uint y1 = base1.NextUInt();
            uint z1 = base1.NextUInt();
            uint w1 = base1.NextUInt() + (uint)seed;
            var tileRng = new FastRandom(x1, y1, z1, w1);

            // 19 Kacheln in Unity-Reihenfolge (Desert zuerst)
            var terrains = GetDefaultTileTypes();
            tileRng.ShuffleList(terrains);

            // Auf die festen 19 Koordinaten legen
            var tileDict = new Dictionary<(int X, int Y), CatanHexTile>();
            for (int i = 0; i < 19; i++)
            {
                var pos = Fixed19Positions[i];
                string terrain = terrains[i];
                bool isDesert = (terrain == "Desert");

                tileDict[pos] = new CatanHexTile
                {
                    X = pos.X,
                    Y = pos.Y,
                    TerrainType = terrain,
                    DiceNumber = 0,
                    HasRobber = isDesert
                };
            }

            // --- Phase 2: StepRNG() berechnet den Folgezustand S1 (mit variant = 0) ---
            var baseStep = new FastRandom(seed);
            uint s1X = baseStep.NextUInt();
            uint s1Y = baseStep.NextUInt();
            uint s1Z = baseStep.NextUInt();
            uint s1W = baseStep.NextUInt() + 0U;

            // Generator 2 für die Schnecke (aus Folgezustand S1 mit variant = seed):
            var s1Base = new FastRandom(s1X, s1Y, s1Z, s1W);
            uint x2 = s1Base.NextUInt();
            uint y2 = s1Base.NextUInt();
            uint z2 = s1Base.NextUInt();
            uint w2 = s1Base.NextUInt() + (uint)seed;
            var screwRng = new FastRandom(x2, y2, z2, w2);

            // Die 2x 18 ShuffleLand-Schritte nachbilden (verbraucht 36 Zahlen):
            for (int run = 0; run < 2; run++)
            {
                int i = 19;
                while (i > 1)
                {
                    i--;
                    screwRng.Next(i + 1);
                }
            }

            // Jetzt zieht GetRandomIslandCorner die Startecke (0 bis 5):
            int cornerChoice = screwRng.Next(0, 6);

            // RAUS
            /*
            int startOffset = cornerChoice * 2;

                    

            // Log-Ausgabe mit doppelten Klammern für einfache Suche:
            System.Diagnostics.Debug.WriteLine($"[[EXAKT]] Seed: {seed} -> Wüsten-Index: {terrains.IndexOf("Desert")}, cornerChoice: {cornerChoice}");

            // Spirale gegen den Uhrzeigersinn aufbauen
            var spiralOrder = new List<(int X, int Y)>();
            spiralOrder.AddRange(OuterPerimeter.Skip(startOffset).Concat(OuterPerimeter.Take(startOffset)));
            */
            //RAUS: spiralOrder.AddRange(InnerRing.Skip(cornerChoice).Concat(InnerRing.Take(cornerChoice)));
            // Unity-Ecken-Index (0 bis 5) in den Gegen-Uhrzeigersinn-Pfad übersetzen:
            int outerOffset = (cornerChoice == 0) ? 0 : (6 - cornerChoice) * 2;
            int innerOffset = (cornerChoice == 0) ? 0 : (6 - cornerChoice);

            // Spirale gegen den Uhrzeigersinn aufbauen
            var spiralOrder = new List<(int X, int Y)>();
            spiralOrder.AddRange(OuterPerimeter.Skip(outerOffset).Concat(OuterPerimeter.Take(outerOffset)));
            spiralOrder.AddRange(InnerRing.Skip(innerOffset).Concat(InnerRing.Take(innerOffset)));
            spiralOrder.Add((0, 0));

            spiralOrder.Add((0, 0));

            // Die 18 festen Catan-Zahlen entlang der Spirale verteilen (Wüste überspringen)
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

            return tileDict.Values.ToList();
        }

        public static List<CatanHexTile> GenerateFromSeedAAAALT2(int seed)
        {
            //var rng = new FastRandom(seed);

            // Jetzt: Die exakte Unity-Kette nachbilden:
            var baseRng = new FastRandom(seed);
            uint rx = baseRng.NextUInt();
            uint ry = baseRng.NextUInt();
            uint rz = baseRng.NextUInt();
            uint rw = baseRng.NextUInt() + (uint)seed;
            var rng = new FastRandom(rx, ry, rz, rw);

            // 1. Die 19 Landschaften 2x per Knuth/Fisher-Yates durchmischen
            var terrains = GetDefaultTileTypes();
            rng.ShuffleList(terrains);

            // 2. Die 19 Kacheln auf die festen 19 Positionen verteilen
            var tileDict = new Dictionary<(int X, int Y), CatanHexTile>();
            for (int i = 0; i < 19; i++)
            {
                var pos = Fixed19Positions[i];
                string terrain = terrains[i];
                bool isDesert = (terrain == "Desert");

                tileDict[pos] = new CatanHexTile
                {
                    X = pos.X,
                    Y = pos.Y,
                    TerrainType = terrain,
                    DiceNumber = 0,
                    HasRobber = isDesert // Räuber startet in der Wüste!
                };
            }

            // 3. Startecke der Spirale mit rng wählen (0 bis 5)
            // Die 6 Außenecken liegen an den Indexen 0, 2, 4, 6, 8, 10 des Außenrings
            int cornerChoice = rng.Next(0, 6);

            // Direkt nach: int cornerChoice = rng.Next(0, 6);
            //MessageBox.Show($"Wüsten-Index: {terrains.IndexOf("Desert")}\ncornerChoice: {cornerChoice}", "Generator-Test");
            System.Diagnostics.Debug.WriteLine($"[[GENERATOR]] Seed: {seed} -> Wüsten-Index: {terrains.IndexOf("Desert")}, cornerChoice: {cornerChoice}");
            int startOffset = (cornerChoice * 2);

            // 4. Den Spiralpfad zusammenbauen: Außenring rotiert + Innenring rotiert + Zentrum
            var spiralOrder = new List<(int X, int Y)>();
            spiralOrder.AddRange(OuterPerimeter.Skip(startOffset).Concat(OuterPerimeter.Take(startOffset)));
            spiralOrder.AddRange(InnerRing.Skip(cornerChoice).Concat(InnerRing.Take(cornerChoice)));
            spiralOrder.Add((0, 0)); // Zentrum als Abschluss

            // 5. ScrewSorting: Die 18 Zahlen entlang der Spirale verteilen (Wüste überspringen!)
            int numIdx = 0;
            foreach (var pos in spiralOrder)
            {
                if (tileDict.TryGetValue(pos, out var tile))
                {
                    if (tile.TerrainType != "Desert" && numIdx < SpiralNumbers.Length)
                    {
                        tile.DiceNumber = SpiralNumbers[numIdx];
                        numIdx++;
                    }
                }
            }

            return tileDict.Values.ToList();
        }

        // Definition der 9 Hafen-Typen
        private static readonly string[] HarborTypes = { "Holz", "Lehm", "Schaf", "Weiz", "Erz", "?", "?", "?", "?" };

        public static List<string> GenerateHarborsFromSeed(int seed)
        {
            var rng = new Random(seed);
            var harbors = HarborTypes.OrderBy(_ => rng.Next()).ToList();

            // Gibt die formatierten Hafen-Zeilen für unser Protokoll zurück
            var result = new List<string>();
            for (int i = 0; i < harbors.Count; i++)
            {
                result.Add($"HAF: {harbors[i]}(Randpos {i + 1})");
            }
            return result;
        }

        public static List<CatanHexTile> GenerateFromSeedALT(int seed)
        {
            //var rng = new FastRandom(seed);

            // Jetzt: Die exakte Unity-Kette nachbilden:
            var baseRng = new FastRandom(seed);
            uint rx = baseRng.NextUInt();
            uint ry = baseRng.NextUInt();
            uint rz = baseRng.NextUInt();
            uint rw = baseRng.NextUInt() + (uint)seed;
            var rng = new FastRandom(rx, ry, rz, rw);

            // 1. Die 19 Landschaften 2x per Knuth/Fisher-Yates durchmischen
            var terrains = GetDefaultTileTypes();
            rng.ShuffleList(terrains);

            // 2. Die 19 Kacheln auf die festen 19 Positionen verteilen
            var tileDict = new Dictionary<(int X, int Y), CatanHexTile>();
            for (int i = 0; i < 19; i++)
            {
                var pos = Fixed19Positions[i];
                string terrain = terrains[i];
                bool isDesert = (terrain == "Desert");

                tileDict[pos] = new CatanHexTile
                {
                    X = pos.X,
                    Y = pos.Y,
                    TerrainType = terrain,
                    DiceNumber = 0,
                    HasRobber = isDesert // Räuber startet in der Wüste!
                };
            }

            // 3. Startecke der Spirale mit rng wählen (0 bis 5)
            // Die 6 Außenecken liegen an den Indexen 0, 2, 4, 6, 8, 10 des Außenrings
            int cornerChoice = rng.Next(0, 6);

            // Direkt nach: int cornerChoice = rng.Next(0, 6);
            //MessageBox.Show($"Wüsten-Index: {terrains.IndexOf("Desert")}\ncornerChoice: {cornerChoice}", "Generator-Test");
            System.Diagnostics.Debug.WriteLine($"[[GENERATOR]] Seed: {seed} -> Wüsten-Index: {terrains.IndexOf("Desert")}, cornerChoice: {cornerChoice}");
            int startOffset = (cornerChoice * 2);

            // 4. Den Spiralpfad zusammenbauen: Außenring rotiert + Innenring rotiert + Zentrum
            var spiralOrder = new List<(int X, int Y)>();
            spiralOrder.AddRange(OuterPerimeter.Skip(startOffset).Concat(OuterPerimeter.Take(startOffset)));
            spiralOrder.AddRange(InnerRing.Skip(cornerChoice).Concat(InnerRing.Take(cornerChoice)));
            spiralOrder.Add((0, 0)); // Zentrum als Abschluss

            // 5. ScrewSorting: Die 18 Zahlen entlang der Spirale verteilen (Wüste überspringen!)
            int numIdx = 0;
            foreach (var pos in spiralOrder)
            {
                if (tileDict.TryGetValue(pos, out var tile))
                {
                    if (tile.TerrainType != "Desert" && numIdx < SpiralNumbers.Length)
                    {
                        tile.DiceNumber = SpiralNumbers[numIdx];
                        numIdx++;
                    }
                }
            }

            return tileDict.Values.ToList();
        }
    }

    // Der originale Marsaglia Xorshift-128 PRNG aus Catan Universe
    public class FastRandom
    {
        // 1. Der Konstruktor mit 4 Werten (Token 0x06004CFF aus dnSpy):
        public FastRandom(uint x, uint y, uint z, uint w)
        {
            this.x = x;
            this.y = y;
            this.z = z;
            this.w = w;
        }

        // 2. Die Methode NextUInt() (Token 0x06004D0B aus dnSpy):
        public uint NextUInt()
        {
            uint num = this.x ^ (this.x << 11);
            this.x = this.y;
            this.y = this.z;
            this.z = this.w;
            return this.w = (this.w ^ (this.w >> 19) ^ (num ^ (num >> 8)));
        }
        private uint x, y, z, w;

        public FastRandom(int seed)
        {
            this.x = (uint)seed;
            this.y = 842502087U;
            this.z = 3579807591U;
            this.w = 273326509U;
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