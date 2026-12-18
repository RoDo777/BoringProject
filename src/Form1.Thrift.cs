//=========================================================== 18:12 19:44 =
// Hinweis: Laut Screenshot liegt Form1.Thrift.cs aktuell DOPPELT in der Datei (Zeile 487 und 1297).
// Daher in Form1.Thrift.cs unbedingt: 1-Klick-Copy -> in VS Strg+A -> Entf -> Strg+V -> Strg+Shift+B.

using System.Diagnostics;

namespace CoreWebView2
{
    public partial class Form1
    {
        private enum CatanGameActionId
        {
            Base_AcceptTurn = 1,
            Base_EndTurn = 2,
            Base_RollDice = 3,
            Base_Robber_HandOverResourcesToRobber = 5,
            Base_Robber_Move = 6,
            Base_RobPlayer = 7,
            Base_BuildSettlement = 10,
            Base_BuildRoad = 11,
            Base_BuildCity = 12,
            Base_BuyDevelopmentCard = 13,
            Base_EndTurn_Server = 14,
            Base_DevCard_Monopoly_SelectResourceType = 20,
            Base_DevCard_YearOfPlenty_SelectResources = 21,
            Base_StartPhase_BuildSettlement = 23,
            Base_StartPhase_BuildRoad = 24,
            Base_PlayDevelopmentCard = 25,
            Base_SelectPlayerToRob = 35,
            Trade_FinishTrade = 500,
            Trade_CancelTrade = 501,
            Trade_Bank = 502,
            Trade_CreateOffer = 503
        }

        private bool TryDecodeGameAction(string base64State, int actionOwnerFallback, out string summary, string source = "IN")
        {
            summary = "";
            if (string.IsNullOrWhiteSpace(base64State)) return false;
            try
            {
                byte[] bytes = Convert.FromBase64String(base64State);
                if (bytes.Length < 10) return false;

                if (!TryExtractActionHeader(bytes, out int actionId, out int ownerIndex, out int uniqueId))
                    return false;

                if (ownerIndex < 0) ownerIndex = actionOwnerFallback;
                if (ownerIndex < 0) return false;

                string dedupKey = $"{actionId}:{ownerIndex}:{uniqueId}";
                if (!_processedActionKeys.Add(dedupKey)) return false;

                if (source == "OUT" && _myPlayerIndex >= 0 && ownerIndex != _myPlayerIndex)
                {
                    var botPlayer = GetOrCreatePlayer(ownerIndex);
                    if (!botPlayer.IsBot) botPlayer.IsBot = true;
                }

                string actName = Enum.IsDefined(typeof(CatanGameActionId), actionId) ? ((CatanGameActionId)actionId).ToString() : $"#{actionId}";
                int maxTail = (actionId == 500 || actionId == 502 || actionId == 5) ? 300 : 96;
                int tailLen = Math.Min(maxTail, bytes.Length);
                string hexTail = BitConverter.ToString(bytes, bytes.Length - tailLen, tailLen);
                summary = $"[{source} Sp={ownerIndex} Id={actionId}({actName}) Step={uniqueId}]";
                AppendActionDumpLine($"{summary} {hexTail}");

                ApplyDecodedGameActionOnUi(actionId, ownerIndex, bytes, source);
                return true;
            }
            catch { return false; }
        }

