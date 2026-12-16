/* =========================================================== 16:12 17:10 =
* Neuerungen in `Form1.Network.cs`:
  - Rejoin-Sync (`ProcessRejoinPayload` + `CollectRejoinActions`): fängt `GAME_GET_GAMESTATE_AND_ACTIONS_V3` ab und spielt alle vergangenen Züge, Bauten und den Räuber beim Wiedereinstieg live nach.
  - HTTP-Antwort-Limit auf `500000` Bytes angehoben (damit Rejoin-Pakete nicht verworfen werden).
  - Automatische `BOT`-Erkennung: Markiert Spieler als Bot, wenn sie als KI starten oder dein Client als Host deren Züge übernimmt.
*/

// --- START Form1.Network.cs ---
using System.Text.Json;
using System.IO;
using System.Diagnostics;
using Microsoft.Web.WebView2.Core;

namespace CoreWebView2
{
    public partial class Form1
    {
        private static int ParseColorString(string colorId) => colorId switch
        {
            "COLOR_PLAYER_RED" => 0,
            "COLOR_PLAYER_BLUE" => 1,
            "COLOR_PLAYER_ORANGE" => 2,
            "COLOR_PLAYER_YELLOW" => 2,
            "COLOR_PLAYER_CREMEWHITE" => 3,
            "COLOR_PLAYER_WHITE" => 3,
            "COLOR_PLAYER_GREY" => 3,
            "COLOR_PLAYER_GRAY" => 3,
            "COLOR_PLAYER_BROWN" => 4,
            "COLOR_PLAYER_GREEN" => 5,
            "COLOR_PLAYER_PINK" => 12,
            "COLOR_PLAYER_MAGENTA" => 12,
            "COLOR_PLAYER_PURPLE" => 13,
            "COLOR_PLAYER_VIOLET" => 13,
            _ => -1
        };

        private void TryParseAccountDetails(JsonElement root)
        {
            try
            {
                string name = root.TryGetProperty("displayName", out var dn) ? dn.GetString() : (root.TryGetProperty("userName", out var un) ? un.GetString() : "");
                double eloVal = 0;

                if (root.TryGetProperty("elo", out var e))
                {
                    if (e.ValueKind == JsonValueKind.Number) eloVal = e.GetDouble();
                    else if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty("CatanBaseGame", out var be) && be.ValueKind == JsonValueKind.Number)
                        eloVal = be.GetDouble();
                }
                else if (root.TryGetProperty("skillrating", out var s) && s.ValueKind == JsonValueKind.Number)
                {
                    eloVal = s.GetDouble();
                }

                if (!string.IsNullOrEmpty(name) && eloVal > 0)
                {
                    this.BeginInvoke((Action)(() =>
                    {
                        foreach (var p in _players.Values)
                        {
                            if (p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                            {
                                p.Elo = Math.Round(eloVal > 100000 ? eloVal / 1000000.0 : eloVal, 1);
                            }
                        }
                        UpdateProtocolPreview(force: false);
                    }));
                }
            }
            catch { }
        }

