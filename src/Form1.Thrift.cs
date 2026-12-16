// --- START Form1.Thrift.cs ---
using System;
using System.Collections.Generic;
using System.Linq;

namespace CoreWebView2
{
    public partial class Form1
    {
        private static int ReadInt32BE(byte[] b, int offset) =>
            (b[offset] << 24) | (b[offset + 1] << 16) | (b[offset + 2] << 8) | b[offset + 3];

        private static int TryExtractStepNumber(byte[] bytes)
        {
            int start = Math.Max(0, bytes.Length - 24);
            for (int i = bytes.Length - 7; i >= start; i--)
            {
                if (bytes[i] == 0x08 && bytes[i + 1] == 0x00 && bytes[i + 2] == 0x17)
                    return ReadInt32BE(bytes, i + 3);
            }
            return -1;
        }

        private static bool HasCandidateList(byte[] bytes)
        {
            for (int i = 0; i <= bytes.Length - 4; i++)
            {
                if (bytes[i] == 0x0F && bytes[i + 1] == 0x00 && bytes[i + 2] == 0x01 && bytes[i + 3] == 0x0C)
                    return true;
            }
            return false;
        }

        private static List<(int x, int y)> ExtractFaceCoords(byte[] bytes, int start, int end, int maxCount)
        {
            var c = new List<(int x, int y)>();
            int limit = Math.Min(end, bytes.Length - 14);
            for (int i = Math.Max(0, start); i <= limit; i++)
            {
                if (bytes[i] == 0x08 && bytes[i + 1] == 0x00 && bytes[i + 2] == 0x01 &&
                    bytes[i + 7] == 0x08 && bytes[i + 8] == 0x00 && bytes[i + 9] == 0x02)
                {
                    int x = ReadInt32BE(bytes, i + 3);
                    int y = ReadInt32BE(bytes, i + 10);
                    if (Math.Abs(x) <= 5 && Math.Abs(y) <= 5)
                    {
                        c.Add((x, y));
                        if (c.Count >= maxCount) break;
                        i += 13;
                    }
                }
            }
            return c;
        }

