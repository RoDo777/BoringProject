using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using System.IO;
using System.Diagnostics;

namespace CoreWebView2
{
    public partial class Form1 : Form
    {
        public Form1()
        {
            InitializeComponent();
        }

        // Blacklist für uninteressante administrative Events
        private readonly HashSet<string> _blacklist = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "BLACKLIST_GET_BLOCKED_PLAYERS",
            "ANALYTICS_EVENT",
            "HEARTBEAT"
        };

        private CatanBoardControl _boardView;
        private Label _lblClock;
        private Button _btnZoomOut;
        private Button _btnZoomIn;
        private Label _lblZoom;




        private int _currentSeed = 0;

        // Datei-Logging: Bei jedem Start eine neue Datei mit Zeitstempel im Programmordner
        private readonly string _logFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, $"catan_log_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
        private readonly object _fileLock = new object();

        private void LogToFile(string category, string content)
        {
            try
            {
                lock (_fileLock)
                {
                    File.AppendAllText(_logFile, $"=== [{DateTime.Now:HH:mm:ss}] {category} ===\n{content}\n\n");
                }
            }
            catch { }
        }

        private void ChangeWebZoom(double delta)
        {
            SetWebZoom(webView21.ZoomFactor + delta);
        }

        private void SetWebZoom(double targetZoom)
        {
            double clamped = Math.Clamp(Math.Round(targetZoom, 2), 0.50, 2.00);
            webView21.ZoomFactor = clamped;
            if (_lblZoom is not null)
            {
                _lblZoom.Text = $"{Math.Round(clamped * 100)}%";
            }
        }
        private async void Form1_Load(object sender, EventArgs e)
        {
            this.WindowState = FormWindowState.Maximized;

            // Eventuelle Designer-Anchors/Docks lösen, damit ArrangeLayout() volle Kontrolle hat
            webView21.Dock = DockStyle.None;
            treeView1.Dock = DockStyle.None;
            textBox1.Dock = DockStyle.None;
            listBox1.Dock = DockStyle.None;
            webView21.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            treeView1.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            textBox1.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            listBox1.Anchor = AnchorStyles.Top | AnchorStyles.Left;

            // Catan-Board-Visualisierung erzeugen
            _boardView = new CatanBoardControl();
            this.Controls.Add(_boardView);
            _boardView.BringToFront();
            _boardView.LoadDemoBoard();

            // Uhr-Label erzeugen
            _lblClock = new Label
            {
                Text = DateTime.Now.ToString("HH:mm:ss"),
                Font = new Font("Consolas", 12, FontStyle.Bold),
                ForeColor = Color.DarkOrange,
                BackColor = Color.Black,
                AutoSize = true
            };

            _btnZoomOut = new Button
            {
                Text = "-",
                Size = new Size(28, 22),
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand
            };
            _lblZoom = new Label
            {
                Text = "100%",
                AutoSize = false,
                Size = new Size(46, 22),
                TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font("Consolas", 9.5f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            _btnZoomIn = new Button
            {
                Text = "+",
                Size = new Size(28, 22),
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand
            };

            _btnZoomOut.Click += (s, args) => ChangeWebZoom(-0.03);
            _btnZoomIn.Click += (s, args) => ChangeWebZoom(0.03);
            _lblZoom.Click += (s, args) => SetWebZoom(1.0); // Klick auf die Prozentzahl setzt auf 100 % zurück

            this.Controls.Add(_btnZoomOut);
            this.Controls.Add(_lblZoom);
            this.Controls.Add(_btnZoomIn);
            _btnZoomOut.BringToFront();
            _lblZoom.BringToFront();
            _btnZoomIn.BringToFront();


            this.Controls.Add(_lblClock);
            _lblClock.BringToFront();

            // Event-Verdrahtung
            treeView1.AfterSelect += TreeView1_AfterSelect;
            textBox1.Multiline = true;
            textBox1.ScrollBars = ScrollBars.Vertical;
            textBox1.WordWrap = true;

            this.Resize += (s, args) => ArrangeLayout();
            ArrangeLayout();

            await webView21.EnsureCoreWebView2Async(null);
            webView21.CoreWebView2.WebResourceResponseReceived += CoreWebView2_WebResourceResponseReceived;

            await webView21.CoreWebView2.CallDevToolsProtocolMethodAsync("Network.enable", "{}");

            var wsReceiver = webView21.CoreWebView2.GetDevToolsProtocolEventReceiver("Network.webSocketFrameReceived");
            var reqReceiver = webView21.CoreWebView2.GetDevToolsProtocolEventReceiver("Network.requestWillBeSent");

            reqReceiver.DevToolsProtocolEventReceived += (s, args) =>
            {
                string reqJson = args.ParameterObjectAsJson;
                if (reqJson.Contains("GAME_ACTION_V3"))
                {
                    ProcessNakamaPostRequest(reqJson);
                }
            };

            wsReceiver.DevToolsProtocolEventReceived += (s, args) =>
            {
                string frameJson = args.ParameterObjectAsJson;
                DumpRawPayload("WS_FRAME", frameJson);
                ProcessIncomingData(frameJson);
            };

            var clockTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            clockTimer.Tick += (s, args) => _lblClock.Text = DateTime.Now.ToString("HH:mm:ss");
            clockTimer.Start();

            webView21.CoreWebView2.Navigate("https://catanuniverse.com/game/");
        }

        private void ArrangeLayout()
        {
            if (this.WindowState == FormWindowState.Minimized) return;

            int w = this.ClientSize.Width;
            int h = this.ClientSize.Height;
            if (w < 200 || h < 200) return;

            int pad = 6;
            int clockH = 26;

            // Links: WebView2 (58 % Breite, volle Höhe bis über die Uhr)
            // Links: WebView2 auf 65 % Breite vergrößern
            int webW = (int)(w * 0.65);
            int webH = h - clockH - pad;
            webView21.Bounds = new Rectangle(0, 0, webW, webH);

            if (_lblClock is not null)
            {
                _lblClock.Location = new Point(pad, webH + 3);
            }
            if (_btnZoomOut is not null && _lblZoom is not null && _btnZoomIn is not null)
            {
                int zx = pad + 100;
                int zy = webH + 2;
                _btnZoomOut.Location = new Point(zx, zy);
                _lblZoom.Location = new Point(zx + 30, zy);
                _btnZoomIn.Location = new Point(zx + 78, zy);
            }

            // Rechts oben: Emulations-View (56 % Höhe)
            int rightX = webW + pad;
            int rightW = w - rightX - pad;
            int boardH = (int)(h * 0.56);

            if (_boardView != null)
            {
                _boardView.Bounds = new Rectangle(rightX, pad, rightW, boardH);
            }

            // Rechts unten: TreeView links, Detail-TextBox + Raw-ListBox rechts
            int bottomY = boardH + pad * 2;
            int bottomH = h - bottomY - pad;
            if (bottomH > 40 && rightW > 100)
            {
                int treeW = (int)(rightW * 0.46);
                treeView1.Bounds = new Rectangle(rightX, bottomY, treeW, bottomH);

                int detailX = rightX + treeW + pad;
                int detailW = rightW - treeW - pad;
                int textH = (int)(bottomH * 0.70);
                int listY = bottomY + textH + pad;
                int listH = bottomH - textH - pad;

                textBox1.Bounds = new Rectangle(detailX, bottomY, detailW, textH);
                listBox1.Bounds = new Rectangle(detailX, listY, detailW, Math.Max(30, listH));
            }
        }

        private static bool TryExtractRobberMove(byte[] bytes, out int targetX, out int targetY)
        {
            targetX = 0;
            targetY = 0;

            // Signatur: SelectedPosition (Feld 2) -> posType == 0 (Face) -> asFacePos (Feld 2) -> X, Y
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

        private async void ProcessNakamaPostRequest(string cdpJson)
        {
            try
            {
                using var cdpDoc = JsonDocument.Parse(cdpJson);
                var root = cdpDoc.RootElement;
                var requestElem = root.GetProperty("request");

                string rawPostData = null;

                if (requestElem.TryGetProperty("postData", out var postDataElem))
                {
                    rawPostData = postDataElem.GetString();
                }
                else if (root.TryGetProperty("requestId", out var reqIdElem))
                {
                    string reqId = reqIdElem.GetString();
                    string postResult = await webView21.CoreWebView2.CallDevToolsProtocolMethodAsync(
                        "Network.getRequestPostData", $"{{\"requestId\":\"{reqId}\"}}");

                    using var postDoc = JsonDocument.Parse(postResult);
                    if (postDoc.RootElement.TryGetProperty("postData", out var pData))
                    {
                        rawPostData = pData.GetString();
                    }
                }

                if (string.IsNullOrEmpty(rawPostData)) return;
                LogToFile("---- ", rawPostData);

                string innerJson = JsonSerializer.Deserialize<string>(rawPostData);
                using var gameDoc = JsonDocument.Parse(innerJson);
                var gameRoot = gameDoc.RootElement;

                string actionText = "Eigene Aktion";
                if (gameRoot.TryGetProperty("GAME_ACTION_STATE", out var stElem))
                {
                    string stateBase64 = stElem.GetString();
                    if (TryDecodeGameAction(stateBase64, out string actionSummary))
                    {
                        actionText = actionSummary;
                    }
                }

                int myIdx = gameRoot.TryGetProperty("ACTION_OWNER_INDEX", out var p) ? p.GetInt32() : -1;
                string title = $"Sp. {myIdx} (Du): {actionText}";

                var options = new JsonSerializerOptions { WriteIndented = true };
                string prettyJson = JsonSerializer.Serialize(gameRoot, options);

                LogToFile(title, prettyJson);

                this.BeginInvoke((Action)(() =>
                {
                    treeView1.BeginUpdate();
                    string groupName = "EIGENE_AKTIONEN";
                    TreeNode groupNode = null;
                    foreach (TreeNode node in treeView1.Nodes)
                    {
                        if (node.Text.StartsWith(groupName)) { groupNode = node; break; }
                    }

                    if (groupNode == null) groupNode = treeView1.Nodes.Add(groupName);

                    string timeStamp = DateTime.Now.ToString("HH:mm:ss");
                    TreeNode actionNode = groupNode.Nodes.Add($"[{timeStamp}] {title}");
                    actionNode.Tag = prettyJson;

                    groupNode.Text = $"{groupName} ({groupNode.Nodes.Count})";
                    groupNode.Expand();
                    treeView1.EndUpdate();
                }));
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[[ProcessNakamaPostRequest]] {ex.Message}");
            }
        }

        private void ProcessIncomingData(string rawContent)
        {
            if (TryExtractSeed(rawContent, out int gameSeed) && gameSeed != _currentSeed)
            {
                _currentSeed = gameSeed;
                this.BeginInvoke((Action)(() =>
                {
                    _boardView.Tiles = CatanBoardGenerator.GenerateFromSeed(gameSeed);
                    _boardView.Invalidate();
                }));
            }

            var (eventKey, prettyJson) = ParseMessage(rawContent);

            if (_blacklist.Contains(eventKey)) return;

            this.BeginInvoke((Action)(() =>
            {
                treeView1.BeginUpdate();

                TreeNode groupNode = null;
                foreach (TreeNode node in treeView1.Nodes)
                {
                    if (node.Text.StartsWith(eventKey))
                    {
                        groupNode = node;
                        break;
                    }
                }

                if (groupNode == null)
                {
                    groupNode = treeView1.Nodes.Add(eventKey);
                }

                string timeStamp = DateTime.Now.ToString("HH:mm:ss");
                TreeNode childNode = groupNode.Nodes.Add(timeStamp);
                childNode.Tag = prettyJson;

                groupNode.Text = $"{eventKey} ({groupNode.Nodes.Count})";

                treeView1.EndUpdate();
            }));
        }

        private void DumpRawPayload(string source, string content)
        {
            if (string.IsNullOrEmpty(content) || content.Length < 500)
            {
                return;
            }

            try
            {
                string dumpDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dumps");
                Directory.CreateDirectory(dumpDir);

                string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
                string fileName = $"{timestamp}_{source}_{content.Length}.txt";
                string filePath = Path.Combine(dumpDir, fileName);

                File.WriteAllText(filePath, content);
            }
            catch { }
        }

        private async void CoreWebView2_WebResourceResponseReceived(object sender, CoreWebView2WebResourceResponseReceivedEventArgs e)
        {
            if (e.Response.StatusCode == 101)
            {
                string wsUrl = e.Request.Uri;
                this.BeginInvoke((Action)(() =>
                {
                    treeView1.Nodes.Add($"WEBSOCKET_OPENED: {wsUrl}");
                }));
                return;
            }

            if (!e.Request.Uri.Contains("catan")) return;

            try
            {
                var stream = await e.Response.GetContentAsync();
                if (stream == null) return;

                using (var reader = new StreamReader(stream))
                {
                    string rawContent = await reader.ReadToEndAsync();

                    if (TryExtractSeed(rawContent, out int gameSeed) && gameSeed != _currentSeed)
                    {
                        _currentSeed = gameSeed;
                        this.BeginInvoke((Action)(() =>
                        {
                            _boardView.Tiles = CatanBoardGenerator.GenerateFromSeed(gameSeed);
                            _boardView.Invalidate();
                        }));
                    }

                    if (rawContent.Contains("\"payload\""))
                    {
                        LogToFile("HTTP_RESP", "containsCatan");
                        this.BeginInvoke((Action)(() =>
                        {
                            listBox1.Items.Insert(0, rawContent);
                        }));
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[WebResourceResponseReceived] {ex.Message}");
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
                    string innerRaw = payloadDataElem.GetString();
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
            if (string.IsNullOrEmpty(rawText)) return false;

            if (rawText.IndexOf("seed", StringComparison.OrdinalIgnoreCase) < 0) return false;

            var match = System.Text.RegularExpressions.Regex.Match(
                rawText,
                @"\\*""seed\\*""\s*:\s*(-?\d+)",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);

            if (match.Success && int.TryParse(match.Groups[1].Value, out int foundSeed))
            {
                if (foundSeed != 0)
                {
                    seed = foundSeed;
                    Debug.WriteLine($"[[SEED GEFUNDEN]] Neuer Match-Seed: {seed}");
                    return true;
                }
            }
            return false;
        }

        private (string eventKey, string prettyJson) ParseInnerPayload(string jsonText)
        {
            try
            {
                using var doc = JsonDocument.Parse(jsonText);
                var root = doc.RootElement;

                // Fall 1: Nakama Notifications
                if (root.TryGetProperty("notifications", out var notifsElem) &&
                    notifsElem.TryGetProperty("notifications", out var listElem) &&
                    listElem.GetArrayLength() > 0)
                {
                    var firstNotif = listElem[0];
                    if (firstNotif.TryGetProperty("content", out var contentElem))
                    {
                        string innerContent = contentElem.GetString();
                        using var innerDoc = JsonDocument.Parse(innerContent);
                        var innerRoot = innerDoc.RootElement;

                        string extCode = innerRoot.TryGetProperty("extCode", out var code) ? code.GetString() : "NOTIFICATION";
                        if (innerRoot.TryGetProperty("data", out var dataElem) && dataElem.ValueKind == JsonValueKind.Object)
                        {
                            int ownerId = dataElem.TryGetProperty("actionOwnerId", out var ow) ? ow.GetInt32() : -1;
                            string stateBase64 = dataElem.TryGetProperty("gameActionState", out var st) ? st.GetString() : null;

                            if (TryDecodeGameAction(stateBase64, out string actionSummary))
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

                // Fall 2: Verschachtelter "payload"-String
                if (root.TryGetProperty("payload", out var payloadElem) && payloadElem.ValueKind == JsonValueKind.String)
                {
                    string unpacked = payloadElem.GetString();
                    using var innerDoc = JsonDocument.Parse(unpacked);

                    string key = "UNBEKANNT";
                    if (innerDoc.RootElement.TryGetProperty("eventKey", out var keyElem))
                    {
                        key = keyElem.GetString();
                    }

                    var opt = new JsonSerializerOptions { WriteIndented = true };
                    string formatted = JsonSerializer.Serialize(innerDoc.RootElement, opt);
                    LogToFile(key, formatted);
                    return (key, formatted);
                }

                // Fall 3: Flaches JSON ohne Hülle
                string directKey = "SYSTEM";
                if (root.TryGetProperty("eventKey", out var directKeyElem))
                {
                    directKey = directKeyElem.GetString();
                }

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

        private void listBox1_SelectedIndexChanged(object sender, EventArgs e)
        {
            textBox1.Text = listBox1.SelectedItem?.ToString() ?? string.Empty;
        }

        private bool TryDecodeGameAction(string base64, out string summary)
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

                for (int i = 0; i <= bytes.Length - 13; i++)
                {
                    if (bytes[i] == 0x08 &&
                        bytes[i + 1] == 0x00 && bytes[i + 2] == 0x00 && bytes[i + 3] == 0x00 && bytes[i + 4] == 0x02)
                    {
                        int d1 = (bytes[i + 5] << 24) | (bytes[i + 6] << 16) | (bytes[i + 7] << 8) | bytes[i + 8];
                        int d2 = (bytes[i + 9] << 24) | (bytes[i + 10] << 16) | (bytes[i + 11] << 8) | bytes[i + 12];

                        if (d1 >= 1 && d1 <= 6 && d2 >= 1 && d2 <= 6)
                        {
                            summary = $"🎲 WÜRFEL: {d1} + {d2} = {d1 + d2}";
                            return true;
                        }
                    }
                }

                if (actionId == 3) { summary = "🎲 Würfeln"; return true; }
                if (actionId == 14) { summary = "Zug läuft / Rohstoffe"; return true; }

                if (actionId == 6)
                {
                    if (TryExtractRobberMove(bytes, out int rx, out int ry))
                    {
                        summary = $"🥷 RÄUBER auf Feld ({rx}, {ry})";
                        _ = this.BeginInvoke(() => _boardView?.MoveRobberTo(rx, ry));
                        return true;
                    }
                    summary = "🥷 Räuber versetzen";
                    return true;
                }

                if (Enum.IsDefined(typeof(CatanGameActionId), actionId))
                {
                    summary = ((CatanGameActionId)actionId).ToString();
                }
                else
                {
                    summary = $"Aktion #{actionId}";
                }

                return true;
            }
            catch
            {
                return false;
            }
        }

        private void TreeView1_AfterSelect(object sender, TreeViewEventArgs e)
        {
            if (e.Node.Tag is string jsonContent)
            {
                textBox1.Text = jsonContent;
            }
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