        private void TryParseMatchFoundColors(JsonElement root)
        {
            try
            {
                if (!root.TryGetProperty("participants", out var partEl) || partEl.ValueKind != JsonValueKind.Array) return;

                _pendingColorPrefs.Clear();
                var foundNames = new List<string>();

                foreach (var p in partEl.EnumerateArray())
                {
                    string name = "";
                    if (p.TryGetProperty("displayName", out var dnEl)) name = dnEl.GetString() ?? "";
                    else if (p.TryGetProperty("name", out var nEl)) name = nEl.GetString() ?? "";

                    if (string.IsNullOrWhiteSpace(name)) continue;
                    foundNames.Add(name);

                    int prefCol = -1;
                    int altCol = -1;
                    double eloVal = 0;

                    if (p.TryGetProperty("scriptData", out var sd) && sd.ValueKind == JsonValueKind.Object)
                    {
                        if (sd.TryGetProperty("playercolor", out var pc) && pc.ValueKind == JsonValueKind.Number)
                            altCol = pc.GetInt32();

                        if (sd.TryGetProperty("elo", out var eloEl))
                        {
                            if (eloEl.ValueKind == JsonValueKind.Number)
                                eloVal = eloEl.GetDouble();
                            else if (eloEl.ValueKind == JsonValueKind.Object &&
                                     eloEl.TryGetProperty("CatanBaseGame", out var baseElo) &&
                                     baseElo.ValueKind == JsonValueKind.Number)
                                eloVal = baseElo.GetDouble();
                        }

                        if (sd.TryGetProperty("equipmentItems", out var eq) && eq.ValueKind == JsonValueKind.Object &&
                            eq.TryGetProperty("BoardPieces", out var bp) && bp.ValueKind == JsonValueKind.Object &&
                            bp.TryGetProperty("colorId", out var cid))
                        {
                            prefCol = ParseColorString(cid.GetString() ?? "");
                        }
                    }
                    _pendingColorPrefs[name] = (prefCol, altCol, eloVal);
                }

                if (foundNames.Count >= 3)
                {
                    ApplyPlayerNamesAndColors(foundNames);
                }
            }
            catch { }
        }

        private void TryParseChallengePlayers(JsonElement root)
        {
            try
            {
                if (!root.TryGetProperty("challenge", out var chal) || chal.ValueKind != JsonValueKind.Object) return;
                if (!chal.TryGetProperty("accepted", out var accepted) || accepted.ValueKind != JsonValueKind.Array) return;

                var names = new List<string>();
                foreach (var item in accepted.EnumerateArray())
                {
                    string n = "";
                    if (item.TryGetProperty("name", out var nameEl)) n = nameEl.GetString() ?? "";
                    else if (item.TryGetProperty("displayName", out var dnEl)) n = dnEl.GetString() ?? "";

                    if (!string.IsNullOrWhiteSpace(n)) names.Add(n);
                }

                if (names.Count >= 3)
                {
                    ApplyPlayerNamesAndColors(names);
                }
            }
            catch { }
        }

        private void ApplyPlayerNamesAndColors(List<string> names)
        {
            var snapshot = new List<string>(names);
            this.BeginInvoke((Action)(() =>
            {
                _lastOrderedNames = snapshot;
                var specs = new (int prefColor, bool isAi)[snapshot.Count];

                for (int i = 0; i < snapshot.Count; i++)
                {
                    var p = GetOrCreatePlayer(i);
                    p.Name = snapshot[i];

                    int pref = -1;
                    bool isAi = true;
                    if (_pendingColorPrefs.TryGetValue(snapshot[i], out var prefInfo))
                    {
                        if (prefInfo.elo > 0)
                            p.Elo = Math.Round(prefInfo.elo > 100000 ? prefInfo.elo / 1000000.0 : prefInfo.elo, 1);
                        pref = prefInfo.prefColor >= 0 ? prefInfo.prefColor : prefInfo.altColor;
                        isAi = pref < 0;
                    }
                    p.IsBot = isAi;
                    specs[i] = (pref, isAi);

                    if (snapshot[i].Equals("sommerbreze", StringComparison.OrdinalIgnoreCase) ||
                        snapshot[i].Equals("Led Zeppelin 1965", StringComparison.OrdinalIgnoreCase))
                    {
                        _myPlayerIndex = i;
                        p.IsBot = false;
                    }
                }

                int[] assigned = CatanBoardGenerator.ComputePlayerColors(_currentSeed, _currentColorSeed, specs);
                for (int i = 0; i < assigned.Length; i++)
                {
                    CatanBoardControl.PlayerColorMap[i] = assigned[i];
                }

                foreach (var extraKey in _players.Keys.Where(k => k >= snapshot.Count).ToList())
                {
                    _players.Remove(extraKey);
                }

                _boardView?.Invalidate();
                AppendActionDumpLine($"[PLAYERS] cSeed={_currentColorSeed} | {string.Join(", ", snapshot.Select((n, idx) => $"{idx}={n}(pref={specs[idx].prefColor}->{CatanBoardControl.GetPlayerColorName(idx)})"))}");
                UpdateProtocolPreview(force: false);
            }));
        }

