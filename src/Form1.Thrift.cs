// --- START Form1.Thrift.cs ---
using System.Diagnostics;

namespace CoreWebView2
{
    public partial class Form1
    {
        private static bool TryExtractRobberMove(byte[] bytes, out int targetX, out int targetY)
        {
            targetX = 0;
            targetY = 0;

            for (int i = 0; i <= bytes.Length - 30; i++)
            {
                if (bytes[i] == 0x0C && bytes[i + 1] == 0x00 && bytes[i + 2] == 0x02 &&
                    bytes[i + 3] == 0x08 && bytes[i + 4] == 0x00 && bytes[i + 5] == 0x01 &&
                    bytes[i + 6] == 0x00 && bytes[i + 7] == 0x00 && bytes[i + 8] == 0x00 && bytes[i + 9] == 0x00 &&
                    bytes[i + 10] == 0x0C && bytes[i + 11] == 0x00 && bytes[i + 12] == 0x02)
                {
                    int xOffset = i + 13;
                    if (bytes[xOffset] == 0x08 && bytes[xOffset + 1] == 0x00 && bytes[xOffset + 2] == 0x01 &&
                        bytes[xOffset + 7] == 0x08 && bytes[xOffset + 8] == 0x00 && bytes[xOffset + 9] == 0x02)
                    {
                        targetX = (bytes[xOffset + 3] << 24) | (bytes[xOffset + 4] << 16) | (bytes[xOffset + 5] << 8) | bytes[xOffset + 6];
                        targetY = (bytes[xOffset + 10] << 24) | (bytes[xOffset + 11] << 16) | (bytes[xOffset + 12] << 8) | bytes[xOffset + 13];
                        return true;
                    }
                }
            }
            return false;
        }

        private static List<(int x, int y)> ExtractFaceCoords(byte[] bytes, int startIdx, int endIdx, int maxCount)
        {
            var coords = new List<(int x, int y)>();
            int limit = Math.Min(bytes.Length - 14, endIdx);
            for (int i = startIdx; i <= limit && coords.Count < maxCount; i++)
            {
                if (bytes[i] == 0x08 && bytes[i + 1] == 0x00 && bytes[i + 2] == 0x01 &&
                    bytes[i + 7] == 0x08 && bytes[i + 8] == 0x00 && bytes[i + 9] == 0x02)
                {
                    int x = (bytes[i + 3] << 24) | (bytes[i + 4] << 16) | (bytes[i + 5] << 8) | bytes[i + 6];
                    int y = (bytes[i + 10] << 24) | (bytes[i + 11] << 16) | (bytes[i + 12] << 8) | bytes[i + 13];
                    if (x >= -4 && x <= 4 && y >= -4 && y <= 4)
                    {
                        coords.Add((x, y));
                        i += 13;
                    }
                }
            }
            return coords;
        }

        private static bool TryExtractVertexPosition(byte[] bytes, out (int x, int y) h1, out (int x, int y) h2, out (int x, int y) h3)
        {
            h1 = (0, 0); h2 = (0, 0); h3 = (0, 0);

            for (int i = 0; i <= bytes.Length - 20; i++)
            {
                if (bytes[i] == 0x0C && bytes[i + 1] == 0x00 && bytes[i + 2] == 0x02 &&
                    bytes[i + 3] == 0x08 && bytes[i + 4] == 0x00 && bytes[i + 5] == 0x01 &&
                    bytes[i + 6] == 0x00 && bytes[i + 7] == 0x00 && bytes[i + 8] == 0x00 && bytes[i + 9] == 0x02 &&
                    bytes[i + 10] == 0x0C && bytes[i + 11] == 0x00)
                {
                    var c = ExtractFaceCoords(bytes, i + 13, i + 80, 3);
                    if (c.Count == 3)
                    {
                        h1 = c[0]; h2 = c[1]; h3 = c[2];
                        return true;
                    }
                }
            }

            var all = ExtractFaceCoords(bytes, 0, bytes.Length, 4);
            if (all.Count == 3)
            {
                h1 = all[0]; h2 = all[1]; h3 = all[2];
                return true;
            }
            return false;
        }

        private static bool TryExtractEdgePosition(byte[] bytes, out (int x, int y) a, out (int x, int y) b)
        {
            a = (0, 0); b = (0, 0);

            for (int i = 0; i <= bytes.Length - 20; i++)
            {
                if (bytes[i] == 0x0C && bytes[i + 1] == 0x00 && bytes[i + 2] == 0x02 &&
                    bytes[i + 3] == 0x08 && bytes[i + 4] == 0x00 && bytes[i + 5] == 0x01 &&
                    bytes[i + 6] == 0x00 && bytes[i + 7] == 0x00 && bytes[i + 8] == 0x00 && bytes[i + 9] == 0x01 &&
                    bytes[i + 10] == 0x0C && bytes[i + 11] == 0x00)
                {
                    var c = ExtractFaceCoords(bytes, i + 13, i + 60, 2);
                    if (c.Count == 2)
                    {
                        a = c[0]; b = c[1];
                        return true;
                    }
                }
            }

            var all = ExtractFaceCoords(bytes, 0, bytes.Length, 3);
            if (all.Count == 2)
            {
                a = all[0]; b = all[1];
                return true;
            }
            return false;
        }

