// Form1.Network.cs (komplett - in leere Datei einfuegen -> Strg+Shift+B)

using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Web.WebView2.Core;
using System.Diagnostics;

namespace CoreWebView2
{
    public partial class Form1
    {
        private void DumpRawPayload(string tag, string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return;
            foreach (var b in _blacklist)
            {
                if (json.Contains(b, StringComparison.OrdinalIgnoreCase)) return;
            }
            if (json.Length > 15000) return;
            LogToFile(tag, json);
        }

        private async void ProcessNakamaPostRequest(string reqJson)
        {
            try
            {
                using var doc = JsonDocument.Parse(reqJson);
                if (!doc.RootElement.TryGetProperty("requestId", out var reqIdElem)) return;
                string reqId = reqIdElem.GetString() ?? "";
                if (string.IsNullOrEmpty(reqId)) return;

                string postRes = await webView21.CoreWebView2.CallDevToolsProtocolMethodAsync(
                    "Network.getRequestPostData", $"{{\"requestId\":\"{reqId}\"}}");

                using var postDoc = JsonDocument.Parse(postRes);
                if (!postDoc.RootElement.TryGetProperty("postData", out var postDataElem)) return;
                string postData = postDataElem.GetString() ?? "";
                if (string.IsNullOrEmpty(postData)) return;

                DumpRawPayload("HTTP_REQ_OUT", postData);

                using var bodyDoc = JsonDocument.Parse(postData);
                var root = bodyDoc.RootElement;
                if (root.ValueKind == JsonValueKind.String)
                {
                    string inner = root.GetString() ?? "";
                    if (!string.IsNullOrEmpty(inner))
                    {
                        using var innerDoc = JsonDocument.Parse(inner);
                        ExtractActionFromNakamaJson(innerDoc.RootElement);
                    }
                }
                else
                {
                    ExtractActionFromNakamaJson(root);
                }
            }
            catch { }
        }

        private void ExtractActionFromNakamaJson(JsonElement root)
        {
            int actionOwner = -1;
            if (root.TryGetProperty("ACTION_OWNER_INDEX", out var ownerElem) && ownerElem.ValueKind == JsonValueKind.Number)
                actionOwner = ownerElem.GetInt32();

            if (root.TryGetProperty("gameActionState", out var gasElem) && gasElem.ValueKind == JsonValueKind.String)
            {
                string base64 = gasElem.GetString() ?? "";
                if (!string.IsNullOrEmpty(base64))
                {
                    if (_myPlayerIndex < 0 && actionOwner >= 0)
                        _myPlayerIndex = actionOwner;

                    if (actionOwner >= 0 && _myPlayerIndex >= 0 && actionOwner != _myPlayerIndex)
                    {
                        var botPlayer = GetOrCreatePlayer(actionOwner);
                        botPlayer.IsBot = true;
                    }

                    if (TryDecodeGameAction(base64, actionOwner, out string actionSummary, "OUT"))
                    {
                        LogToFile("ACTION_OUT", actionSummary);
                    }
                }
            }
        }

        private async void CoreWebView2_WebResourceResponseReceived(object? sender, CoreWebView2WebResourceResponseReceivedEventArgs e)
        {
            try
            {
                string uri = e.Request.Uri;
                if (!uri.Contains("nakamacloud.io") && !uri.Contains("catanuniverse.com")) return;
                if (!uri.Contains("/v2/rpc/")) return;

                var stream = await e.Response.GetContentAsync();
                if (stream == null) return;

                using var reader = new System.IO.StreamReader(stream);
                string body = await reader.ReadToEndAsync();
                if (string.IsNullOrWhiteSpace(body)) return;

                if (uri.Contains("GAME_GET_GAMESTATE_AND_ACTIONS_V3"))
                {
                    LogToFile("HTTP_REJOIN", body.Length > 8000 ? body.Substring(0, 8000) + "..." : body);
                    ProcessRejoinPayload(body);
                    return;
                }

                if (body.Length < 500000)
                {
                    if (uri.Contains("GAME_ACTION_V3"))
                        LogToFile("ACTION_RESP", body);
                    else
                        DumpRawPayload("HTTP_RESP", $"{uri}\n{body}");

                    if (TryExtractSeed(body, out int httpSeed) && httpSeed != _currentSeed)
                    {
                        ApplyMatchSeed(httpSeed, "SEED-HTTP");
                    }
                    if (TryExtractColorSeed(body, out int httpColorSeed) && httpColorSeed != _currentColorSeed)
                    {
                        _currentColorSeed = httpColorSeed;
                        AppendActionDumpLine($"[COLOR-SEED-HTTP] {httpColorSeed}");
                        this.BeginInvoke((Action)(() =>
                        {
                            if (_lastOrderedNames.Count >= 3) ApplyPlayerNamesAndColors(_lastOrderedNames);
                        }));
                    }
                }
            }
            catch (System.Runtime.InteropServices.COMException) { }
            catch { }
        }