        private void TryParseLiveTradeOffer(JsonElement dataElem)
        {
            try
            {
                JsonElement tradeObj = dataElem;
                if (dataElem.TryGetProperty("trade", out var trObj)) tradeObj = trObj;

                if (!tradeObj.TryGetProperty("give", out var giveEl) || !tradeObj.TryGetProperty("want", out var wantEl)) return;

                int owner = -1;
                if (dataElem.TryGetProperty("turntimer_playerIdx", out var ttOwner)) owner = ttOwner.GetInt32();
                else if (dataElem.TryGetProperty("actionOwnerId", out var ow)) owner = ow.GetInt32();

                string FormatTradeMap(JsonElement el)
                {
                    if (el.ValueKind != JsonValueKind.Object) return "-";
                    var items = new List<string>();
                    foreach (var prop in el.EnumerateObject())
                    {
                        int v = prop.Value.GetInt32();
                        if (v > 0) items.Add($"{v} {TranslateTradeResName(prop.Name)}");
                    }
                    return items.Count > 0 ? string.Join("+", items) : "-";
                }

                string giveStr = FormatTradeMap(giveEl);
                string wantStr = FormatTradeMap(wantEl);
                this.BeginInvoke((Action)(() =>
                {
                    string who = owner >= 0 ? GetShortPlayerLabel(owner) : "?";
                    _activeTradeOffer = $"{who} bietet {giveStr} für {wantStr}";
                    UpdateProtocolPreview(force: false);
                }));
            }
            catch { }
        }

        private void TryParseLeaderboardEntries(JsonElement root)
        {
            try
            {
                if (!root.TryGetProperty("PLAYER_ELO_RANKING.EXPANSION.CatanBaseGame", out var listEl) ||
                    listEl.ValueKind != JsonValueKind.Array) return;

                foreach (var entry in listEl.EnumerateArray())
                {
                    string uName = entry.TryGetProperty("userName", out var u) ? (u.GetString() ?? "") : "";
                    long score = entry.TryGetProperty("score", out var s) ? s.GetInt64() : 0;

                    double computedElo = score > 0 ? Math.Round(score / 1000000.0, 1) : 0;
                    if (string.IsNullOrEmpty(uName)) continue;

                    this.BeginInvoke((Action)(() =>
                    {
                        foreach (var p in _players.Values)
                        {
                            if (p.Name.Equals(uName, StringComparison.OrdinalIgnoreCase))
                            {
                                p.Elo = computedElo;
                            }
                        }
                        UpdateProtocolPreview(force: false);
                    }));
                }
            }
            catch { }
        }

        private static string TranslateTradeResName(string apiName) => apiName switch
        {
            "Lumber" => "Holz",
            "Brick" => "Lehm",
            "Wool" => "Schaf",
            "Grain" => "Weiz",
            "Ore" => "Erz",
            _ => apiName
        };