        private void ApplyDecodedGameActionOnUi(int actionId, int ownerIndex, byte[] bytes, string source)
        {
            void Apply()
            {
                _activePlayerIndex = ownerIndex;
                var player = GetOrCreatePlayer(ownerIndex);
                if (ownerIndex == _myPlayerIndex && player.IsBot) player.IsBot = false;

                switch (actionId)
                {
                    case (int)CatanGameActionId.Base_RollDice:
                        {
                            if (TryExtractDice(bytes, out int d1, out int d2))
                            {
                                int sum = d1 + d2;
                                _lastDiceText = $"{d1}+{d2}={sum}";
                                DistributeDiceIncome(sum);
                                _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} würfelt {sum}";
                                if (ownerIndex == _myPlayerIndex && source != "REJOIN") StopMyTurnTimer();
                            }
                            break;
                        }

                    case (int)CatanGameActionId.Base_StartPhase_BuildSettlement:
                        {
                            if (TryExtractCornerHexes(bytes, out var h1, out var h2, out var h3))
                            {
                                if (CatanBoardControl.TryVertexToLandCorner(h1, h2, h3, out int lx, out int ly, out int cIdx, out string label))
                                {
                                    string vKey = CatanBoardControl.MakeVertexKey(h1, h2, h3);
                                    if (!_buildingRecords.ContainsKey(vKey))
                                    {
                                        _buildingRecords[vKey] = new BuildingRecord
                                        {
                                            PlayerId = ownerIndex,
                                            IsCity = false,
                                            Hexes = new[] { h1, h2, h3 },
                                            VertexKey = vKey,
                                            Label = label
                                        };
                                        _boardView.Buildings.Add(new CatanBuilding
                                        {
                                            X = lx,
                                            Y = ly,
                                            CornerIndex = cIdx,
                                            PlayerId = ownerIndex,
                                            IsCity = false,
                                            VertexKey = vKey,
                                            ProtocolLabel = label
                                        });
                                        player.SettlementsCount++;
                                        player.StartSettlementsPlaced++;
                                        if (player.StartSettlementsPlaced == 2) GrantStartResources(ownerIndex, new[] { h1, h2, h3 });
                                        _boardView.Invalidate();
                                        _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} Start-Siedlung {label}";
                                    }
                                }
                            }
                            break;
                        }

                    case (int)CatanGameActionId.Base_BuildSettlement:
                        {
                            if (TryExtractCornerHexes(bytes, out var h1, out var h2, out var h3))
                            {
                                if (CatanBoardControl.TryVertexToLandCorner(h1, h2, h3, out int lx, out int ly, out int cIdx, out string label))
                                {
                                    string vKey = CatanBoardControl.MakeVertexKey(h1, h2, h3);
                                    if (!_buildingRecords.ContainsKey(vKey))
                                    {
                                        _buildingRecords[vKey] = new BuildingRecord
                                        {
                                            PlayerId = ownerIndex,
                                            IsCity = false,
                                            Hexes = new[] { h1, h2, h3 },
                                            VertexKey = vKey,
                                            Label = label
                                        };
                                        _boardView.Buildings.Add(new CatanBuilding
                                        {
                                            X = lx,
                                            Y = ly,
                                            CornerIndex = cIdx,
                                            PlayerId = ownerIndex,
                                            IsCity = false,
                                            VertexKey = vKey,
                                            ProtocolLabel = label
                                        });
                                        player.SettlementsCount++;
                                        ConsumeKnownResources(player, (0, 1), (1, 1), (2, 1), (3, 1));
                                        RecalculateLongestRoads();
                                        _boardView.Invalidate();
                                        _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} Siedlung {label}";
                                    }
                                }
                            }
                            break;
                        }

