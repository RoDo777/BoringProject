//=========================================================== 12:35:30 =
// Ja, die exakten ELO-Werte aller 4 Spieler sind direkt beim Matchstart (aus MatchFoundMessage)
// in p.Elo verfuegbar (bei KI-Bots steht dort 0 -> Anzeige "-").
// Unten ist die komplette Form1.cs inklusive der neuen ELO-Zeile + Trennlinie ganz oben in // ÜBERSICHT,
// sodass du nach Spielende direkt alles in einem Rutsch kopieren kannst.
// --- START Form1.cs ---

using System.Text;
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

        private Label _lblStatus;
        private CheckBox _chkAutoSync;
        private CheckBox _chkEdit;
        private TextBox _txtProtocol;
        private Button _btnCopyProtocol;
        private Button _btnCopyDump;
        private Button _btnRefreshProtocol;

        private bool _isUpdatingProtocolText = false;
        private readonly StringBuilder _actionDump = new StringBuilder();
        private int _actionDumpCount = 0;

        private int _currentSeed = 0;
        private int _currentColorSeed = 0;
        private List<string> _lastOrderedNames = new();

        private List<string> _currentHarbors = new();

        private sealed class PlayerTrack
        {
            public int Index;
            public string Name = "";
            public double Elo = 0;
            public int[] Res = new int[5]; // 0=Holz, 1=Lehm, 2=Schaf, 3=Weiz, 4=Erz
            public int TotalCards = 0;
            public int UnknownGained = 0;
            public bool HandUncertain = false;
            public int DevCardsInHand = 0;
            public List<string> OwnDevCards = new();
            public int KnightsPlayed = 0;
            public int StartSettlementsPlaced = 0;
            public int LongestRoadLen = 0;
            public int SettlementsCount = 0;
            public int CitiesCount = 0;
        }

        private sealed class BuildingRecord
        {
            public CatanBuilding Visual = null!;
            public (int x, int y)[] Hexes = Array.Empty<(int x, int y)>();
        }

        private static readonly string[] ResNames = { "Holz", "Lehm", "Schaf", "Weiz", "Erz" };

        private readonly Dictionary<int, PlayerTrack> _players = new();
        private readonly Dictionary<string, (int prefColor, int altColor, double elo)> _pendingColorPrefs = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<BuildingRecord> _buildingRecords = new();
        private readonly HashSet<string> _processedActionKeys = new();
        private int _myPlayerIndex = -1;
        private int _activePlayerIndex = -1;
        private int _longestRoadHolder = -1;
        private int _longestRoadBest = 4;
        private int _largestArmyHolder = -1;
        private int _largestArmyBest = 2;
        private string _lastDiceText = "-";
        private string _lastActionHint = "noch kein Zug";
        private string _activeTradeOffer = "";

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

        private void ChangeWebZoom(double delta) => SetWebZoom(webView21.ZoomFactor + delta);

        private void SetWebZoom(double targetZoom)
        {
            double clamped = Math.Clamp(Math.Round(targetZoom, 2), 0.50, 2.00);
            webView21.ZoomFactor = clamped;
            if (_lblZoom is not null) _lblZoom.Text = $"{Math.Round(clamped * 100)}%";
        }

        private async void Form1_Load(object sender, EventArgs e)
        {
            this.WindowState = FormWindowState.Maximized;

            webView21.Dock = DockStyle.None;
            treeView1.Dock = DockStyle.None;
            textBox1.Dock = DockStyle.None;
            listBox1.Dock = DockStyle.None;
            webView21.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            treeView1.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            textBox1.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            listBox1.Anchor = AnchorStyles.Top | AnchorStyles.Left;

            _boardView = new CatanBoardControl();
            this.Controls.Add(_boardView);
            _boardView.BringToFront();
            _boardView.LoadDemoBoard();

            InitCockpitControls();
            ResetMatchState(keepNames: false);
            UpdateHarborProtocolList(_boardView.Harbors);

            _lblClock = new Label
            {
                Text = DateTime.Now.ToString("HH:mm:ss"),
                Font = new Font("Consolas", 12, FontStyle.Bold),
                ForeColor = Color.DarkOrange,
                BackColor = Color.Black,
                AutoSize = true
            };

            _btnZoomOut = new Button { Text = "-", Size = new Size(28, 22), FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
            _lblZoom = new Label { Text = "100%", AutoSize = false, Size = new Size(46, 22), TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Consolas", 9.5f, FontStyle.Bold), Cursor = Cursors.Hand };
            _btnZoomIn = new Button { Text = "+", Size = new Size(28, 22), FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };

            _btnZoomOut.Click += (s, args) => ChangeWebZoom(-0.03);
            _btnZoomIn.Click += (s, args) => ChangeWebZoom(0.03);
            _lblZoom.Click += (s, args) => SetWebZoom(1.0);

            this.Controls.Add(_btnZoomOut);
            this.Controls.Add(_lblZoom);
            this.Controls.Add(_btnZoomIn);
            _btnZoomOut.BringToFront();
            _lblZoom.BringToFront();
            _btnZoomIn.BringToFront();

            this.Controls.Add(_lblClock);
            _lblClock.BringToFront();

            treeView1.AfterSelect += TreeView1_AfterSelect;
            textBox1.Multiline = true;
            textBox1.ScrollBars = ScrollBars.Vertical;
            textBox1.WordWrap = true;
            treeView1.Visible = false;
            textBox1.Visible = false;
            listBox1.Visible = false;

            this.Resize += (s, args) => ArrangeLayout();
            UpdateProtocolPreview(force: true);
            ArrangeLayout();

            await webView21.EnsureCoreWebView2Async(null);
            webView21.CoreWebView2.WebResourceResponseReceived += CoreWebView2_WebResourceResponseReceived;

            await webView21.CoreWebView2.CallDevToolsProtocolMethodAsync("Network.enable", "{}");

            var wsReceiver = webView21.CoreWebView2.GetDevToolsProtocolEventReceiver("Network.webSocketFrameReceived");
            var reqReceiver = webView21.CoreWebView2.GetDevToolsProtocolEventReceiver("Network.requestWillBeSent");

            reqReceiver.DevToolsProtocolEventReceived += (s, args) =>
            {
                string reqJson = args.ParameterObjectAsJson;
                if (reqJson.Contains("GAME_ACTION_V3") || reqJson.Contains("rpc") || reqJson.Contains("nakama") || reqJson.Contains("catan"))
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

        private void InitCockpitControls()
        {
            _lblStatus = new Label
            {
                AutoSize = false,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                ForeColor = Color.FromArgb(40, 40, 40),
                Text = "Seed: - | RÄUB: - | Wurf: -"
            };
            this.Controls.Add(_lblStatus);

            _chkEdit = new CheckBox { Text = "Edit", Checked = false, AutoSize = true, Font = new Font("Segoe UI", 8.5f) };
            _chkEdit.CheckedChanged += (s, e) =>
            {
                if (_txtProtocol is not null)
                {
                    _txtProtocol.ReadOnly = !_chkEdit.Checked;
                    _txtProtocol.BackColor = _chkEdit.Checked ? Color.White : Color.FromArgb(248, 249, 250);
                }
                if (_chkEdit.Checked && _chkAutoSync is not null) _chkAutoSync.Checked = false;
            };
            this.Controls.Add(_chkEdit);

            _chkAutoSync = new CheckBox { Text = "Auto-Sync", Checked = true, AutoSize = true, Font = new Font("Segoe UI", 8.5f) };
            this.Controls.Add(_chkAutoSync);

            _txtProtocol = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Both,
                WordWrap = false,
                AcceptsReturn = true,
                AcceptsTab = true,
                Font = new Font("Consolas", 8.75f),
                BackColor = Color.FromArgb(248, 249, 250)
            };
            this.Controls.Add(_txtProtocol);

            _btnCopyProtocol = new Button { Text = "Protokoll kopieren", Font = new Font("Segoe UI", 8.5f, FontStyle.Bold), Cursor = Cursors.Hand };
            _btnCopyProtocol.Click += (s, e) =>
            {
                if (!string.IsNullOrEmpty(_txtProtocol.Text))
                {
                    Clipboard.SetText(_txtProtocol.Text);
                    ShowTemporaryButtonText(_btnCopyProtocol, "Protokoll kopiert");
                }
            };
            this.Controls.Add(_btnCopyProtocol);

            _btnCopyDump = new Button { Text = "Action-Dump (0)", Font = new Font("Segoe UI", 8.5f), Cursor = Cursors.Hand };
            _btnCopyDump.Click += (s, e) =>
            {
                string dumpText = _actionDump.Length > 0 ? _actionDump.ToString() : "// Noch keine Live-Actions.";
                Clipboard.SetText(dumpText);
                ShowTemporaryButtonText(_btnCopyDump, "Dump kopiert");
            };
            this.Controls.Add(_btnCopyDump);

            _btnRefreshProtocol = new Button { Text = "Neu generieren", Font = new Font("Segoe UI", 8.5f), Cursor = Cursors.Hand };
            _btnRefreshProtocol.Click += (s, e) =>
            {
                _chkEdit.Checked = false;
                _chkAutoSync.Checked = true;
                UpdateProtocolPreview(force: true);
            };
            this.Controls.Add(_btnRefreshProtocol);
        }

        private void ShowTemporaryButtonText(Button btn, string tempText)
        {
            if (btn is null || btn.IsDisposed) return;
            string oldText = btn.Text;
            btn.Text = tempText;
            var t = new System.Windows.Forms.Timer { Interval = 1400 };
            t.Tick += (s, e) =>
            {
                t.Stop();
                t.Dispose();
                if (btn.IsDisposed) return;
                if (btn == _btnCopyDump) _btnCopyDump.Text = $"Action-Dump ({_actionDumpCount})";
                else btn.Text = oldText;
            };
            t.Start();
        }

        private void ArrangeLayout()
        {
            if (this.WindowState == FormWindowState.Minimized) return;

            int w = this.ClientSize.Width;
            int h = this.ClientSize.Height;
            if (w < 200 || h < 200) return;

            int pad = 6;
            int clockH = 26;

            int webW = (int)(w * 0.65);
            int webH = h - clockH - pad;
            webView21.Bounds = new Rectangle(0, 0, webW, webH);

            if (_lblClock is not null) _lblClock.Location = new Point(pad, webH + 3);
            if (_btnZoomOut is not null && _lblZoom is not null && _btnZoomIn is not null)
            {
                int zx = pad + 100;
                int zy = webH + 2;
                _btnZoomOut.Location = new Point(zx, zy);
                _lblZoom.Location = new Point(zx + 30, zy);
                _btnZoomIn.Location = new Point(zx + 78, zy);
            }

            int rightX = webW + pad;
            int rightW = w - rightX - pad;
            int boardH = Math.Max(200, (int)(h * 0.45));

            if (_boardView != null) _boardView.Bounds = new Rectangle(rightX, pad, rightW, boardH);

            treeView1.Visible = false;
            textBox1.Visible = false;
            listBox1.Visible = false;

            int bottomY = boardH + pad * 2;
            int bottomH = h - bottomY - pad;
            if (bottomH > 80 && rightW > 180 && _lblStatus is not null && _chkAutoSync is not null && _chkEdit is not null && _txtProtocol is not null)
            {
                int statusH = 20;
                int btnRowH = 28;

                _chkAutoSync.Location = new Point(rightX + rightW - _chkAutoSync.Width, bottomY);
                _chkEdit.Location = new Point(_chkAutoSync.Left - _chkEdit.Width - 8, bottomY);
                _lblStatus.Bounds = new Rectangle(rightX, bottomY + 1, Math.Max(80, _chkEdit.Left - rightX - 6), statusH);

                int txtY = bottomY + statusH + 4;
                int txtH = Math.Max(60, h - txtY - btnRowH - pad * 2);
                _txtProtocol.Bounds = new Rectangle(rightX, txtY, rightW, txtH);

                int btnY = _txtProtocol.Bottom + pad;
                int gap = 6;
                int btnW1 = Math.Min(150, (rightW - gap * 2) / 3 + 15);
                int btnW2 = Math.Min(155, (rightW - gap * 2) / 3 + 15);
                int btnW3 = Math.Max(85, rightW - btnW1 - btnW2 - gap * 2);

                _btnCopyProtocol.SetBounds(rightX, btnY, btnW1, btnRowH);
                _btnCopyDump.SetBounds(_btnCopyProtocol.Right + gap, btnY, btnW2, btnRowH);
                _btnRefreshProtocol.SetBounds(_btnCopyDump.Right + gap, btnY, btnW3, btnRowH);
            }
        }

        private void ResetMatchState(bool keepNames)
        {
            var oldNames = keepNames ? _players.ToDictionary(kv => kv.Key, kv => kv.Value.Name) : new Dictionary<int, string>();
            var oldElos = keepNames ? _players.ToDictionary(kv => kv.Key, kv => kv.Value.Elo) : new Dictionary<int, double>();

            _players.Clear();
            int count = oldNames.Count >= 3 ? oldNames.Count : 4;
            for (int i = 0; i < count; i++)
            {
                _players[i] = new PlayerTrack
                {
                    Index = i,
                    Name = oldNames.TryGetValue(i, out var n) && !string.IsNullOrWhiteSpace(n) ? n : $"Sp.{i}",
                    Elo = oldElos.TryGetValue(i, out var elo) ? elo : 0
                };
            }

            _buildingRecords.Clear();
            _processedActionKeys.Clear();
            _boardView?.Buildings.Clear();
            _boardView?.Roads.Clear();

            if (!keepNames)
            {
                _myPlayerIndex = -1;
                _lastOrderedNames.Clear();
            }
            _activePlayerIndex = -1;
            _longestRoadHolder = -1;
            _longestRoadBest = 4;
            _largestArmyHolder = -1;
            _largestArmyBest = 2;
            _lastDiceText = "-";
            _activeTradeOffer = "";
        }

        private PlayerTrack GetOrCreatePlayer(int playerId)
        {
            if (playerId < 0) playerId = 0;
            if (!_players.TryGetValue(playerId, out var p))
            {
                p = new PlayerTrack { Index = playerId, Name = $"Sp.{playerId}" };
                _players[playerId] = p;
            }
            return p;
        }

        private void UpdateHarborProtocolList(IEnumerable<CatanHarbor> harbors)
        {
            _currentHarbors.Clear();
            if (harbors is null) return;

            foreach (var h in harbors)
            {
                string resLabel = h.HarborType == "Generic"
                    ? "3:1(?)"
                    : $"2:1 {CatanBoardControl.ToProtocolResource(h.HarborType)}";
                string posLabel = CatanBoardControl.TryMapAxialToRowCol(h.LandX, h.LandY, out int r, out int c)
                    ? $"T({r}-{c})"
                    : $"({h.LandX},{h.LandY})";
                _currentHarbors.Add($"HAF: {resLabel,-9} an {posLabel}");
            }
        }

        private void ApplyMatchSeed(int gameSeed, string sourceTag)
        {
            _currentSeed = gameSeed;
            var (tiles, harbors) = CatanBoardGenerator.GenerateBoardFromSeed(gameSeed);
            AppendActionDumpLine($"[{sourceTag}] {gameSeed}");

            this.BeginInvoke((Action)(() =>
            {
                ResetMatchState(keepNames: true);
                _boardView.Tiles = tiles;
                _boardView.Harbors = harbors;
                _boardView.Invalidate();

                UpdateHarborProtocolList(harbors);
                if (_lastOrderedNames.Count >= 3)
                {
                    ApplyPlayerNamesAndColors(_lastOrderedNames);
                }
                _lastActionHint = $"Neues Brett (Seed {gameSeed})";
                UpdateProtocolPreview(force: false);
            }));
        }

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
                    specs[i] = (pref, isAi);

                    if (snapshot[i].Equals("sommerbreze", StringComparison.OrdinalIgnoreCase) ||
                        snapshot[i].Equals("Led Zeppelin 1965", StringComparison.OrdinalIgnoreCase))
                    {
                        _myPlayerIndex = i;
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

        private static int TerrainToResIndex(string terrainType) => terrainType switch
        {
            "Wood" => 0,
            "Clay" => 1,
            "Brick" => 1,
            "Sheep" => 2,
            "Wheat" => 3,
            "Ore" => 4,
            _ => -1
        };

        private void AddResource(PlayerTrack p, int resIdx, int count)
        {
            if (resIdx < 0 || resIdx > 4 || count <= 0) return;
            p.Res[resIdx] += count;
            p.TotalCards += count;
        }

        private void SpendResource(PlayerTrack p, int resIdx, int count)
        {
            if (resIdx < 0 || resIdx > 4 || count <= 0) return;
            p.TotalCards = Math.Max(0, p.TotalCards - count);
            if (p.Res[resIdx] >= count)
            {
                p.Res[resIdx] -= count;
            }
            else
            {
                int deficit = count - p.Res[resIdx];
                p.Res[resIdx] = 0;
                p.UnknownGained = Math.Max(0, p.UnknownGained - deficit);
            }
        }

        private void DistributeDiceIncome(int rollSum)
        {
            if (rollSum == 7 || _boardView?.Tiles is null) return;

            var activeTiles = _boardView.Tiles.Where(t => t.DiceNumber == rollSum && !t.HasRobber).ToList();
            if (activeTiles.Count == 0) return;

            foreach (var tile in activeTiles)
            {
                int resIdx = TerrainToResIndex(tile.TerrainType);
                if (resIdx < 0) continue;

                foreach (var rec in _buildingRecords)
                {
                    if (rec.Hexes.Any(h => h.x == tile.X && h.y == tile.Y))
                    {
                        var p = GetOrCreatePlayer(rec.Visual.PlayerId);
                        int amount = rec.Visual.IsCity ? 2 : 1;
                        AddResource(p, resIdx, amount);
                    }
                }
            }
        }

        private void RecalculateLongestRoads()
        {
            if (_boardView is null) return;

            foreach (var p in _players.Values) p.LongestRoadLen = ComputePlayerLongestRoad(p.Index);

            if (_longestRoadHolder >= 0 && _players.TryGetValue(_longestRoadHolder, out var curHolder))
            {
                _longestRoadBest = Math.Max(4, curHolder.LongestRoadLen);
                if (curHolder.LongestRoadLen < 5)
                {
                    _longestRoadHolder = -1;
                    _longestRoadBest = 4;
                }
            }

            int maxLen = _players.Values.Count > 0 ? _players.Values.Max(p => p.LongestRoadLen) : 0;
            if (maxLen >= 5 && maxLen > _longestRoadBest)
            {
                var leaders = _players.Values.Where(p => p.LongestRoadLen == maxLen).ToList();
                if (leaders.Count == 1)
                {
                    _longestRoadHolder = leaders[0].Index;
                    _longestRoadBest = maxLen;
                }
            }
        }

        private int ComputePlayerLongestRoad(int playerId)
        {
            var myRoads = _boardView.Roads.Where(r => r.PlayerId == playerId).ToList();
            if (myRoads.Count == 0) return 0;

            var opponentVertices = new HashSet<string>(
                _boardView.Buildings.Where(b => b.PlayerId != playerId && !string.IsNullOrEmpty(b.VertexKey)).Select(b => b.VertexKey));

            var adj = new Dictionary<string, List<(string to, int edgeIdx)>>();
            for (int i = 0; i < myRoads.Count; i++)
            {
                string v1 = myRoads[i].VertexKey1;
                string v2 = myRoads[i].VertexKey2;
                if (string.IsNullOrEmpty(v1) || string.IsNullOrEmpty(v2)) continue;

                if (!adj.TryGetValue(v1, out var l1)) { l1 = new List<(string, int)>(); adj[v1] = l1; }
                if (!adj.TryGetValue(v2, out var l2)) { l2 = new List<(string, int)>(); adj[v2] = l2; }
                l1.Add((v2, i));
                l2.Add((v1, i));
            }

            bool[] used = new bool[myRoads.Count];
            int best = 0;

            int Dfs(string node)
            {
                int localBest = 0;
                if (!adj.TryGetValue(node, out var edges)) return 0;

                foreach (var (next, eIdx) in edges)
                {
                    if (used[eIdx]) continue;
                    used[eIdx] = true;
                    int len = 1 + (opponentVertices.Contains(next) ? 0 : Dfs(next));
                    if (len > localBest) localBest = len;
                    used[eIdx] = false;
                }
                return localBest;
            }

            foreach (var startVertex in adj.Keys)
            {
                int len = Dfs(startVertex);
                if (len > best) best = len;
            }
            return best;
        }

        private int GetVisibleVictoryPoints(PlayerTrack p)
        {
            int sp = p.SettlementsCount + p.CitiesCount * 2;
            if (_longestRoadHolder == p.Index) sp += 2;
            if (_largestArmyHolder == p.Index) sp += 2;
            return sp;
        }

        private string GetShortPlayerLabel(int playerId)
        {
            string col = CatanBoardControl.GetPlayerColorName(playerId);
            if (playerId == _myPlayerIndex) return $"ICH({col})";
            if (_players.TryGetValue(playerId, out var p) && !string.IsNullOrWhiteSpace(p.Name) && p.Name != $"Sp.{playerId}")
            {
                string shortName = p.Name.Length > 10 ? p.Name.Substring(0, 10) : p.Name;
                return $"{col}/{shortName}";
            }
            return col;
        }

        private string CalculateIncomeStats()
        {
            if (_boardView?.Tiles == null || _boardView.Tiles.Count == 0) return "Kein Brett";

            double[] diceProb = { 0, 0, 1.0, 2.0, 3.0, 4.0, 5.0, 6.0, 5.0, 4.0, 3.0, 2.0, 1.0 };
            var stats = new Dictionary<int, double>();

            foreach (var tile in _boardView.Tiles)
            {
                if (tile.DiceNumber <= 0 || tile.HasRobber) continue;
                double weight = diceProb[tile.DiceNumber];
                int resIdx = TerrainToResIndex(tile.TerrainType);
                if (resIdx < 0) continue;

                foreach (var rec in _buildingRecords)
                {
                    if (rec.Hexes.Any(h => h.x == tile.X && h.y == tile.Y))
                    {
                        int pId = rec.Visual.PlayerId;
                        double income = rec.Visual.IsCity ? 2.0 * weight : 1.0 * weight;
                        stats[pId] = stats.GetValueOrDefault(pId) + income;
                    }
                }
            }

            var parts = new List<string>();
            foreach (var kv in stats.OrderBy(x => x.Key))
            {
                parts.Add($"{GetShortPlayerLabel(kv.Key)}: {Math.Round(kv.Value / 36.0 * 100, 1)}%");
            }

            return parts.Count > 0 ? string.Join(" | ", parts) : "Keine Erträge";
        }

        private void AppendActionDumpLine(string line)
        {
            if (_actionDumpCount >= 800) return;

            Action update = () =>
            {
                if (_actionDumpCount >= 800) return;
                _actionDumpCount++;
                _actionDump.AppendLine($"[{DateTime.Now:HH:mm:ss}] {line}");
                if (_btnCopyDump is not null && !_btnCopyDump.IsDisposed && !_btnCopyDump.Text.StartsWith("Dump"))
                {
                    _btnCopyDump.Text = $"Action-Dump ({_actionDumpCount})";
                }
            };

            if (this.InvokeRequired) this.BeginInvoke(update);
            else update();
        }

        private void UpdateProtocolPreview(bool force)
        {
            if (_txtProtocol is null || _txtProtocol.IsDisposed) return;

            string robberText = GetRobberProtocolCoord();
            if (_lblStatus is not null && !_lblStatus.IsDisposed)
            {
                _lblStatus.Text = $"Seed: {(_currentSeed == 0 ? "-" : _currentSeed.ToString())} | RÄUB: {robberText} | Wurf: {_lastDiceText} | {_lastActionHint}";
            }

            if (!force && _chkAutoSync is not null && !_chkAutoSync.Checked) return;

            _isUpdatingProtocolText = true;
            try { _txtProtocol.Text = BuildProtocolText(robberText); }
            finally { _isUpdatingProtocolText = false; }
        }

        private string GetRobberProtocolCoord()
        {
            if (_boardView?.Tiles is null) return "T(3-3)";
            var rTile = _boardView.Tiles.FirstOrDefault(t => t.HasRobber)
                ?? _boardView.Tiles.FirstOrDefault(t => t.TerrainType == "Desert");

            if (rTile != null && CatanBoardControl.TryMapAxialToRowCol(rTile.X, rTile.Y, out int row, out int col))
            {
                return $"T({row}-{col})";
            }
            return "T(3-3)";
        }

        private string BuildProtocolText(string robberCoord)
        {
            var sb = new StringBuilder();
            var orderedPlayers = _players.Values.OrderBy(p => p.Index).ToList();

            int maxRoadAny = orderedPlayers.Count > 0 ? orderedPlayers.Max(p => p.LongestRoadLen) : 0;
            int maxKnightAny = orderedPlayers.Count > 0 ? orderedPlayers.Max(p => p.KnightsPlayed) : 0;

            string ColHeader(PlayerTrack p)
            {
                string tag = p.Index == _myPlayerIndex
                    ? $"ICH({CatanBoardControl.GetPlayerColorName(p.Index)})"
                    : CatanBoardControl.GetPlayerColorName(p.Index);
                return tag.Length > 10 ? tag.Substring(0, 10) : tag;
            }

            string RankCell(PlayerTrack p)
            {
                int sp = GetVisibleVictoryPoints(p);
                int rank = 1 + orderedPlayers.Count(o => {
                    int oSp = GetVisibleVictoryPoints(o);
                    if (oSp != sp) return oSp > sp;
                    return o.Index < p.Index;
                });

                if (rank == 1 && sp > 0) return $"**1.({sp})";
                if (rank == 2 && sp > 0) return $"*2.({sp})";
                return $"{rank}.({sp})";
            }

            string RoadCell(PlayerTrack p)
            {
                if (_longestRoadHolder == p.Index) return $"{p.LongestRoadLen} ***";
                if (p.LongestRoadLen > 0 && p.LongestRoadLen == maxRoadAny) return $"{p.LongestRoadLen} *";
                return $"{p.LongestRoadLen}";
            }

            string KnightCell(PlayerTrack p)
            {
                if (_largestArmyHolder == p.Index) return $"{p.KnightsPlayed} ***";
                if (p.KnightsPlayed > 0 && p.KnightsPlayed == maxKnightAny) return $"{p.KnightsPlayed} *";
                return $"{p.KnightsPlayed}";
            }

            const int colW = 11;
            string FormatRow(string label, Func<PlayerTrack, string> cellFunc)
            {
                var line = new StringBuilder();
                line.Append(label.PadRight(18));
                foreach (var p in orderedPlayers) line.Append("| ").Append(cellFunc(p).PadRight(colW));
                return line.ToString().TrimEnd();
            }

            string dividerLine = new string('-', 18) + string.Concat(orderedPlayers.Select(_ => "+" + new string('-', colW + 1)));

            sb.AppendLine("// ÜBERSICHT");
            sb.AppendLine(FormatRow("ELO", p => p.Elo > 0 ? $"{Math.Round(p.Elo)}" : "-"));
            sb.AppendLine(dividerLine);
            sb.AppendLine(FormatRow("Spieler", ColHeader));
            sb.AppendLine(FormatRow("Platz", RankCell));
            sb.AppendLine(FormatRow("Ressourc.a.Hand", p => p.HandUncertain ? $"{p.TotalCards}*" : $"{p.TotalCards}"));
            sb.AppendLine(FormatRow("DevCards a.Hand", p => $"{p.DevCardsInHand}"));
            sb.AppendLine(dividerLine);
            sb.AppendLine(FormatRow("Längste Straße", RoadCell));
            sb.AppendLine(FormatRow("Gespielte Ritter", KnightCell));
            sb.AppendLine();

            sb.AppendLine("// BRETT");
            for (int row = 1; row <= 5; row++)
            {
                int targetY = row - 3;
                var rowTiles = _boardView.Tiles.Where(t => t.Y == targetY).OrderBy(t => t.X).ToList();
                var parts = new List<string>();
                foreach (var t in rowTiles)
                {
                    if (CatanBoardControl.TryMapAxialToRowCol(t.X, t.Y, out int r, out int c))
                    {
                        string resName = CatanBoardControl.ToProtocolResource(t.TerrainType);
                        if (t.TerrainType == "Desert") parts.Add($"T({r}-{c} {resName})");
                        else parts.Add($"T({r}-{c} {resName}-{t.DiceNumber})");
                    }
                }
                sb.AppendLine($"R{row}: {string.Join(" ", parts)}");
            }

            int cWood = _boardView.Tiles.Count(t => t.TerrainType == "Wood");
            int cSheep = _boardView.Tiles.Count(t => t.TerrainType == "Sheep");
            int cWheat = _boardView.Tiles.Count(t => t.TerrainType == "Wheat");
            int cClay = _boardView.Tiles.Count(t => t.TerrainType == "Clay");
            int cOre = _boardView.Tiles.Count(t => t.TerrainType == "Ore");
            int cDesert = _boardView.Tiles.Count(t => t.TerrainType == "Desert");
            bool checksumOk = (cWood == 4 && cSheep == 4 && cWheat == 4 && cClay == 3 && cOre == 3 && cDesert == 1);
            sb.AppendLine($"// PRÜFSUMME: {(checksumOk ? "OK" : "ABWEICHUNG")} (Holz:{cWood} Schaf:{cSheep} Weiz:{cWheat} Lehm:{cClay} Erz:{cOre} Wüst:{cDesert})");
            sb.AppendLine();

            sb.AppendLine("// HÄFEN");
            if (_currentHarbors.Count > 0) sb.AppendLine(string.Join("\n", _currentHarbors));
            else sb.AppendLine("HAF: ?");
            sb.AppendLine();

            sb.AppendLine("// SPIELER");
            foreach (var p in orderedPlayers)
            {
                string role = p.Index == _myPlayerIndex ? "ICH" : "GEG";
                string col = CatanBoardControl.GetPlayerColorName(p.Index);
                int sp = GetVisibleVictoryPoints(p);
                string handDetail = FormatHandBreakdown(p);
                string eloTag = p.Elo > 0 ? $" ({Math.Round(p.Elo)} ELO)" : "";

                if (p.Index == _myPlayerIndex)
                {
                    string devDetail = p.OwnDevCards.Count > 0 ? string.Join(", ", p.OwnDevCards) + ", " : "";
                    sb.AppendLine($"SPLR: {role} {col} [{p.Name}{eloTag}] (Pos {p.Index + 1}, {sp} SP) | Hand: {p.TotalCards} ({handDetail}) | Entw: {p.DevCardsInHand} ({devDetail}Ritter: {p.KnightsPlayed})");
                }
                else
                {
                    sb.AppendLine($"SPLR: {role} {col} [{p.Name}{eloTag}] (Pos {p.Index + 1}, {sp} SP) | Hand: {p.TotalCards} ({handDetail}) | Entw: {p.DevCardsInHand} (Ritter: {p.KnightsPlayed})");
                }
            }
            sb.AppendLine();

            sb.AppendLine("// STATISTIK (ERTRAG / WURF)");
            sb.AppendLine(CalculateIncomeStats());
            sb.AppendLine();

            sb.AppendLine("// STAND");
            sb.AppendLine($"RÄUB: {robberCoord}");
            foreach (var p in orderedPlayers)
            {
                string col = CatanBoardControl.GetPlayerColorName(p.Index);
                var sieds = _boardView.Buildings.Where(b => b.PlayerId == p.Index && !b.IsCity).Select(b => b.ProtocolLabel).ToList();
                var stdts = _boardView.Buildings.Where(b => b.PlayerId == p.Index && b.IsCity).Select(b => b.ProtocolLabel).ToList();
                var strs = _boardView.Roads.Where(r => r.PlayerId == p.Index).Select(r => r.ProtocolLabel).ToList();

                if (sieds.Count > 0) sb.AppendLine($"SIED: {col} {string.Join(", ", sieds)}");
                if (stdts.Count > 0) sb.AppendLine($"STDT: {col} {string.Join(", ", stdts)}");
                if (strs.Count > 0) sb.AppendLine($"STR:  {col} {string.Join(", ", strs)}");
            }
            sb.AppendLine();

            sb.AppendLine($"// STATUS [{DateTime.Now:HH:mm:ss}]");
            string activeLabel = _activePlayerIndex >= 0 ? GetShortPlayerLabel(_activePlayerIndex) : "?";
            sb.AppendLine($"AM-ZUG: {activeLabel} -> {_lastActionHint} (Letzter Wurf: {_lastDiceText})");
            if (!string.IsNullOrEmpty(_activeTradeOffer)) sb.AppendLine($"HANDEL: {_activeTradeOffer}");

            return sb.ToString();
        }

        private static string FormatHandBreakdown(PlayerTrack p)
        {
            var parts = new List<string>();
            int knownSum = 0;
            for (int i = 0; i < 5; i++)
            {
                if (p.Res[i] > 0)
                {
                    parts.Add($"{p.Res[i]} {ResNames[i]}");
                    knownSum += p.Res[i];
                }
            }

            int diff = p.TotalCards - knownSum;
            if (diff > 0) parts.Add($"{diff}?");
            else if (diff < 0 || p.HandUncertain) parts.Add("~unsicher");

            return parts.Count > 0 ? string.Join(", ", parts) : "-";
        }

        private static int ReadInt32BE(byte[] b, int offset) => (b[offset] << 24) | (b[offset + 1] << 16) | (b[offset + 2] << 8) | b[offset + 3];

        private static int TryExtractStepNumber(byte[] bytes)
        {
            int start = Math.Max(0, bytes.Length - 24);
            for (int i = bytes.Length - 7; i >= start; i--)
            {
                if (bytes[i] == 0x08 && bytes[i + 1] == 0x00 && bytes[i + 2] == 0x17) return ReadInt32BE(bytes, i + 3);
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
                        if (_myPlayerIndex < 0) { _myPlayerIndex = myIdx; GetOrCreatePlayer(myIdx); UpdateProtocolPreview(force: false); }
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
                    if (rawContent.Length > 250000) return;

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

                    if (rawContent.Contains("ACCOUNT_GET_DETAILS") || rawContent.Contains("leaderboard") || rawContent.Contains("PLAYER_ELO"))
                    {
                        LogToFile("HTTP_RESPONSE_BODY", rawContent);
                    }
                }
            }
            catch { }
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

        private void listBox1_SelectedIndexChanged(object sender, EventArgs e) => textBox1.Text = listBox1.SelectedItem?.ToString() ?? string.Empty;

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

                string enumName = Enum.IsDefined(typeof(CatanGameActionId), actionId) ? ((CatanGameActionId)actionId).ToString() : $"Action_{actionId}";
                int stepNo = TryExtractStepNumber(bytes);

                int tailStart = Math.Max(0, bytes.Length - 96);
                string hexTail = BitConverter.ToString(bytes, tailStart, bytes.Length - tailStart);
                AppendActionDumpLine($"[{source} Sp={ownerIndex} Id={actionId}({enumName}) Step={stepNo}] {hexTail}");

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

        private void TreeView1_AfterSelect(object sender, TreeViewEventArgs e) => textBox1.Text = e.Node.Tag?.ToString() ?? string.Empty;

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

// --- END Form1.cs ---
//======================================================================