        private void ProcessIncomingData(string jsonPayload)
        {
            try
            {
                using var doc = JsonDocument.Parse(jsonPayload);
                var root = doc.RootElement;
                if (root.TryGetProperty("response", out var resp) && resp.TryGetProperty("payloadData", out var pd))
                {
                    string rawText = pd.GetString() ?? "";
                    if (!string.IsNullOrEmpty(rawText))
                    {
                        ParseMessage(rawText);
                    }
                }
            }
            catch { }
        }

        private void ParseMessage(string text)
        {
            try
            {
                using var doc = JsonDocument.Parse(text);
                var root = doc.RootElement;
                if (root.TryGetProperty("notifications", out var notifWrap) &&
                    notifWrap.TryGetProperty("notifications", out var notifs) &&
                    notifs.ValueKind == JsonValueKind.Array)
                {
                    foreach (var n in notifs.EnumerateArray())
                    {
                        if (n.TryGetProperty("content", out var contentElem))
                        {
                            string contentStr = contentElem.GetString() ?? "";
                            if (!string.IsNullOrEmpty(contentStr))
                            {
                                ParseInnerPayload(contentStr);
                            }
                        }
                    }
                }
            }
            catch { }
        }

        private static bool TryExtractSeed(string text, out int seed)
        {
            seed = 0;
            if (string.IsNullOrEmpty(text)) return false;
            var m = Regex.Match(text, @"(?:\\+|"")seed(?:\\+|"")\s*:\s*(-?\d+)");
            return m.Success && int.TryParse(m.Groups[1].Value, out seed) && seed != 0;
        }

        private static bool TryExtractColorSeed(string text, out int colorSeed)
        {
            colorSeed = 0;
            if (string.IsNullOrEmpty(text)) return false;
            var m = Regex.Match(text, @"(?:\\+|"")colorSeed(?:\\+|"")\s*:\s*(-?\d+)");
            return m.Success && int.TryParse(m.Groups[1].Value, out colorSeed) && colorSeed != 0;
        }

        private static bool TryExtractStartPlayer(string text, out int startPlayer)
        {
            startPlayer = -1;
            if (string.IsNullOrEmpty(text)) return false;
            var m = Regex.Match(text, @"(?:\\+|"")startPlayer(?:\\+|"")\s*:\s*(\d+)");
            return m.Success && int.TryParse(m.Groups[1].Value, out startPlayer) && startPlayer >= 0 && startPlayer <= 5;
        }

        private static bool TryReadInt(JsonElement obj, string prop, out int val)
        {
            val = 0;
            if (obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(prop, out var el))
            {
                if (el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out val)) return true;
                if (el.ValueKind == JsonValueKind.String && int.TryParse(el.GetString(), out val)) return true;
            }
            return false;
        }

        private static bool TryReadDouble(JsonElement obj, string prop, out double val)
        {
            val = 0;
            if (obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(prop, out var el))
            {
                if (el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out val)) return true;
                if (el.ValueKind == JsonValueKind.String && double.TryParse(el.GetString(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out val)) return true;
            }
            return false;
        }