                    case (int)CatanGameActionId.Base_BuildCity:
                        {
                            ConsumeKnownResources(player, (3, 2), (4, 3));
                            if (TryExtractCornerHexes(bytes, out var h1, out var h2, out var h3))
                            {
                                string vKey = CatanBoardControl.MakeVertexKey(h1, h2, h3);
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
                        }

                    case (int)CatanGameActionId.Base_StartPhase_BuildRoad:
                        {
                            if (TryExtractEdgeHexes(bytes, out var a, out var b))
                            {
                                if (CatanBoardControl.TryEdgeToLandCorners(a, b, out int lx, out int ly, out int c1, out int c2, out string vk1, out string vk2, out string label))
                                {
                                    string eKey = CatanBoardControl.MakeEdgeKey(a, b);
                                    if (!_boardView.Roads.Any(r => r.EdgeKey == eKey))
                                    {
                                        _boardView.Roads.Add(new CatanRoad
                                        {
                                            X1 = lx,
                                            Y1 = ly,
                                            CornerIndex1 = c1,
                                            CornerIndex2 = c2,
                                            PlayerId = ownerIndex,
                                            EdgeKey = eKey,
                                            VertexKey1 = vk1,
                                            VertexKey2 = vk2,
                                            ProtocolLabel = label
                                        });
                                        RecalculateLongestRoads();
                                        _boardView.Invalidate();
                                        _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} Start-Straße {label}";
                                    }
                                }
                            }
                            if (source != "REJOIN" && _myPlayerIndex >= 0 && _players.Count >= 3)
                            {
                                if (ownerIndex == _myPlayerIndex)
                                {
                                    StopMyTurnTimer();
                                }
                                else
                                {
                                    int n = _players.Count;
                                    int s1Total = _players.Values.Count(p => p.StartSettlementsPlaced >= 1);
                                    int s2Total = _players.Values.Count(p => p.StartSettlementsPlaced >= 2);
                                    int nextOwner = -1;
                                    if (s1Total < n)
                                        nextOwner = (ownerIndex + 1) % n;
                                    else if (s1Total == n && s2Total == 0)
                                        nextOwner = ownerIndex;
                                    else if (s2Total < n)
                                        nextOwner = (ownerIndex - 1 + n) % n;
                                    else if (s2Total == n && _startPlayerIndex >= 0)
                                        nextOwner = _startPlayerIndex;

                                    if (nextOwner == _myPlayerIndex) StartMyTurnTimer(80);
                                }
                            }
                            break;
                        }

                    case (int)CatanGameActionId.Base_BuildRoad:
                        {
                            if (TryExtractEdgeHexes(bytes, out var a, out var b))
                            {
                                if (CatanBoardControl.TryEdgeToLandCorners(a, b, out int lx, out int ly, out int c1, out int c2, out string vk1, out string vk2, out string label))
                                {
                                    string eKey = CatanBoardControl.MakeEdgeKey(a, b);
                                    if (!_boardView.Roads.Any(r => r.EdgeKey == eKey))
                                    {
                                        _boardView.Roads.Add(new CatanRoad
                                        {
                                            X1 = lx,
                                            Y1 = ly,
                                            CornerIndex1 = c1,
                                            CornerIndex2 = c2,
                                            PlayerId = ownerIndex,
                                            EdgeKey = eKey,
                                            VertexKey1 = vk1,
                                            VertexKey2 = vk2,
                                            ProtocolLabel = label
                                        });
                                        ConsumeKnownResources(player, (0, 1), (1, 1));
                                        RecalculateLongestRoads();
                                        _boardView.Invalidate();
                                        _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} Straße {label}";
                                    }
                                }
                            }
                            break;
                        }