        private static int TryExtractUniqueId(byte[] bytes)
        {
            for (int i = 0; i <= Math.Min(40, bytes.Length - 7); i++)
            {
                if (bytes[i] == 0x08 && bytes[i + 1] == 0x00 && bytes[i + 2] == 0x03)
                {
                    int val = (bytes[i + 3] << 24) | (bytes[i + 4] << 16) | (bytes[i + 5] << 8) | bytes[i + 6];
                    if (val > 0 && val < 1000000) return val;
                }
            }
            return -1;
        }

        // Liest bei Bedarf Feld 2 (PlayerId) direkt aus CommonGameActionState (Fallback fuer Rejoin)
        private static int TryExtractThriftPlayerId(byte[] bytes)
        {
            for (int i = 10; i <= Math.Min(28, bytes.Length - 7); i++)
            {
                if (bytes[i] == 0x08 && bytes[i + 1] == 0x00 && bytes[i + 2] == 0x02)
                {
                    int val = (bytes[i + 3] << 24) | (bytes[i + 4] << 16) | (bytes[i + 5] << 8) | bytes[i + 6];
                    if (val >= 0 && val <= 5) return val;
                }
            }
            return -1;
        }

        private static bool TryExtractSelectedI32(byte[] bytes, out int selectedVal)
        {
            selectedVal = -1;
            for (int i = 0; i <= bytes.Length - 18; i++)
            {
                if (bytes[i] == 0x0C && bytes[i + 1] == 0x03 && bytes[i + 2] == 0xF1)
                {
                    for (int k = i + 3; k <= Math.Min(bytes.Length - 7, i + 40); k++)
                    {
                        if (bytes[k] == 0x08 && bytes[k + 1] == 0x00 && bytes[k + 2] == 0x02)
                        {
                            int val = (bytes[k + 3] << 24) | (bytes[k + 4] << 16) | (bytes[k + 5] << 8) | bytes[k + 6];
                            if (val >= 0 && val <= 5) { selectedVal = val; return true; }
                        }
                    }
                }
            }
            return false;
        }

        private static bool TryExtractPlayDevCardType(byte[] bytes, out int cardType)
        {
            cardType = -1;
            for (int i = 0; i <= bytes.Length - 17; i++)
            {
                if (bytes[i] == 0x0C && bytes[i + 1] == 0x00 && bytes[i + 2] == 0x64)
                {
                    for (int k = i + 3; k <= Math.Min(bytes.Length - 7, i + 25); k++)
                    {
                        if (bytes[k] == 0x08 && bytes[k + 1] == 0x00 && bytes[k + 2] == 0x02)
                        {
                            int val = (bytes[k + 3] << 24) | (bytes[k + 4] << 16) | (bytes[k + 5] << 8) | bytes[k + 6];
                            if (val >= 0 && val <= 10) { cardType = val; return true; }
                        }
                    }
                }
            }
            return false;
        }

        private static List<(int resIdx, int count)> ExtractResourceEntries(byte[] bytes, int startIdx, int endIdx)
        {
            var result = new List<(int resIdx, int count)>();
            int limit = Math.Min(endIdx, bytes.Length);
            for (int i = startIdx; i <= limit - 20; i++)
            {
                if (bytes[i] == 0x08 && bytes[i + 1] == 0x00 && bytes[i + 2] == 0x01 &&
                    bytes[i + 3] == 0x00 && bytes[i + 4] == 0x00 && bytes[i + 5] == 0x00 && bytes[i + 6] == 0x03 &&
                    bytes[i + 7] == 0x08 && bytes[i + 8] == 0x00 && bytes[i + 9] == 0x02)
                {
                    int cnt = (bytes[i + 10] << 24) | (bytes[i + 11] << 16) | (bytes[i + 12] << 8) | bytes[i + 13];
                    if (cnt <= 0 || cnt > 20) continue;

                    int searchEnd = Math.Min(limit - 7, i + 45);
                    for (int k = i + 14; k <= searchEnd; k++)
                    {
                        if (bytes[k] == 0x08 && bytes[k + 1] == 0x00 && bytes[k + 2] == 0xC8)
                        {
                            int resId = (bytes[k + 3] << 24) | (bytes[k + 4] << 16) | (bytes[k + 5] << 8) | bytes[k + 6];
                            if (resId >= 0 && resId <= 4)
                            {
                                result.Add((resId, cnt));
                                i = k + 6;
                            }
                            break;
                        }
                    }
                }
            }
            return result;
        }