        private async void ProcessNakamaPostRequest(string cdpJson)
        {
            try
            {
                using var cdpDoc = JsonDocument.Parse(cdpJson);
                var root = cdpDoc.RootElement;
                var requestElem = root.GetProperty("request");

                string rawPostData = null;
                if (requestElem.TryGetProperty("postData", out var postDataElem)) rawPostData = postDataElem.GetString();
                else if (root.TryGetProperty("requestId", out var reqIdElem))
                {
                    string reqId = reqIdElem.GetString();
                    string postResult = await webView21.CoreWebView2.CallDevToolsProtocolMethodAsync("Network.getRequestPostData", $"{{\"requestId\":\"{reqId}\"}}");
                    using var postDoc = JsonDocument.Parse(postResult);
                    if (postDoc.RootElement.TryGetProperty("postData", out var pData)) rawPostData = pData.GetString();
                }

                if (string.IsNullOrEmpty(rawPostData)) return;
                LogToFile("---- ", rawPostData);

                string innerJson = JsonSerializer.Deserialize<string>(rawPostData);
                using var gameDoc = JsonDocument.Parse(innerJson);
                var gameRoot = gameDoc.RootElement;

                int myIdx = gameRoot.TryGetProperty("ACTION_OWNER_INDEX", out var p) ? p.GetInt32() : -1;
                if (myIdx >= 0)
                {
                    this.BeginInvoke((Action)(() =>
                    {
                        if (_myPlayerIndex < 0)
                        {
                            _myPlayerIndex = myIdx;
                            GetOrCreatePlayer(myIdx);
                            UpdateProtocolPreview(force: false);
                        }
                        else if (myIdx != _myPlayerIndex)
                        {
                            var pBot = GetOrCreatePlayer(myIdx);
                            if (!pBot.IsBot)
                            {
                                pBot.IsBot = true;
                                UpdateProtocolPreview(force: false);
                            }
                        }
                    }));
                }

                string actionText = "Eigene Aktion";
                if (gameRoot.TryGetProperty("GAME_ACTION_STATE", out var stElem))
                {
                    string stateBase64 = stElem.GetString();
                    if (TryDecodeGameAction(stateBase64, out string actionSummary, myIdx, "OUT")) actionText = actionSummary;
                }

                string title = $"Sp. {myIdx} (Du): {actionText}";
                var options = new JsonSerializerOptions { WriteIndented = true };
                string prettyJson = JsonSerializer.Serialize(gameRoot, options);
                LogToFile(title, prettyJson);

                this.BeginInvoke((Action)(() =>
                {
                    treeView1.BeginUpdate();
                    string groupName = "EIGENE_AKTIONEN";
                    TreeNode groupNode = null;
                    foreach (TreeNode node in treeView1.Nodes) { if (node.Text.StartsWith(groupName)) { groupNode = node; break; } }
                    if (groupNode == null) groupNode = treeView1.Nodes.Add(groupName);

                    string timeStamp = DateTime.Now.ToString("HH:mm:ss");
                    TreeNode actionNode = groupNode.Nodes.Add($"[{timeStamp}] {title}");
                    actionNode.Tag = prettyJson;
                    groupNode.Text = $"{groupName} ({groupNode.Nodes.Count})";
                    groupNode.Expand();
                    treeView1.EndUpdate();
                }));
            }
            catch (Exception ex) { Debug.WriteLine($"[[ProcessNakamaPostRequest]] {ex.Message}"); }
        }

        private void ProcessIncomingData(string rawContent)
        {
            if (TryExtractColorSeed(rawContent, out int cSeed) && cSeed != _currentColorSeed)
            {
                _currentColorSeed = cSeed;
                AppendActionDumpLine($"[COLOR-SEED] {cSeed}");
                this.BeginInvoke((Action)(() =>
                {
                    if (_lastOrderedNames.Count >= 3) ApplyPlayerNamesAndColors(_lastOrderedNames);
                }));
            }

            if (TryExtractSeed(rawContent, out int gameSeed) && gameSeed != _currentSeed)
            {
                ApplyMatchSeed(gameSeed, "SEED-WS");
            }

            var (eventKey, prettyJson) = ParseMessage(rawContent);
            if (_blacklist.Contains(eventKey)) return;

            this.BeginInvoke((Action)(() =>
            {
                treeView1.BeginUpdate();
                TreeNode groupNode = null;
                foreach (TreeNode node in treeView1.Nodes) { if (node.Text.StartsWith(eventKey)) { groupNode = node; break; } }
                if (groupNode == null) groupNode = treeView1.Nodes.Add(eventKey);

                string timeStamp = DateTime.Now.ToString("HH:mm:ss");
                TreeNode childNode = groupNode.Nodes.Add(timeStamp);
                childNode.Tag = prettyJson;
                groupNode.Text = $"{eventKey} ({groupNode.Nodes.Count})";
                treeView1.EndUpdate();
            }));
        }