                    case (int)CatanGameActionId.Base_Robber_Move:
                        {
                            if (TryExtractRobberMove(bytes, out int rx, out int ry))
                            {
                                _boardView.MoveRobberTo(rx, ry);
                                string coord = CatanBoardControl.TryMapAxialToRowCol(rx, ry, out int rr, out int rc) ? $"T({rr}-{rc})" : $"({rx},{ry})";
                                _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} Räuber -> {coord}";
                            }
                            break;
                        }

                    case (int)CatanGameActionId.Base_Robber_HandOverResourcesToRobber:
                        {
                            var dropped = ExtractResourceEntries(bytes, 0, bytes.Length);
                            if (dropped.Count > 0)
                            {
                                foreach (var kv in dropped) ConsumeKnownResources(player, (kv.Key, kv.Value));
                                _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} wirft {dropped.Sum(x => x.Value)} ab";
                            }
                            break;
                        }

                    case (int)CatanGameActionId.Base_SelectPlayerToRob:
                    case (int)CatanGameActionId.Base_RobPlayer:
                        {
                            if (TryExtractRobVictim(bytes, out int victimId) && victimId >= 0 && victimId != ownerIndex)
                            {
                                var victim = GetOrCreatePlayer(victimId);
                                int[] knownTypes = Enumerable.Range(0, 5).Where(i => victim.Res[i] > 0).ToArray();
                                if (knownTypes.Length == 1 && !victim.HandUncertain && victim.TotalCards == victim.Res[knownTypes[0]])
                                {
                                    int rType = knownTypes[0];
                                    victim.Res[rType]--;
                                    victim.TotalCards = Math.Max(0, victim.TotalCards - 1);
                                    player.Res[rType]++;
                                    player.TotalCards++;
                                }
                                else
                                {
                                    victim.TotalCards = Math.Max(0, victim.TotalCards - 1);
                                    victim.HandUncertain = true;
                                    if (victim.TotalCards == 0)
                                    {
                                        Array.Clear(victim.Res, 0, victim.Res.Length);
                                        victim.UnknownGained = 0;
                                        victim.HandUncertain = false;
                                    }
                                    player.TotalCards++;
                                    player.UnknownGained++;
                                    player.HandUncertain = true;
                                }
                                _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} beklaut {GetShortPlayerLabel(victimId)}";
                            }
                            break;
                        }

                    case (int)CatanGameActionId.Base_BuyDevelopmentCard:
                        {
                            player.DevCardsInHand++;
                            ConsumeKnownResources(player, (2, 1), (3, 1), (4, 1));
                            if (ownerIndex == _myPlayerIndex && TryExtractDevCardType(bytes, out string cardName))
                            {
                                player.OwnDevCards.Add(cardName);
                            }
                            _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} kauft Entw.-Karte";
                            break;
                        }

                    case (int)CatanGameActionId.Base_PlayDevelopmentCard:
                        {
                            player.DevCardsInHand = Math.Max(0, player.DevCardsInHand - 1);
                            if (TryExtractDevCardType(bytes, out string cardName))
                            {
                                if (ownerIndex == _myPlayerIndex) player.OwnDevCards.Remove(cardName);
                                if (cardName == "Ritter")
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
                        }

                    case (int)CatanGameActionId.Base_DevCard_Monopoly_SelectResourceType:
                        {
                            if (TryExtractMonopolyResource(bytes, out int resIdx))
                            {
                                int gained = 0;
                                foreach (var other in _players.Values.Where(p => p.Index != ownerIndex))
                                {
                                    int amt = other.Res[resIdx];
                                    if (amt > 0)
                                    {
                                        other.Res[resIdx] = 0;
                                        other.TotalCards = Math.Max(0, other.TotalCards - amt);
                                        gained += amt;
                                    }
                                }
                                player.Res[resIdx] += gained;
                                player.TotalCards += gained;
                                _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} Monopol (+{gained})";
                            }
                            break;
                        }

                    case (int)CatanGameActionId.Base_DevCard_YearOfPlenty_SelectResources:
                        {
                            var entries = ExtractResourceEntries(bytes, 0, bytes.Length);
                            foreach (var kv in entries)
                            {
                                player.Res[kv.Key] += kv.Value;
                                player.TotalCards += kv.Value;
                            }
                            _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} Erfindung";
                            break;
                        }

                    case (int)CatanGameActionId.Trade_Bank:
                        {
                            if (TryExtractTrade(bytes, out _, out var give, out var get))
                            {
                                foreach (var kv in give) ConsumeKnownResources(player, (kv.Key, kv.Value));
                                foreach (var kv in get) { player.Res[kv.Key] += kv.Value; player.TotalCards += kv.Value; }
                                _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} Bankhandel";
                            }
                            break;
                        }

                    case (int)CatanGameActionId.Trade_FinishTrade:
                        {
                            if (TryExtractTrade(bytes, out int partnerId, out var give, out var get) && partnerId >= 0)
                            {
                                var partner = GetOrCreatePlayer(partnerId);
                                foreach (var kv in give)
                                {
                                    ConsumeKnownResources(player, (kv.Key, kv.Value));
                                    partner.Res[kv.Key] += kv.Value;
                                    partner.TotalCards += kv.Value;
                                }
                                foreach (var kv in get)
                                {
                                    ConsumeKnownResources(partner, (kv.Key, kv.Value));
                                    player.Res[kv.Key] += kv.Value;
                                    player.TotalCards += kv.Value;
                                }
                                _activeTradeOffer = "";
                                _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} handelt mit {GetShortPlayerLabel(partnerId)}";
                            }
                            break;
                        }

                    case (int)CatanGameActionId.Trade_CreateOffer:
                        _activeTradeOffer = $"{GetShortPlayerLabel(ownerIndex)} bietet Tausch";
                        break;

                    case (int)CatanGameActionId.Trade_CancelTrade:
                        _activeTradeOffer = "";
                        break;

                    case (int)CatanGameActionId.Base_EndTurn:
                    case (int)CatanGameActionId.Base_EndTurn_Server:
                        _lastActionHint = $"{GetShortPlayerLabel(ownerIndex)} beendet Zug";
                        if (source != "REJOIN" && _myPlayerIndex >= 0 && _players.Count >= 3)
                        {
                            if (ownerIndex == _myPlayerIndex) StopMyTurnTimer();
                            else if (((ownerIndex + 1) % _players.Count) == _myPlayerIndex) StartMyTurnTimer(80);
                        }
                        break;
                }

                UpdateProtocolPreview(force: true);
            }

            if (this.InvokeRequired) this.BeginInvoke((Action)Apply);
            else Apply();
        }

        private static void ConsumeKnownResources(PlayerTrack p, params (int resIdx, int count)[] cost)
        {
            foreach (var (resIdx, count) in cost)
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
            if (p.TotalCards == 0)
            {
                Array.Clear(p.Res, 0, p.Res.Length);
                p.UnknownGained = 0;
                p.HandUncertain = false;
            }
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

        private static bool TryExtractActionHeader(byte[] bytes, out int actionId, out int ownerIndex, out int uniqueId)
        {
            actionId = -1; ownerIndex = -1; uniqueId = -1;

            for (int i = 0; i <= bytes.Length - 14; i++)
            {
                if (bytes[i] == 0x08 && bytes[i + 1] == 0x00 && bytes[i + 2] == 0x14 &&
                    bytes[i + 7] == 0x08 && bytes[i + 8] == 0x00 && bytes[i + 9] == 0x17)
                {
                    ownerIndex = (bytes[i + 3] << 24) | (bytes[i + 4] << 16) | (bytes[i + 5] << 8) | bytes[i + 6];
                    uniqueId = (bytes[i + 10] << 24) | (bytes[i + 11] << 16) | (bytes[i + 12] << 8) | bytes[i + 13];
                    break;
                }
            }

            if (bytes.Length >= 10 && bytes[0] == 0x0C && bytes[1] == 0x00 && bytes[2] == 0x01 && bytes[3] == 0x08 && bytes[4] == 0x00 && bytes[5] == 0x01)
            {
                actionId = (bytes[6] << 24) | (bytes[7] << 16) | (bytes[8] << 8) | bytes[9];
                if (ownerIndex < 0 && bytes.Length >= 17 && bytes[11] == 0x08 && bytes[12] == 0x00 && bytes[13] == 0x02)
                {
                    ownerIndex = (bytes[14] << 24) | (bytes[15] << 16) | (bytes[16] << 8) | bytes[17];
                }
                return actionId > 0;
            }

            for (int i = 0; i <= bytes.Length - 10; i++)
            {
                if (bytes[i] == 0x08 && bytes[i + 1] == 0x00 && bytes[i + 2] == 0x07 && bytes[i + 3] == 0x00 && bytes[i + 4] == 0x00 && bytes[i + 5] == 0x00)
                {
                    byte b = bytes[i + 6];
                    if (b == 100 || b == 101 || b == 102 || b == 103)
                    {
                        actionId = b switch { 100 => 23, 101 => 10, 102 => 6, 103 => 24, _ => -1 };
                        return actionId > 0;
                    }
                }
            }

            for (int i = 0; i <= Math.Min(bytes.Length - 7, 150); i++)
            {
                if (bytes[i] == 0x0C && bytes[i + 1] == 0x0B && bytes[i + 2] == 0xC2 &&
                    bytes[i + 3] == 0x0F && bytes[i + 4] == 0x00 && bytes[i + 5] == 0x01 && bytes[i + 6] == 0x0C)
                {
                    actionId = 11;
                    return true;
                }
                if (bytes[i] == 0x08 && bytes[i + 1] == 0x00 && bytes[i + 2] == 0x03 &&
                    bytes[i + 3] == 0x00 && bytes[i + 4] == 0x00 && bytes[i + 5] == 0x00 && bytes[i + 6] == 0x00 &&
                    bytes[i + 7] == 0x08 && bytes[i + 8] == 0x00 && bytes[i + 9] == 0xC8)
                {
                    int has0F0032 = Array.IndexOf(bytes, (byte)0x32) >= 0 && FindSequence(bytes, new byte[] { 0x0F, 0x00, 0x32 }) >= 0 ? 1 : 0;
                    actionId = has0F0032 == 1 ? 502 : 13;
                    return true;
                }
            }

            return false;
        }

        private static int FindSequence(byte[] haystack, byte[] needle)
        {
            for (int i = 0; i <= haystack.Length - needle.Length; i++)
            {
                bool ok = true;
                for (int j = 0; j < needle.Length; j++)
                {
                    if (haystack[i + j] != needle[j]) { ok = false; break; }
                }
                if (ok) return i;
            }
            return -1;
        }

        private static bool TryExtractDice(byte[] bytes, out int d1, out int d2)
        {
            d1 = 0; d2 = 0;
            for (int i = 0; i <= bytes.Length - 13; i++)
            {
                if (bytes[i] == 0x08 && bytes[i + 1] == 0x00 && bytes[i + 2] == 0x00 && bytes[i + 3] == 0x00 && bytes[i + 4] == 0x02)
                {
                    int a = (bytes[i + 5] << 24) | (bytes[i + 6] << 16) | (bytes[i + 7] << 8) | bytes[i + 8];
                    int b = (bytes[i + 9] << 24) | (bytes[i + 10] << 16) | (bytes[i + 11] << 8) | bytes[i + 12];
                    if (a >= 1 && a <= 6 && b >= 1 && b <= 6) { d1 = a; d2 = b; return true; }
                }
            }
            return false;
        }

        private static bool TryExtractCornerHexes(byte[] bytes, out (int x, int y) h1, out (int x, int y) h2, out (int x, int y) h3)
        {
            h1 = h2 = h3 = (0, 0);
            for (int i = 0; i <= bytes.Length - 65; i++)
            {
                if (bytes[i] == 0x0C && bytes[i + 1] == 0x00 && bytes[i + 2] == 0x02 &&
                    bytes[i + 3] == 0x08 && bytes[i + 4] == 0x00 && bytes[i + 5] == 0x01 &&
                    bytes[i + 6] == 0x00 && bytes[i + 7] == 0x00 && bytes[i + 8] == 0x00 && bytes[i + 9] == 0x02 &&
                    bytes[i + 10] == 0x0C && bytes[i + 11] == 0x00 && bytes[i + 12] == 0x04)
                {
                    if (TryReadCoord(bytes, i + 13, out h1.x, out h1.y, out int next1) &&
                        TryReadCoord(bytes, next1 + 3, out h2.x, out h2.y, out int next2) &&
                        TryReadCoord(bytes, next2 + 3, out h3.x, out h3.y, out _))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool TryExtractEdgeHexes(byte[] bytes, out (int x, int y) a, out (int x, int y) b)
        {
            a = b = (0, 0);
            for (int i = 0; i <= bytes.Length - 46; i++)
            {
                if (bytes[i] == 0x0C && bytes[i + 1] == 0x00 && bytes[i + 2] == 0x02 &&
                    bytes[i + 3] == 0x08 && bytes[i + 4] == 0x00 && bytes[i + 5] == 0x01 &&
                    bytes[i + 6] == 0x00 && bytes[i + 7] == 0x00 && bytes[i + 8] == 0x00 && bytes[i + 9] == 0x01 &&
                    bytes[i + 10] == 0x0C && bytes[i + 11] == 0x00 && bytes[i + 12] == 0x03)
                {
                    if (TryReadCoord(bytes, i + 13, out a.x, out a.y, out int next1) &&
                        TryReadCoord(bytes, next1 + 3, out b.x, out b.y, out _))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool TryExtractRobberMove(byte[] bytes, out int targetX, out int targetY)
        {
            targetX = 0;
            targetY = 0;

            for (int i = bytes.Length - 30; i >= 0; i--)
            {
                if (bytes[i] == 0x0C && bytes[i + 1] == 0x00 && (bytes[i + 2] == 0x02 || bytes[i + 2] == 0x03) &&
                    bytes[i + 3] == 0x08 && bytes[i + 4] == 0x00 && bytes[i + 5] == 0x01 &&
                    bytes[i + 6] == 0x00 && bytes[i + 7] == 0x00 && bytes[i + 8] == 0x00 && bytes[i + 9] == 0x00 &&
                    bytes[i + 10] == 0x0C && bytes[i + 11] == 0x00 && bytes[i + 12] == 0x02 &&
                    bytes[i + 13] == 0x08 && bytes[i + 14] == 0x00 && bytes[i + 15] == 0x01 &&
                    bytes[i + 20] == 0x08 && bytes[i + 21] == 0x00 && bytes[i + 22] == 0x02)
                {
                    int x = (bytes[i + 16] << 24) | (bytes[i + 17] << 16) | (bytes[i + 18] << 8) | bytes[i + 19];
                    int y = (bytes[i + 23] << 24) | (bytes[i + 24] << 16) | (bytes[i + 25] << 8) | bytes[i + 26];
                    if (Math.Abs(x) <= 3 && Math.Abs(y) <= 3)
                    {
                        targetX = x;
                        targetY = y;
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool TryReadCoord(byte[] bytes, int pos, out int x, out int y, out int nextPos)
        {
            x = 0; y = 0; nextPos = pos;
            if (pos + 17 >= bytes.Length) return false;
            if (bytes[pos] == 0x08 && bytes[pos + 1] == 0x00 && bytes[pos + 2] == 0x01 &&
                bytes[pos + 7] == 0x08 && bytes[pos + 8] == 0x00 && bytes[pos + 9] == 0x02)
            {
                x = (bytes[pos + 3] << 24) | (bytes[pos + 4] << 16) | (bytes[pos + 5] << 8) | bytes[pos + 6];
                y = (bytes[pos + 10] << 24) | (bytes[pos + 11] << 16) | (bytes[pos + 12] << 8) | bytes[pos + 13];
                nextPos = pos + 15;
                return Math.Abs(x) <= 4 && Math.Abs(y) <= 4;
            }
            return false;
        }

        private static bool TryExtractRobVictim(byte[] bytes, out int victimId)
        {
            victimId = -1;
            for (int i = 0; i <= bytes.Length - 10; i++)
            {
                if (bytes[i] == 0x0C && bytes[i + 1] == 0x03 && bytes[i + 2] == 0xF1)
                {
                    for (int k = i + 3; k <= Math.Min(bytes.Length - 7, i + 40); k++)
                    {
                        if (bytes[k] == 0x08 && bytes[k + 1] == 0x00 && bytes[k + 2] == 0x02)
                        {
                            victimId = (bytes[k + 3] << 24) | (bytes[k + 4] << 16) | (bytes[k + 5] << 8) | bytes[k + 6];
                            return victimId >= 0 && victimId <= 5;
                        }
                    }
                }
            }
            return false;
        }

        private static bool TryExtractDevCardType(byte[] bytes, out string cardName)
        {
            cardName = "";
            for (int i = 0; i <= bytes.Length - 10; i++)
            {
                if (bytes[i] == 0x08 && bytes[i + 1] == 0x00 && bytes[i + 2] == 0x03 &&
                    bytes[i + 7] == 0x08 && bytes[i + 8] == 0x00 && bytes[i + 9] == 0x04)
                {
                    int devId = (bytes[i + 10] << 24) | (bytes[i + 11] << 16) | (bytes[i + 12] << 8) | bytes[i + 13];
                    cardName = devId switch
                    {
                        0 => "Ritter",
                        1 => "Siegpunkt",
                        2 => "Straßenbau",
                        3 => "Erfindung",
                        4 => "Monopol",
                        _ => $"Dev#{devId}"
                    };
                    return devId >= 0 && devId <= 4;
                }
            }
            return false;
        }

        private static bool TryExtractMonopolyResource(byte[] bytes, out int resIdx)
        {
            resIdx = -1;
            for (int i = 0; i <= bytes.Length - 10; i++)
            {
                if (bytes[i] == 0x0C && bytes[i + 1] == 0x03 && (bytes[i + 2] == 0xF2 || bytes[i + 2] == 0xF5))
                {
                    for (int k = i + 3; k <= Math.Min(bytes.Length - 7, i + 25); k++)
                    {
                        if (bytes[k] == 0x08 && bytes[k + 1] == 0x00 && bytes[k + 2] == 0x01)
                        {
                            resIdx = (bytes[k + 3] << 24) | (bytes[k + 4] << 16) | (bytes[k + 5] << 8) | bytes[k + 6];
                            return resIdx >= 0 && resIdx <= 4;
                        }
                    }
                }
            }
            return false;
        }

        private static bool TryExtractTrade(byte[] bytes, out int partnerId, out Dictionary<int, int> giveList, out Dictionary<int, int> getList)
        {
            partnerId = -1;
            giveList = new();
            getList = new();

            int start = -1;
            for (int i = 0; i <= bytes.Length - 20; i++)
            {
                if (bytes[i] == 0x0C && bytes[i + 1] == 0x07 && (bytes[i + 2] == 0xD1 || bytes[i + 2] == 0xD0))
                {
                    start = i + 3;
                    break;
                }
            }

            if (start >= 0 && start + 14 < bytes.Length && bytes[start + 7] == 0x08 && bytes[start + 8] == 0x00 && bytes[start + 9] == 0x02)
            {
                partnerId = (bytes[start + 10] << 24) | (bytes[start + 11] << 16) | (bytes[start + 12] << 8) | (bytes[start + 13]);
            }
            int scanStart = start >= 0 ? start : 10;

            int f3 = -1;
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
            }

            if (f2 < 0 || f3 < 0) return false;
            giveList = ExtractResourceEntries(bytes, f2, f3);
            getList = ExtractResourceEntries(bytes, f3, bytes.Length);
            return giveList.Count > 0 || getList.Count > 0;
        }

        private static Dictionary<int, int> ExtractResourceEntries(byte[] bytes, int from, int to)
        {
            var dict = new Dictionary<int, int>();
            int limit = Math.Min(to, bytes.Length) - 10;
            for (int i = Math.Max(0, from); i <= limit; i++)
            {
                if (bytes[i] == 0x08 && bytes[i + 1] == 0x00 && bytes[i + 2] == 0x03 &&
                    bytes[i + 7] == 0x08 && bytes[i + 8] == 0x00 && bytes[i + 9] == 0x04)
                {
                    int resType = (bytes[i + 10] << 24) | (bytes[i + 11] << 16) | (bytes[i + 12] << 8) | bytes[i + 13];
                    if (resType >= 0 && resType <= 4)
                    {
                        dict[resType] = dict.GetValueOrDefault(resType) + 1;
                        i += 13;
                    }
                }
            }
            return dict;
        }
    }
}
// Nach Strg+A -> Entf -> Strg+V in Form1.Thrift.cs mit Strg+Shift+B pruefen.
//======================================================================