        private static bool TryExtractTrade(byte[] bytes, out int partnerId, out List<(int resIdx, int count)> giveList, out List<(int resIdx, int count)> getList)
        {
            partnerId = -1;
            giveList = new();
            getList = new();

            int start = -1;
            for (int i = 0; i <= bytes.Length - 20; i++)
            {
                if (bytes[i] == 0x0C && bytes[i + 1] == 0x07 && (bytes[i + 2] == 0xD1 || bytes[i + 2] == 0xD0))  /// <= NEUE ZEILE
                {
                    start = i + 3;
                    break;
                }
            }


            int scanStart = start >= 0 ? start : 10;                                                           /// <= NEUER BLOCK ENDE
            if (start >= 0 && start + 14 < bytes.Length && bytes[start + 7] == 0x08 && bytes[start + 8] == 0x00 && bytes[start + 9] == 0x02)  /// <= NEUER BLOCK START
            {
                partnerId = (bytes[start + 10] << 24) | (bytes[start + 11] << 16) | (bytes[start + 12] << 8) | (bytes[start + 13]);
            }       /// <= NEUER BLOCK ENDE
            /// 

            int f3 = -1;                                                                               /// <= NEUER BLOCK START
            for (int i = bytes.Length - 6; i >= scanStart; i--)
            {
                if (bytes[i] == 0x0C && bytes[i + 1] == 0x00 && bytes[i + 2] == 0x03 &&
                    bytes[i + 3] == 0x0F && bytes[i + 4] == 0x00 && bytes[i + 5] == 0x01)
                {
                    f3 = i;
                    break;
                }
            }

            int f2 = -1;
            if (f3 > scanStart)
            {
                for (int i = f3 - 6; i >= scanStart; i--)
                {
                    if (bytes[i] == 0x0C && bytes[i + 1] == 0x00 && bytes[i + 2] == 0x02 &&
                        bytes[i + 3] == 0x0F && bytes[i + 4] == 0x00 && bytes[i + 5] == 0x01)
                    {
                        f2 = i;
                        break;
                    }
                }
            }                                                                                          /// <= NEUER BLOCK ENDE

            if (f2 < 0 || f3 < 0) return false;
            giveList = ExtractResourceEntries(bytes, f2, f3);
            getList = ExtractResourceEntries(bytes, f3, bytes.Length);
            return giveList.Count > 0 || getList.Count > 0;
        }
        private static bool TryExtractMonopolyResource(byte[] bytes, out int resIdx)
        {
            resIdx = -1;
            for (int i = 0; i <= bytes.Length - 10; i++)
            {
                if (bytes[i] == 0x0C && bytes[i + 1] == 0x03 && (bytes[i + 2] == 0xF2 || bytes[i + 2] == 0xF5)) /// <= NEUE ZEILE
                {
                    for (int k = i + 3; k <= Math.Min(bytes.Length - 7, i + 25); k++)
                    {
                        if (bytes[k] == 0x08 && bytes[k + 1] == 0x00 && bytes[k + 2] == 0x01)
                        {
                            int r = (bytes[k + 3] << 24) | (bytes[k + 4] << 16) | (bytes[k + 5] << 8) | bytes[k + 6];
                            if (r >= 0 && r <= 4) { resIdx = r; return true; }
                        }
                    }
                }
            }
            return false;
        }

        private static int TerrainToResIndex(string terrain) => terrain switch
        {
            "Wood" => 0,
            "Clay" => 1,
            "Brick" => 1,
            "Sheep" => 2,
            "Wheat" => 3,
            "Ore" => 4,
            _ => -1
        };

        private static string DevCardTypeName(int cardType) => cardType switch
        {
            0 => "Ritter",
            1 => "Straßenbau",
            2 => "Erfindung",
            3 => "Monopol",
            4 => "Siegpunkt",
            _ => $"Entw#{cardType}"
        };

        private static void ConsumeKnownResources(PlayerTrack p, params (int resIdx, int count)[] costs)
        {
            foreach (var (resIdx, count) in costs)
            {
                if (resIdx < 0 || resIdx >= 5 || count <= 0) continue;
                p.TotalCards = Math.Max(0, p.TotalCards - count);
                if (p.Res[resIdx] >= count)
                {
                    p.Res[resIdx] -= count;
                }
                else
                {
                    int deficit = count - p.Res[resIdx];
                    p.Res[resIdx] = 0;
                    if (p.UnknownGained >= deficit) p.UnknownGained -= deficit;
                    else { p.UnknownGained = 0; p.HandUncertain = true; }
                }


            }
            if (p.TotalCards == 0)                                                                   /// <= NEUER BLOCK START
            {
                Array.Clear(p.Res);
                p.UnknownGained = 0;
                p.HandUncertain = false;
            }
        }