        private static bool TryExtractRobberMove(byte[] bytes, out int targetX, out int targetY)
        {
            targetX = 0; targetY = 0;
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
                        targetX = ReadInt32BE(bytes, xOffset + 3);
                        targetY = ReadInt32BE(bytes, xOffset + 10);
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool TryExtractVertexPosition(byte[] bytes, out (int x, int y) h1, out (int x, int y) h2, out (int x, int y) h3)
        {
            h1 = default; h2 = default; h3 = default;

            // 1. Gezielt nach SelectedPosition (Feld 2: 0C 00 02) mit PosType == 2 (Corner) suchen
            for (int i = 0; i <= bytes.Length - 20; i++)
            {
                if (bytes[i] == 0x0C && bytes[i + 1] == 0x00 && bytes[i + 2] == 0x02 &&
                    bytes[i + 3] == 0x08 && bytes[i + 4] == 0x00 && bytes[i + 5] == 0x01 &&
                    bytes[i + 6] == 0x00 && bytes[i + 7] == 0x00 && bytes[i + 8] == 0x00 && bytes[i + 9] == 0x02 &&
                    bytes[i + 10] == 0x0C && bytes[i + 11] == 0x00)
                {
                    var coords = ExtractFaceCoords(bytes, i + 13, i + 80, 3);
                    if (coords.Count == 3)
                    {
                        h1 = coords[0]; h2 = coords[1]; h3 = coords[2];
                        return true;
                    }
                }
            }

            // 2. Fallback: Nur wenn keine Kandidatenliste im Paket steht und exakt 3 Koordinaten vorhanden sind
            if (!HasCandidateList(bytes))
            {
                var all = ExtractFaceCoords(bytes, 0, bytes.Length, 4);
                if (all.Count == 3)
                {
                    h1 = all[0]; h2 = all[1]; h3 = all[2];
                    return true;
                }
            }

            return false;
        }

        private static bool TryExtractEdgePosition(byte[] bytes, out (int x, int y) a, out (int x, int y) b)
        {
            a = default; b = default;

            // 1. Gezielt nach SelectedPosition (Feld 2: 0C 00 02) mit PosType == 1 (Edge) suchen
            for (int i = 0; i <= bytes.Length - 20; i++)
            {
                if (bytes[i] == 0x0C && bytes[i + 1] == 0x00 && bytes[i + 2] == 0x02 &&
                    bytes[i + 3] == 0x08 && bytes[i + 4] == 0x00 && bytes[i + 5] == 0x01 &&
                    bytes[i + 6] == 0x00 && bytes[i + 7] == 0x00 && bytes[i + 8] == 0x00 && bytes[i + 9] == 0x01 &&
                    bytes[i + 10] == 0x0C && bytes[i + 11] == 0x00)
                {
                    var coords = ExtractFaceCoords(bytes, i + 13, i + 65, 2);
                    if (coords.Count == 2)
                    {
                        a = coords[0]; b = coords[1];
                        return true;
                    }
                }
            }

            // 2. Fallback: Nur wenn keine Kandidatenliste im Paket steht und exakt 2 Koordinaten vorhanden sind
            if (!HasCandidateList(bytes))
            {
                var all = ExtractFaceCoords(bytes, 0, bytes.Length, 3);
                if (all.Count == 2)
                {
                    a = all[0]; b = all[1];
                    return true;
                }
            }

            return false;
        }

        private static List<(int resId, int count)> ExtractResourceEntries(byte[] bytes, int startIdx, int endIdx)
        {
            var result = new List<(int resId, int count)>();
            int limit = Math.Min(endIdx, bytes.Length - 27);
            for (int i = Math.Max(0, startIdx); i <= limit; i++)
            {
                if (bytes[i] == 0x08 && bytes[i + 1] == 0x00 && bytes[i + 2] == 0x01 &&
                    bytes[i + 3] == 0x00 && bytes[i + 4] == 0x00 && bytes[i + 5] == 0x00 && bytes[i + 6] == 0x03 &&
                    bytes[i + 7] == 0x08 && bytes[i + 8] == 0x00 && bytes[i + 9] == 0x02)
                {
                    int cnt = ReadInt32BE(bytes, i + 10);
                    int searchEnd = Math.Min(endIdx - 7, i + 40);
                    for (int k = i + 14; k <= searchEnd; k++)
                    {
                        if (bytes[k] == 0x08 && bytes[k + 1] == 0x00 && bytes[k + 2] == 0xC8)
                        {
                            int resId = ReadInt32BE(bytes, k + 3);
                            if (cnt > 0 && cnt <= 20 && resId >= 0 && resId <= 4)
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

        private static bool TryExtractTrade(byte[] bytes, out int playerA, out int playerB,
            out List<(int resId, int count)> giveList, out List<(int resId, int count)> wantList)
        {
            playerA = -1; playerB = -1;
            giveList = new List<(int, int)>();
            wantList = new List<(int, int)>();

            for (int i = 0; i <= bytes.Length - 24; i++)
            {
                if (bytes[i] == 0x0C && bytes[i + 1] == 0x07 && bytes[i + 2] == 0xD1 &&
                    bytes[i + 3] == 0x08 && bytes[i + 4] == 0x00 && bytes[i + 5] == 0x01 &&
                    bytes[i + 10] == 0x08 && bytes[i + 11] == 0x00 && bytes[i + 12] == 0x02)
                {
                    playerA = ReadInt32BE(bytes, i + 6);
                    playerB = ReadInt32BE(bytes, i + 13);

                    int offerIdx = -1;
                    for (int j = i + 17; j <= bytes.Length - 3; j++)
                    {
                        if (bytes[j] == 0x0C && bytes[j + 1] == 0x00 && bytes[j + 2] == 0x03) { offerIdx = j + 3; break; }
                    }
                    if (offerIdx < 0) return false;

                    int giveIdx = -1, wantIdx = -1;
                    for (int j = offerIdx; j <= bytes.Length - 6; j++)
                    {
                        if (giveIdx < 0 && bytes[j] == 0x0C && bytes[j + 1] == 0x00 && bytes[j + 2] == 0x02 && bytes[j + 3] == 0x0F && bytes[j + 4] == 0x00 && bytes[j + 5] == 0x01)
                            giveIdx = j;
                        else if (giveIdx >= 0 && bytes[j] == 0x0C && bytes[j + 1] == 0x00 && bytes[j + 2] == 0x03 && bytes[j + 3] == 0x0F && bytes[j + 4] == 0x00 && bytes[j + 5] == 0x01)
                        { wantIdx = j; break; }
                    }

                    if (giveIdx >= 0 && wantIdx > giveIdx)
                    {
                        giveList = ExtractResourceEntries(bytes, giveIdx, wantIdx);
                        wantList = ExtractResourceEntries(bytes, wantIdx, bytes.Length);
                        return giveList.Count > 0 || wantList.Count > 0;
                    }
                }
            }
            return false;
        }

        private static bool TryExtractRobVictim(byte[] bytes, out int victimId)
        {
            victimId = -1;
            for (int i = 0; i <= bytes.Length - 18; i++)
            {
                if (bytes[i] == 0x0C && bytes[i + 1] == 0x03 && bytes[i + 2] == 0xF1 &&
                    bytes[i + 3] == 0x0F && bytes[i + 4] == 0x00 && bytes[i + 5] == 0x01 && bytes[i + 6] == 0x08)
                {
                    int cnt = ReadInt32BE(bytes, i + 7);
                    int afterList = i + 11 + cnt * 4;
                    if (cnt >= 0 && cnt <= 6 && afterList + 7 <= bytes.Length &&
                        bytes[afterList] == 0x08 && bytes[afterList + 1] == 0x00 && bytes[afterList + 2] == 0x02)
                    {
                        victimId = ReadInt32BE(bytes, afterList + 3);
                        return victimId >= 0 && victimId <= 5;
                    }
                }
            }
            return false;
        }

        private static int TryExtractDevCardType(byte[] bytes, byte structHi, byte structLo)
        {
            for (int i = 0; i <= bytes.Length - 16; i++)
            {
                if (bytes[i] == 0x0C && bytes[i + 1] == structHi && bytes[i + 2] == structLo)
                {
                    int limit = Math.Min(bytes.Length - 7, i + 25);
                    for (int j = i + 3; j <= limit; j++)
                    {
                        if (bytes[j] == 0x08 && bytes[j + 1] == 0x00 && bytes[j + 2] == 0x02) return ReadInt32BE(bytes, j + 3);
                    }
                }
            }
            return -1;
        }

        private static string DevCardTypeLabel(int devType) => devType switch
        {
            0 => "Ritter",
            1 => "Straßenbau",
            2 => "Erfindung",
            3 => "Monopol",
            4 => "Siegpunkt",
            _ => $"Entw({devType})"
        };

        private static int TryExtractMonopolyResource(byte[] bytes)
        {
            for (int i = 0; i <= bytes.Length - 10; i++)
            {
                if (bytes[i] == 0x0C && bytes[i + 1] == 0x03 && bytes[i + 2] == 0xF2 &&
                    bytes[i + 3] == 0x08 && bytes[i + 4] == 0x00 && bytes[i + 5] == 0x01)
                {
                    int resId = ReadInt32BE(bytes, i + 6);
                    if (resId >= 0 && resId <= 4) return resId;
                }
            }
            return -1;
        }

        private bool TryDecodeGameAction(string base64, out string summary, int ownerIndex = -1, string source = "IN")
        {
            summary = "";
            if (string.IsNullOrEmpty(base64)) return false;

            try
            {
                byte[] bytes = Convert.FromBase64String(base64);
                if (bytes.Length < 16) return false;

                int actionId = -1;
                if (bytes[0] == 0x0C && bytes[1] == 0x00 && bytes[2] == 0x01 && bytes[3] == 0x08 && bytes[4] == 0x00 && bytes[5] == 0x01)
                {
                    actionId = ReadInt32BE(bytes, 6);
                }

                // Fallback fuer Rejoin-Aktionen ohne JSON-actionOwnerId: PlayerId direkt aus Thrift-Feld 2 lesen
                if (ownerIndex < 0)
                {
                    int scanEnd = Math.Min(bytes.Length - 7, 25);
                    for (int i = 10; i <= scanEnd; i++)
                    {
                        if (bytes[i] == 0x08 && bytes[i + 1] == 0x00 && bytes[i + 2] == 0x02)
                        {
                            int pId = ReadInt32BE(bytes, i + 3);
                            if (pId >= 0 && pId <= 5) { ownerIndex = pId; break; }
                        }
                    }
                }

                string enumName = Enum.IsDefined(typeof(CatanGameActionId), actionId) ? ((CatanGameActionId)actionId).ToString() : $"Action_{actionId}";
                int stepNo = TryExtractStepNumber(bytes);

                if (source == "REJOIN")
                {
                    AppendActionDumpLine($"[REJOIN Sp={ownerIndex} Id={actionId}({enumName}) Step={stepNo}]");
                }
                else
                {
                    int tailStart = Math.Max(0, bytes.Length - 96);
                    string hexTail = BitConverter.ToString(bytes, tailStart, bytes.Length - tailStart);
                    AppendActionDumpLine($"[{source} Sp={ownerIndex} Id={actionId}({enumName}) Step={stepNo}] {hexTail}");
                }

                string dedupKey = stepNo >= 0 ? $"{actionId}:{ownerIndex}:{stepNo}" : $"{actionId}:{ownerIndex}:{base64}";

                if (actionId == (int)CatanGameActionId.Base_RollDice)
                {
                    for (int i = 0; i <= bytes.Length - 13; i++)
                    {
                        if (bytes[i] == 0x08 && bytes[i + 1] == 0x00 && bytes[i + 2] == 0x00 && bytes[i + 3] == 0x00 && bytes[i + 4] == 0x02)
                        {
                            int d1 = ReadInt32BE(bytes, i + 5);
                            int d2 = ReadInt32BE(bytes, i + 9);
                            if (d1 >= 1 && d1 <= 6 && d2 >= 1 && d2 <= 6)
                            {
                                int rollSum = d1 + d2;
                                summary = $"WÜRFEL: {d1} + {d2} = {rollSum}";
                                this.BeginInvoke((Action)(() =>
                                {
                                    if (!_processedActionKeys.Add(dedupKey)) return;
                                    _activePlayerIndex = ownerIndex;
                                    _activeTradeOffer = "";
                                    _lastDiceText = $"{d1}+{d2}={rollSum}";
                                    _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} Wurf {_lastDiceText}";
                                    DistributeDiceIncome(rollSum);
                                    UpdateProtocolPreview(force: false);
                                }));
                                return true;
                            }
                        }
                    }
                }

                this.BeginInvoke((Action)(() =>
                {
                    if (!_processedActionKeys.Add(dedupKey)) return;
                    ApplyDecodedGameActionOnUi(actionId, enumName, ownerIndex, source, bytes);
                }));

                summary = enumName;
                return true;
            }
            catch { return false; }
        }

        private void ApplyDecodedGameActionOnUi(int actionId, string enumName, int ownerIndex, string source, byte[] bytes)
        {
            if (ownerIndex >= 0) _activePlayerIndex = ownerIndex;
            var player = ownerIndex >= 0 ? GetOrCreatePlayer(ownerIndex) : null;

            switch (actionId)
            {
                case (int)CatanGameActionId.Base_StartPhase_BuildSettlement:
                case (int)CatanGameActionId.Base_BuildSettlement:
                    if (player != null && TryExtractVertexPosition(bytes, out var sh1, out var sh2, out var sh3) &&
                        CatanBoardControl.TryVertexToLandCorner(sh1, sh2, sh3, out int sx, out int sy, out int sCorner, out string sLabel))
                    {
                        string vKey = CatanBoardControl.MakeVertexKey(sh1, sh2, sh3);
                        if (!_boardView.Buildings.Any(b => b.VertexKey == vKey))
                        {
                            var b = new CatanBuilding { X = sx, Y = sy, CornerIndex = sCorner, PlayerId = ownerIndex, IsCity = false, VertexKey = vKey, ProtocolLabel = sLabel };
                            _boardView.Buildings.Add(b);
                            _buildingRecords.Add(new BuildingRecord { Visual = b, Hexes = new[] { sh1, sh2, sh3 } });
                            player.SettlementsCount++;

                            if (actionId == (int)CatanGameActionId.Base_StartPhase_BuildSettlement)
                            {
                                player.StartSettlementsPlaced++;
                                if (player.StartSettlementsPlaced == 2)
                                {
                                    foreach (var h in new[] { sh1, sh2, sh3 })
                                    {
                                        var tile = _boardView.Tiles.FirstOrDefault(t => t.X == h.x && t.Y == h.y);
                                        if (tile != null)
                                        {
                                            int rIdx = TerrainToResIndex(tile.TerrainType);
                                            if (rIdx >= 0) AddResource(player, rIdx, 1);
                                        }
                                    }
                                }
                            }
                            else
                            {
                                SpendResource(player, 0, 1);
                                SpendResource(player, 1, 1);
                                SpendResource(player, 2, 1);
                                SpendResource(player, 3, 1);
                            }

                            RecalculateLongestRoads();
                            _boardView.Invalidate();
                            _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} Siedlung {sLabel}";
                        }
                    }
                    break;

                case (int)CatanGameActionId.Base_BuildCity:
                    if (player != null && TryExtractVertexPosition(bytes, out var ch1, out var ch2, out var ch3))
                    {
                        string vKey = CatanBoardControl.MakeVertexKey(ch1, ch2, ch3);
                        var existing = _boardView.Buildings.FirstOrDefault(b => b.VertexKey == vKey);
                        if (existing != null && !existing.IsCity)
                        {
                            existing.IsCity = true;
                            player.SettlementsCount = Math.Max(0, player.SettlementsCount - 1);
                            player.CitiesCount++;
                            SpendResource(player, 3, 2);
                            SpendResource(player, 4, 3);
                            _boardView.Invalidate();
                            _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} Stadt {existing.ProtocolLabel}";
                        }
                    }
                    break;

                case (int)CatanGameActionId.Base_StartPhase_BuildRoad:
                case (int)CatanGameActionId.Base_BuildRoad:
                case (int)CatanGameActionId.Base_BuildFreeRoad:
                    if (player != null && TryExtractEdgePosition(bytes, out var ra, out var rb) &&
                        CatanBoardControl.TryEdgeToLandCorners(ra, rb, out int rx, out int ry, out int c1, out int c2, out string vk1, out string vk2, out string rLabel))
                    {
                        string eKey = CatanBoardControl.MakeEdgeKey(ra, rb);
                        if (!_boardView.Roads.Any(r => r.EdgeKey == eKey))
                        {
                            _boardView.Roads.Add(new CatanRoad
                            {
                                X1 = rx,
                                Y1 = ry,
                                CornerIndex1 = c1,
                                CornerIndex2 = c2,
                                PlayerId = ownerIndex,
                                EdgeKey = eKey,
                                VertexKey1 = vk1,
                                VertexKey2 = vk2,
                                ProtocolLabel = rLabel
                            });

                            if (actionId == (int)CatanGameActionId.Base_BuildRoad) { SpendResource(player, 0, 1); SpendResource(player, 1, 1); }

                            RecalculateLongestRoads();
                            _boardView.Invalidate();
                            _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} Straße {rLabel}";
                        }
                    }
                    break;

                case (int)CatanGameActionId.Base_Robber_Move:
                    if (TryExtractRobberMove(bytes, out int robX, out int robY))
                    {
                        _boardView?.MoveRobberTo(robX, robY);
                        string coord = CatanBoardControl.TryMapAxialToRowCol(robX, robY, out int r, out int c) ? $"T({r}-{c})" : $"({robX},{robY})";
                        _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} Räuber auf {coord}";
                    }
                    break;

                case (int)CatanGameActionId.Base_Robber_HandOverResourcesToRobber:
                    if (player != null)
                    {
                        var discarded = ExtractResourceEntries(bytes, 0, bytes.Length);
                        foreach (var (resId, cnt) in discarded) SpendResource(player, resId, cnt);
                        _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} warf {discarded.Sum(x => x.count)} ab";
                    }
                    break;

                case (int)CatanGameActionId.Base_SelectPlayerToRob:
                    if (player != null && TryExtractRobVictim(bytes, out int victimId))
                    {
                        var victim = GetOrCreatePlayer(victimId);
                        if (victim.TotalCards > 0)
                        {
                            int nonZeroCount = 0, singleRes = -1, knownSum = 0;
                            for (int i = 0; i < 5; i++)
                            {
                                knownSum += victim.Res[i];
                                if (victim.Res[i] > 0) { nonZeroCount++; singleRes = i; }
                            }

                            if (!victim.HandUncertain && knownSum == victim.TotalCards && nonZeroCount == 1 && singleRes >= 0)
                            {
                                SpendResource(victim, singleRes, 1);
                                AddResource(player, singleRes, 1);
                            }
                            else
                            {
                                victim.TotalCards = Math.Max(0, victim.TotalCards - 1);
                                victim.HandUncertain = true;
                                player.TotalCards++;
                                player.UnknownGained++;
                                player.HandUncertain = true;
                            }
                        }
                        _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} beklaut {GetShortPlayerLabel(victimId)}";
                    }
                    break;

                case (int)CatanGameActionId.Base_BuyDevelopmentCard:
                    if (player != null)
                    {
                        SpendResource(player, 2, 1); SpendResource(player, 3, 1); SpendResource(player, 4, 1);
                        player.DevCardsInHand++;
                        if (source == "OUT" || ownerIndex == _myPlayerIndex)
                        {
                            int dType = TryExtractDevCardType(bytes, 0x03, 0xEE);
                            if (dType >= 0) player.OwnDevCards.Add(DevCardTypeLabel(dType));
                        }
                        _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} kauft Entw.-Karte";
                    }
                    break;