        private static string TryReadString(JsonElement obj, params string[] props)
        {
            if (obj.ValueKind != JsonValueKind.Object) return "";
            foreach (var p in props)
            {
                if (obj.TryGetProperty(p, out var el) && el.ValueKind == JsonValueKind.String)
                {
                    string s = el.GetString() ?? "";
                    if (!string.IsNullOrWhiteSpace(s)) return s;
                }
            }
            return "";
        }

        private void ApplyPlayerNamesAndColors(List<string> orderedNames)
        {
            if (orderedNames.Count < 3) return;
            _lastOrderedNames.Clear();
            _lastOrderedNames.AddRange(orderedNames);

            for (int i = 0; i < orderedNames.Count; i++)
            {
                var p = GetOrCreatePlayer(i);
                p.Name = orderedNames[i];
                if (_pendingColorPrefs.TryGetValue(p.Name, out var info) && info.elo > 0)
                {
                    p.Elo = info.elo;
                }
                if (p.Name.Equals("sommerbreze", StringComparison.OrdinalIgnoreCase) ||
                    p.Name.Equals("Led Zeppelin 1965", StringComparison.OrdinalIgnoreCase))
                {
                    _myPlayerIndex = i;
                }
            }

            if (_currentColorSeed != 0 && _currentSeed != 0)
            {
                var prefArr = new (int prefColor, bool isAi)[orderedNames.Count];
                for (int i = 0; i < orderedNames.Count; i++)
                {
                    if (_pendingColorPrefs.TryGetValue(orderedNames[i], out var info))
                        prefArr[i] = (info.prefColor, false);
                    else
                        prefArr[i] = (-1, true);
                }

                int[] assignedColors = CatanBoardGenerator.ComputePlayerColors(_currentSeed, _currentColorSeed, prefArr);
                for (int i = 0; i < assignedColors.Length; i++)
                {
                    CatanBoardControl.PlayerColorMap[i] = assignedColors[i];
                }

                var dbg = string.Join(", ", orderedNames.Select((n, idx) =>
                    $"{idx}={n}(pref={prefArr[idx].prefColor}->{CatanBoardControl.GetPlayerColorName(idx)})"));
                AppendActionDumpLine($"[PLAYERS] cSeed={_currentColorSeed} | {dbg}");
            }
        }


        private bool TryParseParticipants(JsonElement root, out List<string> orderedNames)
        {
            orderedNames = new List<string>();
            if (!root.TryGetProperty("participants", out var parts) || parts.ValueKind != JsonValueKind.Array)
                return false;

            foreach (var part in parts.EnumerateArray())
            {
                string name = TryReadString(part, "displayName", "name", "userName");
                if (string.IsNullOrWhiteSpace(name)) continue;
                orderedNames.Add(name);

                int prefColor = -1;
                int altColor = -1;
                double elo = 0;

                if (part.TryGetProperty("scriptData", out var sd) && sd.ValueKind == JsonValueKind.Object)
                {
                    if (sd.TryGetProperty("elo", out var eloObj) && eloObj.ValueKind == JsonValueKind.Object)
                    {
                        TryReadDouble(eloObj, "CatanBaseGame", out elo);
                    }
                    if (sd.TryGetProperty("equipmentItems", out var eq) &&
                        eq.ValueKind == JsonValueKind.Object &&
                        eq.TryGetProperty("BoardPieces", out var bp) &&
                        bp.ValueKind == JsonValueKind.Object)
                    {
                        TryReadInt(bp, "colorId", out prefColor);
                        TryReadInt(bp, "alternativeColorId", out altColor);
                    }
                }
                _pendingColorPrefs[name] = (prefColor, altColor, elo);
            }
            return orderedNames.Count >= 3;
        }

        private bool TryParseMultiplayerResult(JsonElement dataElem)
        {
            if (dataElem.ValueKind != JsonValueKind.Object) return false;
            if (!dataElem.TryGetProperty("win_lose", out var wlArr) || wlArr.ValueKind != JsonValueKind.Array)
                return false;

            bool anyUpdated = false;
            foreach (var item in wlArr.EnumerateArray())
            {
                string pName = TryReadString(item, "playerName", "displayName", "name");
                if (string.IsNullOrWhiteSpace(pName)) continue;

                var target = _players.Values.FirstOrDefault(p => p.Name.Equals(pName, StringComparison.OrdinalIgnoreCase));
                if (target == null) continue;

                if (TryReadDouble(item, "eloBefore", out double eloBefore) && eloBefore > 0)
                    target.Elo = eloBefore;
                if (TryReadDouble(item, "increaseElo", out double incElo))
                    target.EloDelta = incElo;

                anyUpdated = true;
            }
            return anyUpdated;
        }