        private bool TryDecodeGameAction(string base64, int ownerIndex, string source, out string summary)
        {
            summary = "";
            if (string.IsNullOrEmpty(base64)) return false;

            try
            {
                byte[] bytes = Convert.FromBase64String(base64);
                if (bytes.Length < 16) return false;

                int actionId = -1;
                if (bytes[0] == 0x0C && bytes[1] == 0x00 && bytes[2] == 0x01 &&
                    bytes[3] == 0x08 && bytes[4] == 0x00 && bytes[5] == 0x01)
                {
                    actionId = (bytes[6] << 24) | (bytes[7] << 16) | (bytes[8] << 8) | bytes[9];
                }

                if (ownerIndex < 0)
                {
                    int thriftOwner = TryExtractThriftPlayerId(bytes);
                    if (thriftOwner >= 0) ownerIndex = thriftOwner;
                }

                int uniqueId = TryExtractUniqueId(bytes);
                string dedupKey = $"{actionId}:{ownerIndex}:{uniqueId}:{(bytes.Length > 24 ? BitConverter.ToString(bytes, bytes.Length - 8, 8) : bytes.Length)}";

                string actName = Enum.IsDefined(typeof(CatanGameActionId), actionId) ? ((CatanGameActionId)actionId).ToString() : $"#{actionId}";
                int maxTail = (actionId == 500 || actionId == 502 || actionId == 5) ? 300 : 96;        /// <= NEUER BLOCK START
                int tailLen = Math.Min(maxTail, bytes.Length);                                         /// <= NEUER BLOCK ENDE

                string hexTail = BitConverter.ToString(bytes, bytes.Length - tailLen, tailLen);
                AppendActionDumpLine($"[{source} Sp={ownerIndex} Id={actionId}({actName}) Step={uniqueId}] {hexTail}");

                // 1. Würfelwurf (2er-Liste aus 1..6)
                // 1. Würfelwurf (nur bei Base_RollDice = 3, sonst triggern 2er-Opferlisten in Id=35)  /// <= NEUE ZEILE
                if (actionId == (int)CatanGameActionId.Base_RollDice)                               /// <= NEUER BLOCK START
                {
                    for (int i = 0; i <= bytes.Length - 13; i++)
                    {
                        if (bytes[i] == 0x08 &&
                            bytes[i + 1] == 0x00 && bytes[i + 2] == 0x00 && bytes[i + 3] == 0x00 && bytes[i + 4] == 0x02)
                        {
                            int d1 = (bytes[i + 5] << 24) | (bytes[i + 6] << 16) | (bytes[i + 7] << 8) | bytes[i + 8];
                            int d2 = (bytes[i + 9] << 24) | (bytes[i + 10] << 16) | (bytes[i + 11] << 8) | bytes[i + 12];

                            if (d1 >= 1 && d1 <= 6 && d2 >= 1 && d2 <= 6)
                            {
                                int rollSum = d1 + d2;
                                summary = $"WÜRFEL: {d1} + {d2} = {rollSum}";
                                this.BeginInvoke((Action)(() =>
                                {
                                    if (_processedActionKeys.Add(dedupKey))
                                    {
                                        if (ownerIndex >= 0) _activePlayerIndex = ownerIndex;
                                        _activeTradeOffer = "";
                                        _lastDiceText = $"{d1}+{d2}={rollSum}";
                                        _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} Wurf {_lastDiceText}";
                                        if (source != "REJOIN" && ownerIndex == _myPlayerIndex) StopMyTurnTimer();
                                        DistributeDiceIncome(rollSum);
                                        UpdateProtocolPreview(force: true);
                                    }
                                }));
                                return true;
                            }
                        }
                    }
                }                                                                                   /// <= NEUER BLOCK ENDE

                // 2. Alle weiteren Spielaktionen auf UI-Thread anwenden
                this.BeginInvoke((Action)(() =>
                {
                    if (!_processedActionKeys.Add(dedupKey)) return;
                    ApplyDecodedGameActionOnUi(actionId, ownerIndex, source, bytes);
                }));

                if (actionId == 3) { summary = "Würfeln"; return true; }
                if (actionId == 14) { summary = "Zugende"; return true; }
                if (actionId == 6 && TryExtractRobberMove(bytes, out int rx, out int ry))
                {
                    summary = $"RÄUBER auf Feld ({rx}, {ry})";
                    return true;
                }

                summary = Enum.IsDefined(typeof(CatanGameActionId), actionId) ? ((CatanGameActionId)actionId).ToString() : $"Aktion #{actionId}";
                return true;
            }
            catch
            {
                return false;
            }
        }

        private void ApplyDecodedGameActionOnUi(int actionId, int ownerIndex, string source, byte[] bytes)
        {
            if (ownerIndex >= 0 && actionId != (int)CatanGameActionId.Base_Robber_HandOverResourcesToRobber)
                _activePlayerIndex = ownerIndex;

            var player = GetOrCreatePlayer(ownerIndex);

            switch (actionId)
            {
                case (int)CatanGameActionId.Base_Robber_Move:
                    if (TryExtractRobberMove(bytes, out int rx, out int ry))
                    {
                        _boardView?.MoveRobberTo(rx, ry);
                        string rLbl = CatanBoardControl.TryMapAxialToRowCol(rx, ry, out int rr, out int rc) ? $"T({rr}-{rc})" : $"({rx},{ry})";
                        _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} Räuber -> {rLbl}";
                    }
                    break;

                case (int)CatanGameActionId.Base_StartPhase_BuildSettlement:
                case (int)CatanGameActionId.Base_BuildSettlement:
                    if (TryExtractVertexPosition(bytes, out var sh1, out var sh2, out var sh3) &&
                        CatanBoardControl.TryVertexToLandCorner(sh1, sh2, sh3, out int slx, out int sly, out int scIdx, out string sLabel))
                    {
                        string vKey = CatanBoardControl.MakeVertexKey(sh1, sh2, sh3);
                        if (!_buildingRecords.ContainsKey(vKey))
                        {
                            var hexes = new[] { sh1, sh2, sh3 };
                            _buildingRecords[vKey] = new BuildingRecord
                            {
                                PlayerId = ownerIndex,
                                IsCity = false,
                                Hexes = hexes,
                                VertexKey = vKey,
                                Label = sLabel
                            };
                            _boardView.Buildings.Add(new CatanBuilding
                            {
                                X = slx,
                                Y = sly,
                                CornerIndex = scIdx,
                                PlayerId = ownerIndex,
                                IsCity = false,
                                VertexKey = vKey,
                                ProtocolLabel = sLabel
                            });
                            player.SettlementsCount++;

                            if (actionId == (int)CatanGameActionId.Base_StartPhase_BuildSettlement)
                            {
                                player.StartSettlementsPlaced++;
                                if (player.StartSettlementsPlaced == 2) GrantStartResources(ownerIndex, hexes);
                            }
                            else
                            {
                                ConsumeKnownResources(player, (0, 1), (1, 1), (2, 1), (3, 1));
                            }

                            RecalculateLongestRoads();
                            _boardView.Invalidate();
                            _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} Siedlung {sLabel}";
                        }
                    }
                    break;