        private void DumpRawPayload(string source, string content)
        {
            if (string.IsNullOrEmpty(content) || content.Length < 500) return;
            try
            {
                string dumpDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dumps");
                Directory.CreateDirectory(dumpDir);
                string filePath = Path.Combine(dumpDir, $"{DateTime.Now:yyyyMMdd_HHmmss_fff}_{source}_{content.Length}.txt");
                File.WriteAllText(filePath, content);
            }
            catch { }
        }

        private async void CoreWebView2_WebResourceResponseReceived(object sender, CoreWebView2WebResourceResponseReceivedEventArgs e)
        {
            if (e.Response.StatusCode == 101) return;

            string uri = e.Request.Uri.ToLower();
            if (!uri.Contains("nakama") && !uri.Contains("rpc") && !uri.Contains("gamesparks")) return;

            try
            {
                var stream = await e.Response.GetContentAsync();
                if (stream == null) return;

                using (var reader = new StreamReader(stream))
                {
                    string rawContent = await reader.ReadToEndAsync();
                    if (rawContent.Length > 500000) return;

                    if (TryExtractColorSeed(rawContent, out int cSeed) && cSeed != _currentColorSeed)
                    {
                        _currentColorSeed = cSeed;
                        AppendActionDumpLine($"[COLOR-SEED] {cSeed}");
                        this.BeginInvoke((Action)(() =>
                        {
                            if (_lastOrderedNames.Count >= 3) ApplyPlayerNamesAndColors(_lastOrderedNames);
                        }));
                    }

                    if (TryExtractSeed(rawContent, out int gameSeed) && gameSeed != _currentSeed)
                    {
                        ApplyMatchSeed(gameSeed, "SEED-HTTP");
                        LogToFile("SEED_JSON", rawContent);
                    }

                    if (rawContent.Contains("GAME_GET_GAMESTATE_AND_ACTIONS_V3"))
                    {
                        ProcessRejoinPayload(rawContent);
                    }

                    if (rawContent.Contains("ACCOUNT_GET_DETAILS") || rawContent.Contains("leaderboard") || rawContent.Contains("PLAYER_ELO"))
                    {
                        LogToFile("HTTP_RESPONSE_BODY", rawContent);
                    }
                }
            }
            catch { }
        }