                case (int)CatanGameActionId.Base_PlayDevelopmentCard:
                    if (player != null)
                    {
                        player.DevCardsInHand = Math.Max(0, player.DevCardsInHand - 1);
                        int dType = TryExtractDevCardType(bytes, 0x00, 0x64);
                        string label = dType >= 0 ? DevCardTypeLabel(dType) : "Entw.-Karte";

                        if (ownerIndex == _myPlayerIndex && dType >= 0) player.OwnDevCards.Remove(label);

                        if (dType == 0)
                        {
                            player.KnightsPlayed++;
                            if (player.KnightsPlayed >= 3 && player.KnightsPlayed > _largestArmyBest)
                            {
                                _largestArmyHolder = player.Index;
                                _largestArmyBest = player.KnightsPlayed;
                            }
                        }
                        _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} spielt {label}";
                    }
                    break;

                case (int)CatanGameActionId.Base_DevCard_Inventor_SelectResources:
                    if (player != null)
                    {
                        var invList = ExtractResourceEntries(bytes, 0, bytes.Length);
                        foreach (var (rId, cnt) in invList) AddResource(player, rId, cnt);
                        _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} Erfindung (+{invList.Sum(x => x.count)})";
                    }
                    break;

                case (int)CatanGameActionId.Base_DevCard_Monopoly_SelectResourceType:
                    if (player != null)
                    {
                        int monoRes = TryExtractMonopolyResource(bytes);
                        if (monoRes >= 0)
                        {
                            int gained = 0;
                            foreach (var other in _players.Values.Where(o => o.Index != player.Index))
                            {
                                int amt = other.Res[monoRes];
                                if (amt > 0) { SpendResource(other, monoRes, amt); gained += amt; }
                            }
                            if (gained > 0) AddResource(player, monoRes, gained);
                            _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} Monopol auf {ResNames[monoRes]} (+{gained})";
                        }
                    }
                    break;

                case (int)CatanGameActionId.Trade_FinishTrade:
                case (int)CatanGameActionId.Trade_Bank:
                    if (TryExtractTrade(bytes, out int pA, out int pB, out var giveList, out var wantList))
                    {
                        var trackA = GetOrCreatePlayer(pA);
                        foreach (var (rId, cnt) in giveList) SpendResource(trackA, rId, cnt);
                        foreach (var (rId, cnt) in wantList) AddResource(trackA, rId, cnt);

                        if (pB >= 0)
                        {
                            var trackB = GetOrCreatePlayer(pB);
                            foreach (var (rId, cnt) in wantList) SpendResource(trackB, rId, cnt);
                            foreach (var (rId, cnt) in giveList) AddResource(trackB, rId, cnt);
                            _lastActionHint = $"Handel {GetShortPlayerLabel(pA)} <-> {GetShortPlayerLabel(pB)}";
                        }
                        else
                        {
                            _lastActionHint = $"{GetShortPlayerLabel(pA)} Banktausch";
                        }
                        _activeTradeOffer = "";
                    }
                    break;

                case (int)CatanGameActionId.Trade_CancelTrade:
                    _activeTradeOffer = "";
                    _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} Handel abgebrochen";
                    break;

                case (int)CatanGameActionId.Base_EndTurn:
                    _activeTradeOffer = "";
                    if (_players.Count > 0 && ownerIndex >= 0) _activePlayerIndex = (ownerIndex + 1) % _players.Count;
                    _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} Zugende";
                    break;

                default:
                    _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} {enumName}";
                    break;
            }

            UpdateProtocolPreview(force: false);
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
            Trade_FinishTrade = 500,
            Trade_CancelTrade,
            Trade_Bank,
            Trade_FinishTradeSixPlayer,
            Trade_BankSixPlayerExtraordinaryRound
        }
    }
}
// --- ENDE Form1.Thrift.cs ---