        private void ParseInnerPayload(string innerJson)
        {
            try
            {
                if (TryExtractSeed(innerJson, out int wsSeed) && wsSeed != _currentSeed)
                {
                    ApplyMatchSeed(wsSeed, "SEED-WS");
                }
                if (TryExtractColorSeed(innerJson, out int wsColorSeed) && wsColorSeed != _currentColorSeed)
                {
                    _currentColorSeed = wsColorSeed;
                    AppendActionDumpLine($"[COLOR-SEED] {wsColorSeed}");
                    this.BeginInvoke((Action)(() =>
                    {
                        if (_lastOrderedNames.Count >= 3) ApplyPlayerNamesAndColors(_lastOrderedNames);
                        UpdateProtocolPreview(force: true);
                    }));
                }
                if (TryExtractStartPlayer(innerJson, out int spIdx))
                {
                    _startPlayerIndex = spIdx;
                }

                using var doc = JsonDocument.Parse(innerJson);
                var root = doc.RootElement;

                string msgType = TryReadString(root, "@class", "extCode");

                if (TryParseParticipants(root, out var partNames))
                {
                    this.BeginInvoke((Action)(() =>
                    {
                        ApplyPlayerNamesAndColors(partNames);
                        UpdateProtocolPreview(force: true);
                    }));
                }

                if (root.TryGetProperty("extCode", out var extElem) && extElem.GetString() == "GAME_MULTIPLAYER_RESULT" &&
                    root.TryGetProperty("data", out var resData) && resData.ValueKind == JsonValueKind.Object)
                {
                    this.BeginInvoke((Action)(() =>
                    {
                        if (TryParseMultiplayerResult(resData))
                        {
                            StopMyTurnTimer();
                            _lastActionHint = "Spielende";
                            UpdateProtocolPreview(force: true);
                        }
                    }));
                    return;
                }

                if (root.TryGetProperty("extCode", out var extStartElem) && extStartElem.GetString() == "GAME_START_GAMELOGIC")
                {
                    this.BeginInvoke((Action)(() =>
                    {
                        if (_startPlayerIndex >= 0 && _startPlayerIndex == _myPlayerIndex)
                        {
                            StartMyTurnTimer(80);
                        }
                    }));
                }

                if (root.TryGetProperty("data", out var dataElem) && dataElem.ValueKind == JsonValueKind.Object)
                {
                    if (TryExtractSeed(dataElem.ToString(), out int dSeed) && dSeed != _currentSeed)
                    {
                        ApplyMatchSeed(dSeed, "SEED-DATA");
                    }

                    if (dataElem.TryGetProperty("matchData", out var md) && md.ValueKind == JsonValueKind.Object)
                    {
                        if (md.TryGetProperty("gameSetup", out var gs) && gs.ValueKind == JsonValueKind.Object)
                        {
                            if (TryReadInt(gs, "seed", out int gsSeed) && gsSeed != 0 && gsSeed != _currentSeed)
                                ApplyMatchSeed(gsSeed, "SEED-GS");
                            if (TryReadInt(gs, "colorSeed", out int gsColSeed) && gsColSeed != 0 && gsColSeed != _currentColorSeed)
                                _currentColorSeed = gsColSeed;
                            if (TryReadInt(gs, "startPlayer", out int gsStart))
                                _startPlayerIndex = gsStart;
                        }

                        if (md.TryGetProperty("players", out var pArr) && pArr.ValueKind == JsonValueKind.Array)
                        {
                            var mdNames = new List<string>();
                            foreach (var pl in pArr.EnumerateArray())
                            {
                                string pn = TryReadString(pl, "displayName", "name", "playerName");
                                if (!string.IsNullOrWhiteSpace(pn)) mdNames.Add(pn);
                            }
                            if (mdNames.Count >= 3)
                            {
                                this.BeginInvoke((Action)(() =>
                                {
                                    ApplyPlayerNamesAndColors(mdNames);
                                    UpdateProtocolPreview(force: true);
                                }));
                            }
                        }
                    }

                    int actionOwner = -1;
                    if (dataElem.TryGetProperty("ACTION_OWNER_INDEX", out var aoElem) && aoElem.ValueKind == JsonValueKind.Number)
                        actionOwner = aoElem.GetInt32();

                    if (dataElem.TryGetProperty("gameActionState", out var gasElem) && gasElem.ValueKind == JsonValueKind.String)
                    {
                        string base64 = gasElem.GetString() ?? "";
                        if (!string.IsNullOrEmpty(base64))
                        {
                            if (TryDecodeGameAction(base64, actionOwner, out string actionSummary, "IN"))
                            {
                                LogToFile("ACTION_IN", actionSummary);
                            }
                        }
                    }
                }
            }
            catch { }
        }