        private void ProcessRejoinPayload(string rawJson)
        {
            try
            {
                LogToFile("REJOIN_JSON", rawJson);

                using var outerDoc = JsonDocument.Parse(rawJson);
                JsonElement root = outerDoc.RootElement;

                JsonDocument? innerDoc = null;
                if (root.TryGetProperty("payload", out var payloadElem) && payloadElem.ValueKind == JsonValueKind.String)
                {
                    string unpacked = payloadElem.GetString() ?? "";
                    if (!string.IsNullOrEmpty(unpacked))
                    {
                        innerDoc = JsonDocument.Parse(unpacked);
                        root = innerDoc.RootElement;
                    }
                }

                using (innerDoc)
                {
                    if (root.TryGetProperty("challenge", out _)) TryParseChallengePlayers(root);
                    if (root.TryGetProperty("participants", out _)) TryParseMatchFoundColors(root);

                    var actions = new List<(string b64, int ownerId)>();
                    CollectRejoinActions(root, actions, insideActionsArray: false);

                    AppendActionDumpLine($"[REJOIN-SYNC] {actions.Count} historische Aktionen gefunden.");
                    if (actions.Count == 0) return;

                    this.BeginInvoke((Action)(() =>
                    {
                        if (_currentSeed != 0)
                        {
                            var (tiles, harbors) = CatanBoardGenerator.GenerateBoardFromSeed(_currentSeed);
                            ResetMatchState(keepNames: true);
                            _boardView.Tiles = tiles;
                            _boardView.Harbors = harbors;
                            UpdateHarborProtocolList(harbors);
                            if (_lastOrderedNames.Count >= 3) ApplyPlayerNamesAndColors(_lastOrderedNames);
                        }

                        foreach (var (b64, ownerId) in actions)
                        {
                            TryDecodeGameAction(b64, out _, ownerId, "REJOIN");
                        }

                        this.BeginInvoke((Action)(() =>
                        {
                            _boardView?.Invalidate();
                            UpdateProtocolPreview(force: true);
                        }));
                    }));
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[[ProcessRejoinPayload]] {ex.Message}");
            }
        }

        private static void CollectRejoinActions(JsonElement elem, List<(string b64, int ownerId)> target, bool insideActionsArray)
        {
            if (elem.ValueKind == JsonValueKind.Object)
            {
                string? b64 = null;
                if (elem.TryGetProperty("gameActionState", out var st) && st.ValueKind == JsonValueKind.String)
                    b64 = st.GetString();
                else if (elem.TryGetProperty("GAME_ACTION_STATE", out var st2) && st2.ValueKind == JsonValueKind.String)
                    b64 = st2.GetString();
                else if (elem.TryGetProperty("actionState", out var st3) && st3.ValueKind == JsonValueKind.String)
                    b64 = st3.GetString();

                if (!string.IsNullOrEmpty(b64))
                {
                    int ownerId = -1;
                    if (elem.TryGetProperty("actionOwnerId", out var o1) && o1.ValueKind == JsonValueKind.Number) ownerId = o1.GetInt32();
                    else if (elem.TryGetProperty("ACTION_OWNER_INDEX", out var o2) && o2.ValueKind == JsonValueKind.Number) ownerId = o2.GetInt32();
                    else if (elem.TryGetProperty("playerIndex", out var o3) && o3.ValueKind == JsonValueKind.Number) ownerId = o3.GetInt32();
                    else if (elem.TryGetProperty("ownerIndex", out var o4) && o4.ValueKind == JsonValueKind.Number) ownerId = o4.GetInt32();
                    target.Add((b64, ownerId));
                    return;
                }

                foreach (var prop in elem.EnumerateObject())
                {
                    bool isActArr = prop.Name.IndexOf("action", StringComparison.OrdinalIgnoreCase) >= 0
                                    && prop.Value.ValueKind == JsonValueKind.Array;
                    CollectRejoinActions(prop.Value, target, insideActionsArray || isActArr);
                }
            }
            else if (elem.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in elem.EnumerateArray())
                {
                    if (insideActionsArray && item.ValueKind == JsonValueKind.String)
                    {
                        string s = item.GetString() ?? "";
                        if (s.Length >= 24 && s.StartsWith("DAAB"))
                        {
                            target.Add((s, -1));
                            continue;
                        }
                    }
                    CollectRejoinActions(item, target, insideActionsArray);
                }
            }
        }

        private (string eventKey, string prettyJson) ParseMessage(string rawJson)
        {
            try
            {
                using var outerDoc = JsonDocument.Parse(rawJson);
                if (outerDoc.RootElement.TryGetProperty("response", out var respElem) &&
                    respElem.TryGetProperty("payloadData", out var payloadDataElem))
                {
                    return ParseInnerPayload(payloadDataElem.GetString());
                }
                return ParseInnerPayload(rawJson);
            }
            catch { return ("RAW", rawJson); }
        }

