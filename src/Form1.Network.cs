// --- START Form1.Network.cs ---
using CoreWebView2;
using Microsoft.Web.WebView2.Core;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace CoreWebView2
{
    public partial class Form1
    {
        private async void ProcessNakamaPostRequest(string cdpJson)
        {
            try
            {
                using var cdpDoc = JsonDocument.Parse(cdpJson);
                var root = cdpDoc.RootElement;
                var requestElem = root.GetProperty("request");

                string? rawPostData = null;

                if (requestElem.TryGetProperty("postData", out var postDataElem))
                {
                    rawPostData = postDataElem.GetString();
                }
                else if (root.TryGetProperty("requestId", out var reqIdElem))
                {
                    string reqId = reqIdElem.GetString() ?? "";
                    string postResult = await webView21.CoreWebView2.CallDevToolsProtocolMethodAsync(
                        "Network.getRequestPostData", $"{{\"requestId\":\"{reqId}\"}}");

                    using var postDoc = JsonDocument.Parse(postResult);
                    if (postDoc.RootElement.TryGetProperty("postData", out var pData))
                    {
                        rawPostData = pData.GetString();
                    }
                }

                if (string.IsNullOrEmpty(rawPostData)) return;

                string? innerJson = JsonSerializer.Deserialize<string>(rawPostData);
                if (string.IsNullOrEmpty(innerJson)) return;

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
                            // Dein Host-Client sendet Zuege fuer einen fremden Spieler -> das ist ein Bot
                            var botPlayer = GetOrCreatePlayer(myIdx);
                            if (!botPlayer.IsBot)
                            {
                                botPlayer.IsBot = true;
                                AppendActionDumpLine($"[BOT-ERKANNT] Sp.{myIdx} ({botPlayer.Name}) wird von Host-KI gesteuert.");
                                UpdateProtocolPreview(force: true);
                            }
                        }
                    }));
                }

                string actionText = "Eigene Aktion";
                if (gameRoot.TryGetProperty("GAME_ACTION_STATE", out var stElem))
                {
                    string? stateBase64 = stElem.GetString();
                    if (!string.IsNullOrEmpty(stateBase64) && TryDecodeGameAction(stateBase64, myIdx, "OUT", out string actionSummary))
                    {
                        actionText = actionSummary;
                    }
                }

                string title = $"Sp. {myIdx} (Du): {actionText}";
                var options = new JsonSerializerOptions { WriteIndented = true };
                string prettyJson = JsonSerializer.Serialize(gameRoot, options);
                LogToFile(title, prettyJson);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[[ProcessNakamaPostRequest]] {ex.Message}");
            }
        }

        private void TryParseMatchFoundColors(JsonElement root)
        {
            try
            {
                if (!root.TryGetProperty("participants", out var parts) || parts.ValueKind != JsonValueKind.Array) return;
                var foundNames = new List<string>();

                foreach (var p in parts.EnumerateArray())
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
                        if (sd.TryGetProperty("playercolor", out var pcEl) && pcEl.ValueKind == JsonValueKind.Number)
                            altCol = pcEl.GetInt32();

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
                    string name = "";
                    if (item.TryGetProperty("name", out var nEl)) name = nEl.GetString() ?? "";
                    else if (item.TryGetProperty("displayName", out var dnEl)) name = dnEl.GetString() ?? "";
                    if (!string.IsNullOrWhiteSpace(name)) names.Add(name);
                }
                if (names.Count < 3) return;

                ApplyPlayerNamesAndColors(names);
            }
            catch { }
        }

        private void ApplyPlayerNamesAndColors(List<string> orderedNames)
        {
            if (orderedNames == null || orderedNames.Count < 3) return;
            var snapshot = orderedNames.ToList();

            this.BeginInvoke((Action)(() =>
            {
                _lastOrderedNames.Clear();
                _lastOrderedNames.AddRange(snapshot);

                int count = snapshot.Count;
                var specs = new (int prefColor, bool isAi)[count];

                for (int i = 0; i < count; i++)
                {
                    string n = snapshot[i];
                    var p = GetOrCreatePlayer(i);
                    p.Name = n;

                    if (n.Contains("sommerbreze", StringComparison.OrdinalIgnoreCase) ||
                        n.Contains("Led Zeppelin", StringComparison.OrdinalIgnoreCase))
                    {
                        _myPlayerIndex = i;
                    }

                    int pref = -1;
                    if (_pendingColorPrefs.TryGetValue(n, out var prefInfo))
                    {
                        if (prefInfo.elo > 0) p.Elo = prefInfo.elo;
                        pref = prefInfo.prefColor >= 0 ? prefInfo.prefColor : prefInfo.altColor;
                    }

                    bool isAi = pref < 0 && n.StartsWith("AI", StringComparison.OrdinalIgnoreCase);
                    specs[i] = (pref, isAi);
                }

                int[] assigned = CatanBoardGenerator.ComputePlayerColors(_currentSeed, _currentColorSeed, specs);
                for (int i = 0; i < count; i++)
                {
                    CatanBoardControl.PlayerColorMap[i] = assigned[i];
                }

                AppendActionDumpLine($"[PLAYERS] cSeed={_currentColorSeed} | {string.Join(", ", snapshot.Select((n, idx) => $"{idx}={n}(pref={specs[idx].prefColor}->{CatanBoardControl.GetPlayerColorName(idx)})"))}");
                _boardView?.Invalidate();
                UpdateProtocolPreview(force: true);
            }));
        }

        private void TryParseAccountDetails(string rawJson)
        {
            try
            {
                string targetJson = rawJson;
                using var outer = JsonDocument.Parse(rawJson);
                if (outer.RootElement.TryGetProperty("payload", out var pl) && pl.ValueKind == JsonValueKind.String)
                    targetJson = pl.GetString() ?? rawJson;

                using var doc = JsonDocument.Parse(targetJson);
                var root = doc.RootElement;
                if (!root.TryGetProperty("scriptData", out var sd)) return;

                string myName = sd.TryGetProperty("displayName", out var dn) ? (dn.GetString() ?? "") : "";
                double myElo = 0;
                if (sd.TryGetProperty("elo", out var eloObj) && eloObj.ValueKind == JsonValueKind.Object &&
                    eloObj.TryGetProperty("CatanBaseGame", out var baseElo) && baseElo.ValueKind == JsonValueKind.Number)
                {
                    myElo = baseElo.GetDouble();
                }

                if (!string.IsNullOrWhiteSpace(myName) && myElo > 0)
                {
                    this.BeginInvoke((Action)(() =>
                    {
                        foreach (var p in _players.Values)
                        {
                            if (p.Name.Equals(myName, StringComparison.OrdinalIgnoreCase)) p.Elo = myElo;
                        }
                        UpdateProtocolPreview(force: false);
                    }));
                }
            }
            catch { }
        }

        private void TryParseLeaderboardEntries(string rawJson)
        {
            try
            {
                string targetJson = rawJson;
                using var outer = JsonDocument.Parse(rawJson);
                if (outer.RootElement.TryGetProperty("payload", out var pl) && pl.ValueKind == JsonValueKind.String)
                    targetJson = pl.GetString() ?? rawJson;

                using var doc = JsonDocument.Parse(targetJson);
                if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array) return;

                var updates = new List<(string name, double elo)>();
                foreach (var entry in data.EnumerateArray())
                {
                    string name = entry.TryGetProperty("userName", out var un) ? (un.GetString() ?? "") : "";
                    double elo = entry.TryGetProperty("SUM-elo", out var eEl) && eEl.ValueKind == JsonValueKind.Number ? eEl.GetDouble() : 0;
                    if (!string.IsNullOrWhiteSpace(name) && elo > 0) updates.Add((name, elo));
                }

                if (updates.Count > 0)
                {
                    this.BeginInvoke((Action)(() =>
                    {
                        foreach (var (name, elo) in updates)
                        {
                            foreach (var p in _players.Values)
                            {
                                if (p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) p.Elo = elo;
                            }
                        }
                        UpdateProtocolPreview(force: false);
                    }));
                }
            }
            catch { }
        }

        private void TryParseLiveTradeOffer(JsonElement dataElem)
        {
            try
            {
                int ownerIdx = -1;
                if (dataElem.TryGetProperty("turntimer_playerIdx", out var ttOwner) && ttOwner.ValueKind == JsonValueKind.Number)
                    ownerIdx = ttOwner.GetInt32();

                string[] resNames = { "Holz", "Lehm", "Schaf", "Weiz", "Erz" };
                string ReadSide(string propName)
                {
                    if (!dataElem.TryGetProperty(propName, out var side) || side.ValueKind != JsonValueKind.Object) return "";
                    var list = new List<string>();
                    foreach (var prop in side.EnumerateObject())
                    {
                        if (int.TryParse(prop.Name, out int rId) && rId >= 0 && rId < 5 && prop.Value.ValueKind == JsonValueKind.Number)
                        {
                            int cnt = prop.Value.GetInt32();
                            if (cnt > 0) list.Add($"{cnt} {resNames[rId]}");
                        }
                    }
                    return string.Join("+", list);
                }

                string offer = ReadSide("offer");
                string request = ReadSide("request");
                if (!string.IsNullOrEmpty(offer) || !string.IsNullOrEmpty(request))
                {
                    this.BeginInvoke((Action)(() =>
                    {
                        string who = ownerIdx >= 0 ? GetShortPlayerLabel(ownerIdx) : "Gegner";
                        _activeTradeOffer = $"{who} bietet {offer} für {request}";
                        UpdateProtocolPreview(force: true);
                    }));
                }
            }
            catch { }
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

            if (TryExtractStartPlayer(rawContent, out int sp)) _startPlayerIndex = sp;

            if (TryExtractSeed(rawContent, out int gameSeed) && gameSeed != _currentSeed)
            {
                ApplyMatchSeed(gameSeed, "SEED-WS");
            }

            var (eventKey, _) = ParseMessage(rawContent);
            if (_blacklist.Contains(eventKey)) return;
        }

        private void DumpRawPayload(string source, string content)
        {
            if (string.IsNullOrEmpty(content) || content.Length < 500) return;

            try
            {
                string dumpDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dumps");
                Directory.CreateDirectory(dumpDir);

                string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
                string fileName = $"{timestamp}_{source}_{content.Length}.txt";
                File.WriteAllText(Path.Combine(dumpDir, fileName), content);
            }
            catch { }
        }

        private async void CoreWebView2_WebResourceResponseReceived(object? sender, CoreWebView2WebResourceResponseReceivedEventArgs e)
        {
            if (e.Response.StatusCode == 101) return;

            string uri = e.Request.Uri.ToLower();
            if (!uri.Contains("nakama") && !uri.Contains("rpc") && !uri.Contains("gamesparks")) return;

            try
            {
                var stream = await e.Response.GetContentAsync();
                if (stream == null) return;

                using var reader = new StreamReader(stream);
                string rawContent = await reader.ReadToEndAsync();
                if (rawContent.Length > 500000) return;

                if (rawContent.Contains("ACCOUNT_GET_DETAILS") || rawContent.Contains("leaderboard") || rawContent.Contains("PLAYER_ELO"))
                {
                    LogToFile("HTTP_RESPONSE_BODY", rawContent);
                    if (rawContent.Contains("ACCOUNT_GET_DETAILS")) TryParseAccountDetails(rawContent);
                    if (rawContent.Contains("SUM-elo")) TryParseLeaderboardEntries(rawContent);
                }

                if (TryExtractColorSeed(rawContent, out int cSeed) && cSeed != _currentColorSeed)
                {
                    _currentColorSeed = cSeed;
                    AppendActionDumpLine($"[COLOR-SEED] {cSeed}");
                    this.BeginInvoke((Action)(() =>
                    {
                        if (_lastOrderedNames.Count >= 3) ApplyPlayerNamesAndColors(_lastOrderedNames);
                    }));
                }

                if (TryExtractStartPlayer(rawContent, out int sp)) _startPlayerIndex = sp;

                if (TryExtractSeed(rawContent, out int gameSeed) && gameSeed != _currentSeed)
                {
                    ApplyMatchSeed(gameSeed, "SEED-HTTP");
                }

                if (rawContent.Contains("GAME_GET_GAMESTATE_AND_ACTIONS_V3"))
                {
                    ProcessRejoinPayload(rawContent);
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
                    CollectRejoinActions(root, actions);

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
                            UpdateHarborProtocolList();
                            if (_lastOrderedNames.Count >= 3) ApplyPlayerNamesAndColors(_lastOrderedNames);
                        }

                        foreach (var (b64, ownerId) in actions)
                        {
                            TryDecodeGameAction(b64, ownerId, "REJOIN", out _);
                        }

                        _boardView?.Invalidate();
                        UpdateProtocolPreview(force: true);
                    }));
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[[ProcessRejoinPayload]] {ex.Message}");
            }
        }

        private static void CollectRejoinActions(JsonElement elem, List<(string b64, int ownerId)> target)
        {
            if (elem.ValueKind == JsonValueKind.Object)
            {
                string? b64 = null;
                if (elem.TryGetProperty("gameActionState", out var st) && st.ValueKind == JsonValueKind.String)
                    b64 = st.GetString();
                else if (elem.TryGetProperty("GAME_ACTION_STATE", out var st2) && st2.ValueKind == JsonValueKind.String)
                    b64 = st2.GetString();

                if (!string.IsNullOrEmpty(b64))
                {
                    int ownerId = -1;
                    if (elem.TryGetProperty("actionOwnerId", out var o1) && o1.ValueKind == JsonValueKind.Number) ownerId = o1.GetInt32();
                    else if (elem.TryGetProperty("ACTION_OWNER_INDEX", out var o2) && o2.ValueKind == JsonValueKind.Number) ownerId = o2.GetInt32();
                    else if (elem.TryGetProperty("playerIndex", out var o3) && o3.ValueKind == JsonValueKind.Number) ownerId = o3.GetInt32();
                    target.Add((b64, ownerId));
                    return;
                }

                foreach (var prop in elem.EnumerateObject())
                {
                    CollectRejoinActions(prop.Value, target);
                }
            }
            else if (elem.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in elem.EnumerateArray())
                {
                    CollectRejoinActions(item, target);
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
                    string innerRaw = payloadDataElem.GetString() ?? "";
                    return ParseInnerPayload(innerRaw);
                }
                return ParseInnerPayload(rawJson);
            }
            catch
            {
                return ("RAW", rawJson);
            }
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

        private bool TryExtractStartPlayer(string rawText, out int startPlayer)
        {
            startPlayer = -1;
            if (string.IsNullOrEmpty(rawText) || rawText.IndexOf("startPlayer", StringComparison.OrdinalIgnoreCase) < 0) return false;

            var match = System.Text.RegularExpressions.Regex.Match(rawText, @"\\*""startPlayer\\*""\s*:\s*(\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (match.Success && int.TryParse(match.Groups[1].Value, out int found) && found >= 0 && found <= 5)
            {
                startPlayer = found;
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

                if (root.TryGetProperty("notifications", out var notifsElem) &&
                    notifsElem.TryGetProperty("notifications", out var listElem) &&
                    listElem.GetArrayLength() > 0)
                {
                    var firstNotif = listElem[0];
                    if (firstNotif.TryGetProperty("content", out var contentElem))
                    {
                        string innerContent = contentElem.GetString() ?? "";
                        using var innerDoc = JsonDocument.Parse(innerContent);
                        var innerRoot = innerDoc.RootElement;

                        if (innerRoot.TryGetProperty("participants", out _)) TryParseMatchFoundColors(innerRoot);
                        if (innerRoot.TryGetProperty("challenge", out _)) TryParseChallengePlayers(innerRoot);

                        string extCode = innerRoot.TryGetProperty("extCode", out var code) ? (code.GetString() ?? "NOTIFICATION") : "NOTIFICATION";

                        if (extCode == "GAME_START_GAMELOGIC")
                        {
                            this.BeginInvoke((Action)(() =>
                            {
                                if (_myPlayerIndex >= 0 && _startPlayerIndex == _myPlayerIndex &&
                                    _boardView != null && _boardView.Buildings.Count == 0 &&
                                    (_turnTimer == null || !_turnTimer.Enabled))
                                {
                                    StartMyTurnTimer(80);
                                }
                            }));
                        }
                        else if (extCode == "GAME_MULTIPLAYER_RESULT")
                        {
                            TryParseMultiplayerResult(innerRoot);
                        }

                        if (innerRoot.TryGetProperty("data", out var dataElem) && dataElem.ValueKind == JsonValueKind.Object)
                        {
                            if (extCode == "GAME_TRADE") TryParseLiveTradeOffer(dataElem);

                            int ownerId = dataElem.TryGetProperty("actionOwnerId", out var ow) ? ow.GetInt32() : -1;
                            string? stateBase64 = dataElem.TryGetProperty("gameActionState", out var st) ? st.GetString() : null;

                            if (!string.IsNullOrEmpty(stateBase64) && TryDecodeGameAction(stateBase64, ownerId, "IN", out string actionSummary))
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
                    string unpacked = payloadElem.GetString() ?? "";
                    using var innerDoc = JsonDocument.Parse(unpacked);

                    if (innerDoc.RootElement.TryGetProperty("challenge", out _)) TryParseChallengePlayers(innerDoc.RootElement);

                    string key = "UNBEKANNT";
                    if (innerDoc.RootElement.TryGetProperty("eventKey", out var keyElem))
                        key = keyElem.GetString() ?? "UNBEKANNT";

                    var opt = new JsonSerializerOptions { WriteIndented = true };
                    string formatted = JsonSerializer.Serialize(innerDoc.RootElement, opt);
                    LogToFile(key, formatted);
                    return (key, formatted);
                }

                string directKey = "SYSTEM";
                if (root.TryGetProperty("eventKey", out var directKeyElem))
                    directKey = directKeyElem.GetString() ?? "SYSTEM";

                var options = new JsonSerializerOptions { WriteIndented = true };
                string rawFormatted = JsonSerializer.Serialize(root, options);
                LogToFile(directKey, rawFormatted);
                return (directKey, rawFormatted);
            }
            catch
            {
                return ("RAW", jsonText);
            }
        }

        private void TryParseMultiplayerResult(JsonElement root)
        {
            try
            {
                if (!root.TryGetProperty("data", out var data) ||
                    !data.TryGetProperty("win_lose", out var wl) ||
                    wl.ValueKind != JsonValueKind.Array) return;

                var results = new List<(string name, double eloBefore, double delta, int rank, int vp)>();
                foreach (var item in wl.EnumerateArray())
                {
                    string name = item.TryGetProperty("playerName", out var pn) ? (pn.GetString() ?? "") : "";
                    double eloBefore = item.TryGetProperty("eloBefore", out var eb) && eb.ValueKind == JsonValueKind.Number ? eb.GetDouble() : 0.0;
                    double delta = item.TryGetProperty("increaseElo", out var ie) && ie.ValueKind == JsonValueKind.Number ? ie.GetDouble() : 0.0;
                    int rank = item.TryGetProperty("rank", out var r) && r.ValueKind == JsonValueKind.Number ? r.GetInt32() : 0;
                    int vp = item.TryGetProperty("vp", out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;
                    results.Add((name, eloBefore, delta, rank, vp));
                }

                this.BeginInvoke((Action)(() =>
                {
                    string winnerName = "";
                    int winnerVp = 0;
                    double winnerDelta = 0;

                    foreach (var (name, eloBefore, delta, rank, vp) in results)
                    {
                        var p = _players.Values.FirstOrDefault(pl => pl.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                        if (p != null)
                        {
                            if (p.Elo <= 0 && eloBefore > 0) p.Elo = eloBefore;
                            p.EloDelta = delta;
                        }

                        if (rank == 1)
                        {
                            winnerName = name;
                            winnerVp = vp;
                            winnerDelta = delta;
                        }
                    }

                    StopMyTurnTimer();
                    string sign = winnerDelta >= 0 ? "+" : "";
                    _lastActionHint = $"SPIELENDE: 1. Platz {winnerName} ({winnerVp} SP, {sign}{winnerDelta:F1} ELO)";
                    UpdateProtocolPreview(force: true);
                }));
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[[TryParseMultiplayerResult]] {ex.Message}");
            }
        }

        private static bool TryFindSeed(JsonElement elem, out int seed)
        {
            seed = 0;
            if (elem.ValueKind == JsonValueKind.Object)
            {
                if (elem.TryGetProperty("seed", out var s) && s.ValueKind == JsonValueKind.Number)
                {
                    seed = s.GetInt32();
                    if (seed != 0) return true;
                }
                foreach (var prop in elem.EnumerateObject())
                {
                    if (TryFindSeed(prop.Value, out seed)) return true;
                }
            }
            return false;
        }

        // Exaktes Unity GameColor-Enum: 0=Red, 1=Blue, 2=Orange, 3=CremeWhite(Silber), 4=Brown, 5=Green, 12=Pink, 13=Purple
        private static int ParseColorString(string s)
        {
            s = s.ToUpperInvariant();
            if (s.Contains("RED")) return 0;
            if (s.Contains("BLUE")) return 1;
            if (s.Contains("YELLOW") || s.Contains("ORANGE")) return 2;
            if (s.Contains("CREME") || s.Contains("WHITE") || s.Contains("GREY") || s.Contains("GRAY")) return 3;
            if (s.Contains("BROWN")) return 4;
            if (s.Contains("GREEN")) return 5;
            if (s.Contains("PINK") || s.Contains("MAGENTA")) return 12;
            if (s.Contains("PURPLE") || s.Contains("VIOLET")) return 13;
            return -1;
        }
    }
}
// --- ENDE Form1.Network.cs ---