                case (int)CatanGameActionId.Base_BuildCity:
                    
                    if (TryExtractVertexPosition(bytes, out var ch1, out var ch2, out var ch3))
                    {
                        string vKey = CatanBoardControl.MakeVertexKey(ch1, ch2, ch3);
                        if (_buildingRecords.TryGetValue(vKey, out var rec) && !rec.IsCity)
                        {
                            rec.IsCity = true;
                            var uiB = _boardView.Buildings.FirstOrDefault(b => b.VertexKey == vKey);
                            if (uiB != null) uiB.IsCity = true;
                            player.SettlementsCount = Math.Max(0, player.SettlementsCount - 1);
                            player.CitiesCount++;
                            _boardView.Invalidate();
                            _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} Stadt {rec.Label}";
                        }
                    }
                    break;

                case (int)CatanGameActionId.Base_StartPhase_BuildRoad:
                case (int)CatanGameActionId.Base_BuildRoad:
                case (int)CatanGameActionId.Base_BuildFreeRoad:
                    if (TryExtractEdgePosition(bytes, out var ra, out var rb) &&
                        CatanBoardControl.TryEdgeToLandCorners(ra, rb, out int rlx, out int rly, out int rc1, out int rc2, out string vk1, out string vk2, out string rLabel))
                    {
                        string eKey = CatanBoardControl.MakeEdgeKey(ra, rb);
                        if (!_boardView.Roads.Any(r => r.EdgeKey == eKey))
                        {
                            _boardView.Roads.Add(new CatanRoad
                            {
                                X1 = rlx,
                                Y1 = rly,
                                CornerIndex1 = rc1,
                                CornerIndex2 = rc2,
                                PlayerId = ownerIndex,
                                EdgeKey = eKey,
                                VertexKey1 = vk1,
                                VertexKey2 = vk2,
                                ProtocolLabel = rLabel
                            });

                            if (actionId == (int)CatanGameActionId.Base_BuildRoad)
                                ConsumeKnownResources(player, (0, 1), (1, 1));

                            RecalculateLongestRoads();
                            _boardView.Invalidate();
                            _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} Straße {rLabel}";

                            // Exakte Schlangen-Reihenfolge der Gründungsphase für den 30s-Countdown
                            if (source != "REJOIN" && actionId == (int)CatanGameActionId.Base_StartPhase_BuildRoad && _players.Count >= 3)
                            {
                                int n = _players.Count;
                                int nextPlayer;
                                if (player.StartSettlementsPlaced <= 1)
                                {
                                    bool allFirstDone = _players.Values.All(pl => pl.StartSettlementsPlaced >= 1);
                                    nextPlayer = allFirstDone ? ownerIndex : (ownerIndex + 1) % n;
                                }
                                else
                                {
                                    bool allSecondDone = _players.Values.All(pl => pl.StartSettlementsPlaced >= 2);
                                    nextPlayer = allSecondDone ? ownerIndex : (ownerIndex - 1 + n) % n;
                                }

                                if (nextPlayer == _myPlayerIndex) StartMyTurnTimer(80);
                                else if (ownerIndex == _myPlayerIndex) StopMyTurnTimer();
                            }
                        }
                    }
                    break;

                case (int)CatanGameActionId.Base_BuyDevelopmentCard:
                    ConsumeKnownResources(player, (2, 1), (3, 1), (4, 1));
                    player.DevCardsInHand++;
                    if (TryExtractPlayDevCardType(bytes, out int boughtType) && ownerIndex == _myPlayerIndex)
                    {
                        player.OwnDevCards.Add(DevCardTypeName(boughtType));
                    }
                    _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} kauft Entw.-Karte";
                    break;

                case (int)CatanGameActionId.Base_PlayDevelopmentCard:
                    player.DevCardsInHand = Math.Max(0, player.DevCardsInHand - 1);
                    if (TryExtractPlayDevCardType(bytes, out int playedType))
                    {
                        string cardName = DevCardTypeName(playedType);
                        if (ownerIndex == _myPlayerIndex) player.OwnDevCards.Remove(cardName);
                        if (playedType == 0)
                        {
                            player.KnightsPlayed++;
                            RecalculateLargestArmy(ownerIndex);
                        }
                        _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} spielt {cardName}";
                    }
                    else
                    {
                        player.KnightsPlayed++;
                        RecalculateLargestArmy(ownerIndex);
                        _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} spielt Entw.-Karte";
                    }
                    break;

                case (int)CatanGameActionId.Base_DevCard_Inventor_SelectResources:
                    var invList = ExtractResourceEntries(bytes, 0, bytes.Length);
                    foreach (var (rIdx, cnt) in invList)
                    {
                        player.Res[rIdx] += cnt;
                        player.TotalCards += cnt;
                    }
                    _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} Erfindung (+{invList.Sum(x => x.count)})";
                    break;

                case (int)CatanGameActionId.Base_DevCard_Monopoly_SelectResourceType:
                    if (TryExtractMonopolyResource(bytes, out int monoRes))
                    {
                        int stolenTotal = 0;
                        foreach (var other in _players.Values.Where(x => x.Index != ownerIndex))
                        {
                            if (other.Res[monoRes] > 0)
                            {
                                stolenTotal += other.Res[monoRes];
                                other.TotalCards = Math.Max(0, other.TotalCards - other.Res[monoRes]);
                                other.Res[monoRes] = 0;
                            }
                            if (other.UnknownGained > 0) other.HandUncertain = true;
                        }
                        player.Res[monoRes] += stolenTotal;
                        player.TotalCards += stolenTotal;
                        _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} Monopol ({stolenTotal}x)";
                    }
                    break;

                case (int)CatanGameActionId.Base_Robber_HandOverResourcesToRobber:
                    var discarded = ExtractResourceEntries(bytes, 0, bytes.Length);
                    foreach (var (rIdx, cnt) in discarded)
                        ConsumeKnownResources(player, (rIdx, cnt));
                    _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} wirft {discarded.Sum(x => x.count)} ab";
                    break;

                case (int)CatanGameActionId.Base_SelectPlayerToRob:
                    if (TryExtractSelectedI32(bytes, out int victimId) && victimId != ownerIndex)
                    {
                        var victim = GetOrCreatePlayer(victimId);
                        if (victim.TotalCards > 0)
                        {
                            victim.TotalCards = Math.Max(0, victim.TotalCards - 1);
                            player.TotalCards++;

                            // Hat das Opfer genau 1 sichere Ressourcensorte > 0, ziehen wir sie direkt ab  /// <= NEUER BLOCK START
                            int nonZeroCount = 0;
                            int onlyResIdx = -1;
                            for (int r = 0; r < 5; r++)
                            {
                                if (victim.Res[r] > 0) { nonZeroCount++; onlyResIdx = r; }
                            }

                            if (nonZeroCount == 1 && !victim.HandUncertain && victim.UnknownGained == 0)
                            {
                                victim.Res[onlyResIdx]--;
                                player.Res[onlyResIdx]++;
                            }
                            else
                            {
                                victim.HandUncertain = true;
                                player.UnknownGained++;
                                player.HandUncertain = true;
                            }                                                                       /// <= NEUER BLOCK ENDE
                        }
                        _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} klaut von {GetShortPlayerLabel(victimId)}";
                    }
                    break;

                case (int)CatanGameActionId.Trade_Bank:
                case (int)CatanGameActionId.Trade_FinishTrade:
                    _activeTradeOffer = "";
                    if (TryExtractTrade(bytes, out int partnerId, out var giveList, out var getList))
                    {
                        foreach (var (rIdx, cnt) in giveList) ConsumeKnownResources(player, (rIdx, cnt));
                        foreach (var (rIdx, cnt) in getList) { player.Res[rIdx] += cnt; player.TotalCards += cnt; }

                        if (actionId == (int)CatanGameActionId.Trade_FinishTrade && partnerId >= 0 && partnerId != ownerIndex)
                        {
                            var partner = GetOrCreatePlayer(partnerId);
                            foreach (var (rIdx, cnt) in getList) ConsumeKnownResources(partner, (rIdx, cnt));
                            foreach (var (rIdx, cnt) in giveList) { partner.Res[rIdx] += cnt; partner.TotalCards += cnt; }
                            _lastActionHint = $"Handel {GetShortPlayerLabel(ownerIndex)} <-> {GetShortPlayerLabel(partnerId)}";
                        }
                        else
                        {
                            _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} Bank-Tausch";
                        }
                    }
                    break;

                case (int)CatanGameActionId.Trade_CancelTrade:
                    _activeTradeOffer = "";
                    break;

                case (int)CatanGameActionId.Base_EndTurn:
                    _activeTradeOffer = "";
                    if (_players.Count > 0 && ownerIndex >= 0) _activePlayerIndex = (ownerIndex + 1) % _players.Count;
                    _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} Zugende";
                    if (source != "REJOIN")
                    {
                        if (_activePlayerIndex == _myPlayerIndex && _myPlayerIndex >= 0) StartMyTurnTimer(80);
                        else if (ownerIndex == _myPlayerIndex) StopMyTurnTimer();
                    }
                    break;
            }

            UpdateProtocolPreview(force: true);
        }

        public enum CatanGameActionId
        {
            Invalid = -1,
            Base_SetupPlayerInventory,
            Base_RollDice = 3,
            Base_PlayDevelopmentCard,
            Base_Robber_HandOverResourcesToRobber,
            Base_Robber_Move,
            Base_RobPlayer,
            Base_DistributeResources = 9,
            Base_BuildSettlement,
            Base_BuildRoad,
            Base_BuildCity,
            Base_BuyDevelopmentCard,
            Base_EndTurn,
            Base_DevCard_Inventor_SelectResources = 18,
            Base_DevCard_Inventor_DistributeResources,
            Base_DevCard_Monopoly_SelectResourceType,
            Base_DevCard_Monopoly_HandOverResourcesToPlayer,
            Base_StartPhase_BuildSettlement = 23,
            Base_StartPhase_BuildRoad,
            Base_StartPhase_DistributeResources,
            Base_StartGame,
            Base_ShuffleDevCardStack,
            Base_CheckLongestRoad,
            Base_WinGame,
            Base_CheckLargestArmy,
            Base_CheckHarborMaster = 32,
            Base_StartPhase_NextPlayer,
            Base_BuildFreeRoad,
            Base_SelectPlayerToRob,
            Base_NextPlayer,
            Base_ShuffleDiceStack,
            Base_StartPhase_BuildFreeRoad,
            Base_NextPlayer_SixPlayer,
            Cak_SetupPlayerInventory = 100,
            Cak_SetupGame,
            Cak_StartPhase_BuildSettlement,
            Cak_StartPhase_BuildCity,
            Cak_StartPhase_BuildRoad,
            Cak_BuyCityImprovement,
            Cak_BuildMetropol,
            Cak_LoseMetropol,
            Cak_ShuffleProgressCardStacks,
            Cak_BuildKnight,
            Cak_ActivateKnight,
            Cak_UpgradeKnight,
            Cak_MoveKnight,
            Cak_RemoveRobber,
            Cak_ReplaceKnight,
            Cak_BuildWall,
            Cak_DistributeResources,
            Cak_Robber_HandOverResourcesToRobber,
            Cak_ScienceBonusDistribution = 120,
            Cak_RollDice = 151,
            Cak_DistributeProgressCards,
            Cak_DiscardProgressCardsAfterDice,
            Cak_PlayProgressCard,
            Cak_MoveBarbarians,
            Cak_BarbariansDefenderOfCatan,
            Cak_BarbariansChooseProgressCard,
            Cak_BarbariansLoseCity,
            Cak_BarbariansReset,
            Cak_BuildCity,
            Cak_Trade_Bank,
            Cak_RemoveKnight,
            Cak_DiscardProgressCardsAfterTurn,
            Cak_BankSixPlayerExtraordinaryRound,
            Cak_PlayProgressCard_Victory = 200,
            Cak_PlayProgressCard_Mining,
            Cak_PlayProgressCard_Irrigation,
            Cak_PlayProgressCard_Merchant,
            Cak_PlayProgressCard_Crane,
            Cak_PlayProgressCard_Engineer,
            Cak_PlayProgressCard_Medicine,
            Cak_PlayProgressCard_Smith,
            Cak_PlayProgressCard_Warlord = 209,
            Cak_PlayProgressCard_Alchemist,
            Cak_PlayProgressCard_ResourceMonopoly,
            Cak_PlayProgressCard_TradeMonopoly,
            Cak_PlayProgressCard_DistributeMonopoly,
            Cak_PlayProgressCard_Inventor,
            Cak_PlayProgressCard_MasterMerchant,
            Cak_PlayProgressCard_CommercialHarbor,
            Cak_PlayProgressCard_Bishop,
            Cak_PlayProgressCard_Saboteur,
            Cak_PlayProgressCard_Wedding,
            Cak_PlayProgressCard_MerchantFleet,
            Cak_PlayProgressCard_Intrigue,
            Cak_PlayProgressCard_Deserter,
            Cak_PlayProgressCard_Diplomat,
            Cak_PlayProgressCard_Diplomat_PlaceRoad,
            Cak_PlayProgressCard_Spy,
            Cak_CommercialHarbor_PlayerChooseCommodity = 250,
            Cak_Bishop_RobPlayers,
            Cak_Deserter_SelectKnight,
            Cak_Deserter_BuildKnight,
            Cak_Spy_SelectCard,
            Cak_Cancel_Smith,
            Cak_Medicine_BuildCity,
            Seafarer_BuildShip = 300,
            Seafarer_MoveShip,
            Seafarer_BuildSettlement,
            Seafarer_StartPhase_BuildRoadShip,
            Seafarer_StartPhase_BuildSettlement,
            Seafarer_RobberPirat_Move,
            Seafarer_RobberPirat_SelectPlayer,
            Seafarer_ChooseGoldfieldResource = 308,
            Seafarer_Check_FogField,
            Seafarer_Check_Treasure,
            Seafarer_Shuffle_TileValueList,
            Seafarer_DistributeFogField,
            Seafarer_StartPhase_DistributeFogField,
            Seafarer_GoldDistributeFogField,
            Seafarer_StartPhase_GoldDistributeFogField,
            Seafarer_StartPhase_ShuffleTreasures,
            Seafarer_Treasure_BrickWoolGrain,
            Seafarer_Treasure_ChooseResource,
            Seafarer_Treasure_GetACard,
            Seafarer_Treasure_Roads,
            Seafarer_BuildFreeRoad,
            Seafarer_Check_FogField_FogIsland,
            Seafarer_StartPhase_Treasure_BrickWoolGrain,
            Seafarer_StartPhase_Treasure_ChooseResource,
            Seafarer_StartPhase_Treasure_GetACard,
            Seafarer_StartPhase_Treasure_Roads,
            Seafarer_Shuffle_Harbors,
            Seafarer_Shuffle_Islands,
            Seafarer_ReductionInResources,
            Seafarer_PlaceValueChip,
            Seafarer_StartPhase_BuildFreeRoad,
            CakSf_StartPhase_BuildSettlement = 400,
            CakSf_StartPhase_BuildCity,
            CakSf_RemoveRobber,
            CakSf_PlayProgressCard_Diplomat = 405,
            CakSf_PlayProgressCard_Diplomat_PlaceRoad,
            CakSf_StartPhase_Treasure_GetACard,
            CakSf_Treasure_GetACard,
            Trade_FinishTrade = 500,
            Trade_CancelTrade,
            Trade_Bank,
            Trade_FinishTradeSixPlayer,
            Trade_BankSixPlayerExtraordinaryRound,
            Inka_StartPhase_BuildSettlement = 600,
            Inka_StartPhase_BuildRoad,
            Inka_StartPhase_DistributeStartResources,
            Inka_DistributeResources,
            Inka_Robber_HandOverResourcesToRobber,
            Inka_Robber_Move,
            Inka_BuildSettlement,
            Inka_BuildRoad,
            Inka_CheckLongestRoad,
            Inka_CheckLargestArmy,
            Inka_CheckFall,
            Inka_BuildNewSettlement,
            Inka_CheckDevCardStack,
            Inka_BuildFreeRoad,
            Inka_UseKnightBonus,
            Inka_DevCard_Monopoly_HandOverResourcesToPlayer,
            Inka_BuildCity,
            Inka_SetupPlayerClans,
            Inka_Trade_Bank = 650,
            SpecialScenario_StartPhase_BuildRoadShip = 701,
            SpecialScenario_StartPhase_PlaceSettlement,
            SpecialScenario_StartPhase_PlaceCity,
            GreatCanal_DistributeResources = 730,
            GreatCanal_BuildCanal,
            GreatCanal_BuildSettlement,
            GreatCanal_BuildShip,
            GreatCanal_MoveShip,
            GreatCanal_Trade_Bank,
            GreatCanal_ChooseGoldfieldResource,
            GreatCanal_PlayProgressCard_Inventor,
            SpecialScenario_BuildKnight,
            GreatCanal_Deserter_BuildKnight,
            GreatCanal_StartPhase_TurnValueChips,
            GreatCanal_BuildFreeRoad,
            GreatCanal_PlayProgressCard_Diplomat_PlaceRoad,
            EnchantedLand_BuildRoad = 750,
            EnchantedLand_BuildCity,
            EnchantedLand_MoveKnight,
            EnchantedLand_KillingADragon,
            EnchantedLand_ReplaceKnight,
            EnchantedLand_PlayProgressCard_Intrigue,
            EnchantedLand_Deserter_SelectKnight,
            EnchantedLand_Deserter_BuildKnight,
            EnchantedLand_PlayProgressCard_Inventor,
            EnchantedLand_Medicine_BuildCity,
            EnchantedLand_PlayProgressCard,
            EnchantedLand_PlayProgressCard_Deserter,
            EnchantedLand_BuildFreeRoad,
            EnchantedLand_PlayProgressCard_Diplomat_PlaceRoad,
            EnchantedLand_RemoveKnight,
            BigGame_SetupBoard = 800,
            BigGame_SetupRobbers,
            BigGame_StartPhase_PromoteSettlement,
            BigGame_StartPhase_DistributeSelectSettlement,
            BigGame_PlayDevCardKnight = 805,
            BigGame_RerollDiceForRobbers = 808,
            BigGame_MoveRobbers,
            BigGame_MoveRobberAfterDevCard,
            BigGame_GetRobberResourcesAfterDevCard = 812,
            BigGame_ChooseRobberResourcesAfterDevCard,
            BigGame_ServerGameStart = 818,
            BigGame_StartGame = 821,
            BigGame_PlayDevelopmentCard,
            BigGame_RollDice,
            BigGame_NextSide,
            BigGame_EndTurn = 826,
            BigGame_HandOverResourcesToRobber = 829,
            BigGame_StartNeighbourActions = 831,
            BigGame_ApplyNeighbourAction,
            BigGame_DistributeResources = 844,
            BigGame_BuildSettlement,
            BigGame_AwaitVictoryVerification = 848,
            BigGame_SetupPlayerInventory,
            BigGame_ShuffleDevCardStack,
            BigGame_BuildRoad,
            BigGame_BuildCity,
            BigGame_BuyDevelopmentCard,
            BigGame_BuildShip,
            BigGame_MoveShip,
            BigGame_FinishTrade,
            BigGame_CancelTrade,
            BigGame_TradeBank,
            BigGame_DevCard_Inventor_SelectResources,
            BigGame_BuildFreeRoad = 861,
            BigGame_CheckLargestArmy,
            BigGame_CheckLongestRoad,
            BigGame_Win = 865,
            BigGame_ReconnectFinished,
            BigGame_BuildFinalLeaderboard,
            BigGame_ReconnectMoveRobbersViaDevCard,
            BigGame_BuildFreeRoadFailed,
            Test_SkipStart = 1000
        }
    }
}
// --- ENDE Form1.Thrift.cs ---