        private bool TryExtractSeed(string rawText, out int seed)
        {
            seed = 0;
            if (string.IsNullOrEmpty(rawText) || rawText.IndexOf("seed", StringComparison.OrdinalIgnoreCase) < 0) return false;

            var match = System.Text.RegularExpressions.Regex.Match(rawText, @"\\*""seed\\*""\s*:\s*(-?\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (match.Success && int.TryParse(match.Groups[1].Value, out int foundSeed) && foundSeed != 0)
            {
                seed = foundSeed;
                return true;
            }
            return false;
        }

        private bool TryExtractColorSeed(string rawText, out int colorSeed)
        {
            colorSeed = 0;
            if (string.IsNullOrEmpty(rawText) || rawText.IndexOf("colorSeed", StringComparison.OrdinalIgnoreCase) < 0) return false;

            var match = System.Text.RegularExpressions.Regex.Match(rawText, @"\\*""colorSeed\\*""\s*:\s*(-?\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (match.Success && int.TryParse(match.Groups[1].Value, out int found))
            {
                colorSeed = found;
                return true;
            }
            return false;
        }

        private (string eventKey, string prettyJson) ParseInnerPayload(string jsonText)
        {
            try
            {
                using var doc = JsonDocument.Parse(jsonText);
                var root = doc.RootElement;

                if (root.TryGetProperty("matchmaker_matched", out _)) return ("MATCHMAKER_FILTERED", "{}");

                if (root.TryGetProperty("notifications", out var notifsElem) &&
                    notifsElem.TryGetProperty("notifications", out var listElem) && listElem.GetArrayLength() > 0)
                {
                    var firstNotif = listElem[0];
                    if (firstNotif.TryGetProperty("content", out var contentElem))
                    {
                        string innerContent = contentElem.GetString();
                        using var innerDoc = JsonDocument.Parse(innerContent);
                        var innerRoot = innerDoc.RootElement;

                        if (innerRoot.TryGetProperty("PLAYER_ELO_RANKING.EXPANSION.CatanBaseGame", out _))
                        {
                            TryParseLeaderboardEntries(innerRoot);
                        }

                        if (innerRoot.TryGetProperty("displayName", out _) || innerRoot.TryGetProperty("userName", out _))
                        {
                            TryParseAccountDetails(innerRoot);
                        }

                        if (innerRoot.TryGetProperty("extCode", out var codeCH) && codeCH.GetString() == "CHAT_MESSAGE")
                        {
                            string sender = innerRoot.TryGetProperty("senderName", out var s) ? s.GetString() : "Spieler";
                            string text = innerRoot.TryGetProperty("message", out var m) ? m.GetString() : "";
                            AppendActionDumpLine($"[CHAT] {sender}: {text}");
                        }

                        if (innerRoot.TryGetProperty("participants", out _)) TryParseMatchFoundColors(innerRoot);
                        if (innerRoot.TryGetProperty("challenge", out _)) TryParseChallengePlayers(innerRoot);

                        string extCode = innerRoot.TryGetProperty("extCode", out var code) ? code.GetString() : "NOTIFICATION";
                        if (innerRoot.TryGetProperty("data", out var dataElem) && dataElem.ValueKind == JsonValueKind.Object)
                        {
                            if (extCode == "GAME_TRADE") TryParseLiveTradeOffer(dataElem);

                            int ownerId = dataElem.TryGetProperty("actionOwnerId", out var ow) ? ow.GetInt32() : -1;
                            string stateBase64 = dataElem.TryGetProperty("gameActionState", out var st) ? st.GetString() : null;

                            if (TryDecodeGameAction(stateBase64, out string actionSummary, ownerId, "IN"))
                            {
                                extCode = $"Sp. {ownerId}: {actionSummary}";
                            }
                        }

                        var opt = new JsonSerializerOptions { WriteIndented = true };
                        string formatted = JsonSerializer.Serialize(innerRoot, opt);
                        LogToFile(extCode, formatted);
                        return (extCode, formatted);
                    }
                }

                if (root.TryGetProperty("payload", out var payloadElem) && payloadElem.ValueKind == JsonValueKind.String)
                {
                    using var innerDoc = JsonDocument.Parse(payloadElem.GetString());
                    string key = innerDoc.RootElement.TryGetProperty("eventKey", out var kEl) ? kEl.GetString() : "UNBEKANNT";
                    string formatted = JsonSerializer.Serialize(innerDoc.RootElement, new JsonSerializerOptions { WriteIndented = true });
                    LogToFile(key, formatted);
                    return (key, formatted);
                }

                string directKey = root.TryGetProperty("eventKey", out var dEl) ? dEl.GetString() : "SYSTEM";
                string rawFormatted = JsonSerializer.Serialize(root, new JsonSerializerOptions { WriteIndented = true });
                LogToFile(directKey, rawFormatted);
                return (directKey, rawFormatted);
            }
            catch { return ("RAW", jsonText); }
        }
    }
}
// --- ENDE Form1.Network.cs ---