        private void ProcessRejoinPayload(string body)
        {
            try
            {
                if (TryExtractSeed(body, out int rSeed) && rSeed != _currentSeed)
                {
                    ApplyMatchSeed(rSeed, "SEED-REJOIN");
                }
                if (TryExtractColorSeed(body, out int rColSeed) && rColSeed != _currentColorSeed)
                {
                    _currentColorSeed = rColSeed;
                }
                if (TryExtractStartPlayer(body, out int rStart))
                {
                    _startPlayerIndex = rStart;
                }

                using var doc = JsonDocument.Parse(body);
                var actions = new List<(string base64, int owner)>();
                var names = new List<string>();
                CollectRejoinData(doc.RootElement, actions, names);

                this.BeginInvoke((Action)(() =>
                {
                    if (names.Count >= 3) ApplyPlayerNamesAndColors(names);

                    int replayed = 0;
                    foreach (var (base64, owner) in actions)
                    {
                        if (TryDecodeGameAction(base64, owner, out _, "REJOIN"))
                            replayed++;
                    }
                    if (replayed > 0)
                    {
                        AppendActionDumpLine($"[REJOIN-SYNC] {replayed} Aktionen nachgeladen");
                        UpdateProtocolPreview(force: true);
                    }
                }));
            }
            catch { }
        }

        private void CollectRejoinData(JsonElement el, List<(string base64, int owner)> actions, List<string> names)
        {
            if (el.ValueKind == JsonValueKind.String)
            {
                string s = el.GetString() ?? "";
                if ((s.StartsWith("{") || s.StartsWith("[")) && s.Contains("gameActionState"))
                {
                    try
                    {
                        using var sub = JsonDocument.Parse(s);
                        CollectRejoinData(sub.RootElement, actions, names);
                    }
                    catch { }
                }
                return;
            }

            if (el.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in el.EnumerateArray())
                    CollectRejoinData(item, actions, names);
                return;
            }

            if (el.ValueKind == JsonValueKind.Object)
            {
                if (el.TryGetProperty("gameActionState", out var gas) && gas.ValueKind == JsonValueKind.String)
                {
                    string b64 = gas.GetString() ?? "";
                    int owner = -1;
                    TryReadInt(el, "ACTION_OWNER_INDEX", out owner);
                    if (!string.IsNullOrEmpty(b64)) actions.Add((b64, owner));
                }

                if (names.Count == 0 && el.TryGetProperty("players", out var pArr) && pArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var pl in pArr.EnumerateArray())
                    {
                        string pn = TryReadString(pl, "displayName", "name", "playerName");
                        if (!string.IsNullOrWhiteSpace(pn)) names.Add(pn);
                    }
                }

                foreach (var prop in el.EnumerateObject())
                {
                    CollectRejoinData(prop.Value, actions, names);
                }
            }
        }
    }
}
// Nach Strg+V in die leere Form1.Network.cs -> Strg+Shift+B (0 Fehler).
// Danach alle 4 geaenderten Dateien (CatanBoardControl, Form1, Form1.Thrift, Form1.Network) auf GitHub pushen.
//======================================================================