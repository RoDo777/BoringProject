//=========================================================== 17:12 21:02 =
// Datei 2 von 2: Form1.cs (1-Klick-Copy direkt kompilierbar)
// Neu enthalten:
// - SyncBoardPlayerHuds() in UpdateProtocolPreview(): uebertraegt Rang (1, 2, 2, 4), MyPlayerId und alle 5 Ressourcen-Zaehler live in die 4 Eck-Boxen auf der Analyse-Insel
// - Alle bisherigen Features (ELO-Delta, 30s-Timer, Startspieler, BOT, Haefen, 8+2 SP) vollstaendig erhalten
// Direkt mit Copy -> Strg + A -> Strg + V in Form1.cs einfuegen und mit F5 testen.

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
            this.Text = "Catan Universe Inspector & Dashboard";
            this.Size = new Size(1600, 920);
            this.MinimumSize = new Size(1200, 750);

            var bottomScreen = Screen.AllScreens.OrderByDescending(s => s.Bounds.Top).First(); /// <= NEUER BLOCK START
            this.StartPosition = FormStartPosition.Manual;
            this.Location = bottomScreen.WorkingArea.Location;
            this.WindowState = FormWindowState.Maximized;                                      /// <= NEUER BLOCK ENDE

            this.BackColor = Color.FromArgb(24, 24, 28);
        }

        private readonly HashSet<string> _blacklist = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "BLACKLIST_GET_BLOCKED_PLAYERS",
            "ANALYTICS_EVENT",
            "HEARTBEAT"
        };

        private sealed class PlayerTrack
        {
            public int Index;
            public string Name = "";
            public double Elo = 0;
            public double EloDelta = double.NaN;
            public bool IsBot = false;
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
            public int PlayerId;
            public bool IsCity;
            public (int x, int y)[] Hexes = Array.Empty<(int, int)>();
            public string VertexKey = "";
            public string Label = "";
        }

        private readonly Dictionary<int, PlayerTrack> _players = new();
        private readonly Dictionary<string, BuildingRecord> _buildingRecords = new();
        private readonly Dictionary<string, (int prefColor, int altColor, double elo)> _pendingColorPrefs = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _lastOrderedNames = new();
        private readonly HashSet<string> _processedActionKeys = new();

        private int _currentSeed = 0;
        private int _currentColorSeed = 0;
        private int _myPlayerIndex = -1;
        private int _activePlayerIndex = -1;
        private int _startPlayerIndex = -1;
        private int _longestRoadHolder = -1;
        private int _longestRoadBest = 4;
        private int _largestArmyHolder = -1;
        private int _largestArmyBest = 2;
        private string _lastDiceText = "-";
        private string _lastActionHint = "noch kein Zug";
        private string _activeTradeOffer = "";

        private System.Windows.Forms.Timer? _turnTimer;
        private DateTime _turnDeadlineUtc = DateTime.MinValue;
        private int _lastDrawnCountdown = -1;

        private readonly string _logFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, $"catan_log_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
        private readonly object _fileLock = new object();
        private readonly StringBuilder _actionDump = new StringBuilder();
        private int _actionDumpCount = 0;

        private CatanBoardControl _boardView = null!;
        private Label _lblClock = null!;
        private Button _btnZoomOut = null!;
        private Label _lblZoom = null!;
        private Button _btnZoomIn = null!;
        private Label _lblQuickStatus = null!;
        private Button _btnCopyProtocol = null!;
        private Button _btnCopyDump = null!;
        private Button _btnRefreshProtocol = null!;
        private TextBox _txtProtocol = null!;
        private DateTime _lastProtocolUpdate = DateTime.MinValue;
        private readonly List<string> _harborProtocolLines = new();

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

        private void AppendActionDumpLine(string line)
        {
            if (_actionDumpCount >= 800) return;

            Action update = () =>
            {
                if (_actionDumpCount >= 800) return;
                _actionDumpCount++;
                _actionDump.AppendLine($"[{DateTime.Now:HH:mm:ss}] {line}");
            };

            if (this.InvokeRequired) this.BeginInvoke(update);
            else update();
        }

        private async void Form1_Load(object sender, EventArgs e)
        {
            this.WindowState = FormWindowState.Maximized;

            _boardView = new CatanBoardControl();
            this.Controls.Add(_boardView);
            _boardView.BringToFront();

            InitCockpitControls();
            ResetMatchState(keepNames: false);
            _boardView.LoadDemoBoard();
            UpdateHarborProtocolList();

            treeView1.Visible = false;
            textBox1.Visible = false;
            listBox1.Visible = false;

            _lblClock = new Label
            {
                Text = DateTime.Now.ToString("HH:mm:ss"),
                Font = new Font("Consolas", 12, FontStyle.Bold),
                ForeColor = Color.DarkOrange,
                BackColor = Color.Black,
                AutoSize = true
            };
            this.Controls.Add(_lblClock);
            _lblClock.BringToFront();

            _btnZoomOut = new Button { Text = "-", Size = new Size(30, 26), Font = new Font("Consolas", 11, FontStyle.Bold) };
            _lblZoom = new Label { Text = "100%", AutoSize = false, Size = new Size(48, 26), TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Consolas", 9.5f, FontStyle.Bold) };
            _btnZoomIn = new Button { Text = "+", Size = new Size(30, 26), Font = new Font("Consolas", 11, FontStyle.Bold) };

            _btnZoomOut.Click += (s, args) => ChangeWebZoom(-0.03);
            _btnZoomIn.Click += (s, args) => ChangeWebZoom(+0.03);
            _lblZoom.Click += (s, args) => SetWebZoom(1.0);

            this.Controls.Add(_btnZoomOut);
            this.Controls.Add(_lblZoom);
            this.Controls.Add(_btnZoomIn);
            _btnZoomOut.BringToFront();
            _lblZoom.BringToFront();
            _btnZoomIn.BringToFront();

            this.Resize += (s, args) => ArrangeLayout();
            ArrangeLayout();
            UpdateProtocolPreview(force: true);

            await webView21.EnsureCoreWebView2Async(null);
            webView21.CoreWebView2.WebResourceResponseReceived += CoreWebView2_WebResourceResponseReceived;
            webView21.ZoomFactorChanged += (s, args) =>
            {
                if (_lblZoom != null && !_lblZoom.IsDisposed)
                    _lblZoom.Text = $"{Math.Round(webView21.ZoomFactor * 100)}%";
            };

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

            _turnTimer = new System.Windows.Forms.Timer { Interval = 125 };
            _turnTimer.Tick += (s, args) => UpdateTurnCountdownTick();

            webView21.CoreWebView2.Navigate("https://catanuniverse.com/game/");
        }

        private void InitCockpitControls()
        {
            _lblQuickStatus = new Label
            {
                Text = "Warte auf Spielstart...",
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                ForeColor = Color.FromArgb(30, 30, 30),
                BackColor = Color.FromArgb(245, 245, 245),
                AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleLeft
            };

            _btnCopyProtocol = new Button
            {
                Text = "Für KI kopieren",
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                BackColor = Color.FromArgb(35, 130, 70),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            _btnCopyProtocol.FlatAppearance.BorderSize = 0;
            _btnCopyProtocol.Click += (s, e) =>
            {
                string proto = BuildProtocolText();
                _txtProtocol.Text = proto;
                Clipboard.SetText(proto);
                _btnCopyProtocol.Text = "Kopiert";
                var t = new System.Windows.Forms.Timer { Interval = 1200 };
                t.Tick += (s2, e2) => { _btnCopyProtocol.Text = "Für KI kopieren"; t.Stop(); t.Dispose(); };
                t.Start();
            };

            _btnCopyDump = new Button
            {
                Text = "Action-Dump",
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                BackColor = Color.FromArgb(75, 95, 125),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            _btnCopyDump.FlatAppearance.BorderSize = 0;
            _btnCopyDump.Click += (s, e) =>
            {
                //string dump = _actionDump.Length > 0 ? _actionDump.ToString() : "Noch keine Aktionen aufgezeichnet.";
                //Clipboard.SetText(dump);
                //_btnCopyDump.Text = "Dump kopiert";

                string dump;                                                                          /// <= NEUER BLOCK START
                if (_actionDump.Length == 0)
                {
                    dump = "Noch keine Aktionen aufgezeichnet.";
                }
                else if (Control.ModifierKeys.HasFlag(Keys.Shift))
                {
                    dump = _actionDump.ToString();
                }
                else
                {
                    var allLines = _actionDump.ToString().Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
                    dump = string.Join(Environment.NewLine, allLines.Skip(Math.Max(0, allLines.Length - 20)));
                }
                Clipboard.SetText(dump);
                _btnCopyDump.Text = Control.ModifierKeys.HasFlag(Keys.Shift) ? "Alles kopiert" : "Mini (20)"; /// <= NEUER BLOCK ENDE

                var t = new System.Windows.Forms.Timer { Interval = 1200 };
                t.Tick += (s2, e2) => { _btnCopyDump.Text = "Action-Dump"; t.Stop(); t.Dispose(); };
                t.Start();
            };

            _btnRefreshProtocol = new Button
            {
                Text = "Sync",
                Font = new Font("Segoe UI", 8.5f, FontStyle.Regular)
            };
            _btnRefreshProtocol.Click += (s, e) => UpdateProtocolPreview(force: true);

            _txtProtocol = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Both,
                WordWrap = false,
                Font = new Font("Consolas", 8.5f, FontStyle.Regular),
                BackColor = Color.FromArgb(250, 250, 250),
                ForeColor = Color.FromArgb(25, 25, 25)
            };

            this.Controls.Add(_lblQuickStatus);
            this.Controls.Add(_btnCopyProtocol);
            this.Controls.Add(_btnCopyDump);
            this.Controls.Add(_btnRefreshProtocol);
            this.Controls.Add(_txtProtocol);
        }

        private void ArrangeLayout()
        {
            if (_boardView == null) return;

            int margin = 6;
            int footerH = 32;
            int clientW = this.ClientSize.Width;
            int clientH = this.ClientSize.Height;

            if (clientW < 400 || clientH < 300) return;

            int leftW = (int)(clientW * 0.65);
            int rightX = leftW + margin;
            int rightW = clientW - rightX - margin;

            webView21.Bounds = new Rectangle(margin, margin, leftW - margin, clientH - footerH - margin);

            if (_lblClock != null)
            {
                _lblClock.Location = new Point(margin, webView21.Bottom + 4);
                int zoomX = _lblClock.Right + 16;
                int zoomY = webView21.Bottom + 2;
                if (_btnZoomOut != null) _btnZoomOut.Location = new Point(zoomX, zoomY);
                if (_lblZoom != null) _lblZoom.Location = new Point(zoomX + 32, zoomY);
                if (_btnZoomIn != null) _btnZoomIn.Location = new Point(zoomX + 82, zoomY);
            }

            int boardH = (int)((clientH - margin * 2) * 0.45);
            _boardView.Bounds = new Rectangle(rightX, margin, rightW, boardH);

            int barY = _boardView.Bottom + margin;
            int barH = 30;
            int btnCopyW = 128;
            int btnDumpW = 94;
            int btnSyncW = 54;

            _btnRefreshProtocol.Bounds = new Rectangle(rightX + rightW - btnSyncW, barY, btnSyncW, barH);
            _btnCopyDump.Bounds = new Rectangle(_btnRefreshProtocol.Left - 4 - btnDumpW, barY, btnDumpW, barH);
            _btnCopyProtocol.Bounds = new Rectangle(_btnCopyDump.Left - 4 - btnCopyW, barY, btnCopyW, barH);
            _lblQuickStatus.Bounds = new Rectangle(rightX, barY, Math.Max(60, _btnCopyProtocol.Left - rightX - 6), barH);

            int protoY = barY + barH + margin;
            int protoH = Math.Max(120, clientH - protoY - margin);
            _txtProtocol.Bounds = new Rectangle(rightX, protoY, rightW, protoH);
        }

        private void ChangeWebZoom(double delta) => SetWebZoom(webView21.ZoomFactor + delta);

        private void SetWebZoom(double targetZoom)
        {
            double clamped = Math.Clamp(Math.Round(targetZoom, 2), 0.50, 2.00);
            webView21.ZoomFactor = clamped;
            if (_lblZoom != null) _lblZoom.Text = $"{Math.Round(clamped * 100)}%";
        }

        private void ApplyMatchSeed(int gameSeed, string source)
        {
            _currentSeed = gameSeed;
            AppendActionDumpLine($"[{source}] {gameSeed}");
            var (realIsland, realHarbors) = CatanBoardGenerator.GenerateBoardFromSeed(gameSeed);
            this.BeginInvoke((Action)(() =>
            {
                ResetMatchState(keepNames: true);
                _boardView.Tiles = realIsland;
                _boardView.Harbors = realHarbors;
                _boardView.Invalidate();
                UpdateHarborProtocolList();
                if (_lastOrderedNames.Count >= 3) ApplyPlayerNamesAndColors(_lastOrderedNames);
                UpdateProtocolPreview(force: true);
            }));
        }

        private void ResetMatchState(bool keepNames)
        {
            var oldNames = keepNames ? _players.ToDictionary(kv => kv.Key, kv => kv.Value.Name) : new Dictionary<int, string>();
            var oldElos = keepNames ? _players.ToDictionary(kv => kv.Key, kv => kv.Value.Elo) : new Dictionary<int, double>();
            var oldBots = keepNames ? _players.ToDictionary(kv => kv.Key, kv => kv.Value.IsBot) : new Dictionary<int, bool>();

            _players.Clear();
            int count = oldNames.Count >= 3 ? oldNames.Count : 4;
            for (int i = 0; i < count; i++)
            {
                _players[i] = new PlayerTrack
                {
                    Index = i,
                    Name = oldNames.TryGetValue(i, out var n) && !string.IsNullOrWhiteSpace(n) ? n : $"Sp.{i}",
                    Elo = oldElos.TryGetValue(i, out var elo) ? elo : 0,
                    IsBot = oldBots.TryGetValue(i, out var b) && b
                };
            }

            _buildingRecords.Clear();
            _processedActionKeys.Clear();
            _boardView?.ResetPieces();

            if (!keepNames)
            {
                _myPlayerIndex = -1;
                _startPlayerIndex = -1;
                _lastOrderedNames.Clear();
            }
            _activePlayerIndex = -1;
            _longestRoadHolder = -1;
            _longestRoadBest = 4;
            _largestArmyHolder = -1;
            _largestArmyBest = 2;
            _lastDiceText = "-";
            _activeTradeOffer = "";
            StopMyTurnTimer();
        }

        private void StartMyTurnTimer(int seconds = 30)
        {
            _turnDeadlineUtc = DateTime.UtcNow.AddSeconds(seconds);
            _lastDrawnCountdown = seconds;
            if (_boardView != null)
            {
                _boardView.TurnCountdownSeconds = seconds;
                _boardView.TurnCountdownVisible = true;
                _boardView.Invalidate();
            }
            _turnTimer?.Start();
        }

        private void StopMyTurnTimer()
        {
            _turnTimer?.Stop();
            _turnDeadlineUtc = DateTime.MinValue;
            _lastDrawnCountdown = -1;
            if (_boardView != null && _boardView.TurnCountdownSeconds >= 0)
            {
                _boardView.TurnCountdownSeconds = -1;
                _boardView.TurnCountdownVisible = true;
                _boardView.Invalidate();
            }
        }

        private void UpdateTurnCountdownTick()
        {
            double rem = (_turnDeadlineUtc - DateTime.UtcNow).TotalSeconds;
            if (rem <= 0)
            {
                StopMyTurnTimer();
                return;
            }

            int sec = (int)Math.Ceiling(rem);
            if (sec <= 5)
            {
                if (_boardView != null)
                {
                    _boardView.TurnCountdownSeconds = sec;
                    _boardView.TurnCountdownVisible = !_boardView.TurnCountdownVisible;
                    _boardView.Invalidate();
                }
                _lastDrawnCountdown = sec;
            }
            else if (sec != _lastDrawnCountdown)
            {
                _lastDrawnCountdown = sec;
                if (_boardView != null)
                {
                    _boardView.TurnCountdownSeconds = sec;
                    _boardView.TurnCountdownVisible = true;
                    _boardView.Invalidate();
                }
            }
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

        private string GetShortPlayerLabel(int playerId)
        {
            string col = CatanBoardControl.GetPlayerColorName(playerId);
            if (playerId == _myPlayerIndex) return $"ICH({col})";
            if (_players.TryGetValue(playerId, out var p) && p.IsBot) return $"BOT({col})";
            return col;
        }

        private CatanHexTile? GetBaseTileAt(int x, int y)
        {
            return _boardView?.Tiles?.FirstOrDefault(t => t.X == x && t.Y == y);
        }

        private void UpdateHarborProtocolList()
        {
            _harborProtocolLines.Clear();
            if (_boardView?.Harbors == null) return;

            foreach (var h in _boardView.Harbors)
            {
                if (!CatanBoardControl.TryMapAxialToRowCol(h.LandX, h.LandY, out int row, out int col)) continue;
                string typeText = h.HarborType == "Generic"
                    ? "3:1(?)   "
                    : $"2:1 {CatanBoardControl.ToProtocolResource(h.HarborType),-5}";
                _harborProtocolLines.Add($"HAF: {typeText} an T({row}-{col})");
            }
        }

        private void DistributeDiceIncome(int rollSum)
        {
            if (rollSum == 7 || _boardView?.Tiles == null) return;

            var tileByPos = _boardView.Tiles.ToDictionary(t => (t.X, t.Y));

            foreach (var b in _buildingRecords.Values)
            {
                var p = GetOrCreatePlayer(b.PlayerId);
                int amount = b.IsCity ? 2 : 1;

                foreach (var hex in b.Hexes)
                {
                    if (!tileByPos.TryGetValue(hex, out var tile)) continue;
                    if (tile.DiceNumber != rollSum || tile.HasRobber) continue;

                    int resIdx = TerrainToResIndex(tile.TerrainType);
                    if (resIdx >= 0)
                    {
                        p.Res[resIdx] += amount;
                        p.TotalCards += amount;
                    }
                }
            }
        }

        private void GrantStartResources(int playerId, (int x, int y)[] hexes)
        {
            if (_boardView?.Tiles == null) return;
            var p = GetOrCreatePlayer(playerId);
            var tileByPos = _boardView.Tiles.ToDictionary(t => (t.X, t.Y));

            foreach (var hex in hexes)
            {
                if (!tileByPos.TryGetValue(hex, out var tile)) continue;
                int resIdx = TerrainToResIndex(tile.TerrainType);
                if (resIdx >= 0)
                {
                    p.Res[resIdx] += 1;
                    p.TotalCards += 1;
                }
            }
        }

        private void RecalculateLongestRoads()
        {
            foreach (var p in _players.Values)
            {
                p.LongestRoadLen = ComputePlayerLongestRoad(p.Index);
                if (p.LongestRoadLen > _longestRoadBest)
                {
                    _longestRoadBest = p.LongestRoadLen;
                    _longestRoadHolder = p.Index;
                }
            }
        }

        private int ComputePlayerLongestRoad(int playerId)
        {
            var myRoads = _boardView.Roads.Where(r => r.PlayerId == playerId).ToList();
            if (myRoads.Count == 0) return 0;

            var enemyVertices = new HashSet<string>(
                _buildingRecords.Values.Where(b => b.PlayerId != playerId).Select(b => b.VertexKey));

            var adj = new Dictionary<string, List<(int edgeIdx, string nextVertex)>>();
            for (int i = 0; i < myRoads.Count; i++)
            {
                var r = myRoads[i];
                if (string.IsNullOrEmpty(r.VertexKey1) || string.IsNullOrEmpty(r.VertexKey2)) continue;
                if (!adj.ContainsKey(r.VertexKey1)) adj[r.VertexKey1] = new();
                if (!adj.ContainsKey(r.VertexKey2)) adj[r.VertexKey2] = new();
                adj[r.VertexKey1].Add((i, r.VertexKey2));
                adj[r.VertexKey2].Add((i, r.VertexKey1));
            }

            var used = new bool[myRoads.Count];
            int best = 0;

            int Dfs(string v, bool isStart)
            {
                if (!isStart && enemyVertices.Contains(v)) return 0;
                int maxLen = 0;
                if (!adj.TryGetValue(v, out var list)) return 0;
                foreach (var (edgeIdx, nextV) in list)
                {
                    if (used[edgeIdx]) continue;
                    used[edgeIdx] = true;
                    int len = 1 + Dfs(nextV, false);
                    if (len > maxLen) maxLen = len;
                    used[edgeIdx] = false;
                }
                return maxLen;
            }

            foreach (var startV in adj.Keys)
            {
                int len = Dfs(startV, true);
                if (len > best) best = len;
            }
            return best;
        }

        private void RecalculateLargestArmy(int playerId)
        {
            var p = GetOrCreatePlayer(playerId);
            if (p.KnightsPlayed > _largestArmyBest)
            {
                _largestArmyBest = p.KnightsPlayed;
                _largestArmyHolder = playerId;
            }
        }

        private Dictionary<int, double> CalculateIncomeStats()
        {
            var stats = new Dictionary<int, double>();
            if (_boardView?.Tiles == null) return stats;

            var tileByPos = _boardView.Tiles.ToDictionary(t => (t.X, t.Y));
            foreach (var p in _players.Values) stats[p.Index] = 0.0;

            foreach (var b in _buildingRecords.Values)
            {
                int mult = b.IsCity ? 2 : 1;
                double pipsSum = 0;
                foreach (var hex in b.Hexes)
                {
                    if (!tileByPos.TryGetValue(hex, out var tile)) continue;
                    if (tile.DiceNumber >= 2 && tile.DiceNumber <= 12 && tile.DiceNumber != 7 && !tile.HasRobber)
                    {
                        pipsSum += (6 - Math.Abs(7 - tile.DiceNumber)) * mult;
                    }
                }
                if (!stats.ContainsKey(b.PlayerId)) stats[b.PlayerId] = 0.0;
                stats[b.PlayerId] += pipsSum / 36.0 * 100.0;
            }
            return stats;
        }

        private void SyncBoardPlayerHuds()
        {
            if (_boardView == null || _boardView.IsDisposed || _players.Count == 0) return;

            var ordered = _players.Values.OrderBy(p => p.Index).ToList();

            int EffectiveVp(PlayerTrack p) =>
                p.SettlementsCount + (p.CitiesCount * 2) +
                (_longestRoadHolder == p.Index ? 2 : 0) +
                (_largestArmyHolder == p.Index ? 2 : 0) +
                (p.Index == _myPlayerIndex ? p.OwnDevCards.Count(c => c == "Siegpunkt") : 0);

            var huds = new List<CatanPlayerHudInfo>(ordered.Count);
            foreach (var p in ordered)
            {
                int myVp = EffectiveVp(p);
                // Standard Competition Ranking: z. B. 1., 2., 2., 4.
                int rank = ordered.Count(other => EffectiveVp(other) > myVp) + 1;
                huds.Add(new CatanPlayerHudInfo
                {
                    PlayerId = p.Index,
                    Rank = rank,
                    Res = (int[])p.Res.Clone(),
                    HandUncertain = p.HandUncertain,
                    TotalCards = p.TotalCards                                                          /// <= NEUE ZEILE
                });
            }

            _boardView.MyPlayerId = _myPlayerIndex >= 0 ? _myPlayerIndex : 0;
            _boardView.PlayerHuds = huds;
            _boardView.Invalidate();
        }

        private void UpdateProtocolPreview(bool force)
        {
            if (!force && (DateTime.Now - _lastProtocolUpdate).TotalMilliseconds < 250) return;
            _lastProtocolUpdate = DateTime.Now;

            Action render = () =>
            {
                if (_txtProtocol == null || _txtProtocol.IsDisposed) return;
                string proto = BuildProtocolText();
                _txtProtocol.Text = proto;

                SyncBoardPlayerHuds();

                string robberCoord = "-";
                var rt = _boardView?.Tiles?.FirstOrDefault(t => t.HasRobber);
                if (rt != null && CatanBoardControl.TryMapAxialToRowCol(rt.X, rt.Y, out int rr, out int rc))
                    robberCoord = $"T({rr}-{rc})";

                _lblQuickStatus.Text = $"Seed: {(_currentSeed == 0 ? "-" : _currentSeed.ToString())} | RÄUB: {robberCoord} | Wurf: {_lastDiceText} | {_lastActionHint}";
            };

            if (this.InvokeRequired) this.BeginInvoke(render);
            else render();
        }

        private string BuildProtocolText()
        {
            var sb = new StringBuilder();
            var orderedPlayers = _players.Values.OrderBy(p => p.Index).ToList();

            int VisibleVp(PlayerTrack p) =>
                p.SettlementsCount + (p.CitiesCount * 2) +
                (_longestRoadHolder == p.Index ? 2 : 0) +
                (_largestArmyHolder == p.Index ? 2 : 0);

            int OwnHiddenVp(PlayerTrack p) =>
                p.Index == _myPlayerIndex ? p.OwnDevCards.Count(c => c == "Siegpunkt") : 0;

            int EffectiveVp(PlayerTrack p) => VisibleVp(p) + OwnHiddenVp(p);

            var sortedForRank = orderedPlayers
                .OrderByDescending(EffectiveVp)
                .ThenByDescending(p => p.CitiesCount)
                .ThenBy(p => p.Index)
                .ToList();

            int maxVp = sortedForRank.Count > 0 ? EffectiveVp(sortedForRank[0]) : 0;

            int colW = 12;
            string FormatRow(string label, Func<PlayerTrack, string> cellFn)
            {
                var line = new StringBuilder();
                line.Append(label.PadRight(18));
                foreach (var p in orderedPlayers)
                {
                    string val = cellFn(p);
                    if (val.Length > colW) val = val.Substring(0, colW);
                    line.Append("| ").Append(val.PadRight(colW));
                }
                return line.ToString().TrimEnd();
            }

            string ColHeader(PlayerTrack p)
            {
                string col = CatanBoardControl.GetPlayerColorName(p.Index);
                if (p.Index == _myPlayerIndex) return $"ICH({col})";
                if (p.IsBot) return $"BOT({col})";
                return col;
            }

            string RankCell(PlayerTrack p)
            {
                int vis = VisibleVp(p);
                int hid = OwnHiddenVp(p);
                int eff = vis + hid;
                int rank = sortedForRank.Count(other => EffectiveVp(other) > eff) + 1;
                string prefix = rank == 1 && maxVp > 2 ? "**" : (rank == 2 && maxVp > 2 ? "*" : "");
                string spTxt = hid > 0 ? $"{vis}+{hid}" : $"{vis}";
                return $"{prefix}{rank}.({spTxt})";
            }

            string dividerLine = new string('-', 18) + string.Concat(orderedPlayers.Select(_ => "+" + new string('-', colW + 1)));

            sb.AppendLine("// ÜBERSICHT");
            sb.AppendLine(FormatRow("ELO", p =>
            {
                if (p.Elo <= 0) return "-";
                if (!double.IsNaN(p.EloDelta))
                {
                    double newElo = p.Elo + p.EloDelta;
                    string sign = p.EloDelta >= 0 ? "+" : "";
                    return $"{Math.Round(newElo)} ({sign}{p.EloDelta:F1})";
                }
                return $"{Math.Round(p.Elo)}";
            }));
            sb.AppendLine(dividerLine);
            sb.AppendLine(FormatRow("Spieler", ColHeader));
            sb.AppendLine(FormatRow("Platz", RankCell));

            // Leerzeile mit Trennstrichen über Ressourcen                                    /// <= NEUE ZEILE
            sb.AppendLine(FormatRow("", _ => ""));

            sb.AppendLine(FormatRow("Ressourc.a.Hand", p => $"{p.TotalCards}{(p.HandUncertain ? "*" : "")}"));

            // Neue Zeile "Unsicher?"                                                         /// <= NEUER BLOCK START
            sb.AppendLine(FormatRow("Unsicher?", p =>
            {
                int diff = p.TotalCards - p.Res.Sum();
                return diff == 0 ? "-" : (diff > 0 ? $"+{diff}" : $"{diff}");
            }));                                                                             /// <= NEUER BLOCK ENDE

            // Leerzeile mit Trennstrichen unter Unsicher?                                    /// <= NEUE ZEILE
            sb.AppendLine(FormatRow("", _ => ""));

            sb.AppendLine(FormatRow("DevCards a.Hand", p => $"{p.DevCardsInHand}"));
            sb.AppendLine(dividerLine);
            sb.AppendLine(FormatRow("Längste Straße", p =>
                _longestRoadHolder == p.Index ? $"{p.LongestRoadLen} ***" :
                (p.LongestRoadLen >= 5 ? $"{p.LongestRoadLen} *" : $"{p.LongestRoadLen}")));
            sb.AppendLine(FormatRow("Gespielte Ritter", p =>
                _largestArmyHolder == p.Index ? $"{p.KnightsPlayed} ***" : $"{p.KnightsPlayed}"));
            sb.AppendLine();

            sb.AppendLine("// BRETT");
            int cWood = 0, cSheep = 0, cWheat = 0, cClay = 0, cOre = 0, cDesert = 0;
            for (int r = 1; r <= 5; r++)
            {
                int y = r - 3;
                var rowTiles = (_boardView?.Tiles ?? new List<CatanHexTile>())
                    .Where(t => t.Y == y)
                    .OrderBy(t => t.X)
                    .ToList();

                var parts = new List<string>();
                for (int cIdx = 0; cIdx < rowTiles.Count; cIdx++)
                {
                    var t = rowTiles[cIdx];
                    string resDe = CatanBoardControl.ToProtocolResource(t.TerrainType);
                    switch (t.TerrainType)
                    {
                        case "Wood": cWood++; break;
                        case "Sheep": cSheep++; break;
                        case "Wheat": cWheat++; break;
                        case "Clay": cClay++; break;
                        case "Ore": cOre++; break;
                        case "Desert": cDesert++; break;
                    }
                    parts.Add(t.TerrainType == "Desert"
                        ? $"T({r}-{cIdx + 1} Wüst)"
                        : $"T({r}-{cIdx + 1} {resDe}-{t.DiceNumber})");
                }
                sb.AppendLine($"R{r}: {string.Join(" ", parts)}");
            }
            bool sumOk = cWood == 4 && cSheep == 4 && cWheat == 4 && cClay == 3 && cOre == 3 && cDesert == 1;
            sb.AppendLine($"// PRÜFSUMME: {(sumOk ? "OK" : "FEHLER")} (Holz:{cWood} Schaf:{cSheep} Weiz:{cWheat} Lehm:{cClay} Erz:{cOre} Wüst:{cDesert})");
            sb.AppendLine();

            sb.AppendLine("// HÄFEN");
            foreach (var hLine in _harborProtocolLines) sb.AppendLine(hLine);
            sb.AppendLine();

            sb.AppendLine("// SPIELER");
            foreach (var p in orderedPlayers)
            {
                string role = p.Index == _myPlayerIndex ? "ICH" : (p.IsBot ? "BOT" : "GEG");
                string col = CatanBoardControl.GetPlayerColorName(p.Index);
                string eloTxt = p.Elo > 0 ? $" ({Math.Round(p.Elo)} ELO)" : "";
                string handTxt = FormatResourceList(p.Res, p.UnknownGained, p.HandUncertain);
                int vis = VisibleVp(p);
                int hid = OwnHiddenVp(p);
                string vpTxt = hid > 0 ? $"{vis}+{hid} SP" : $"{vis} SP";
                string devTxt = p.Index == _myPlayerIndex && p.OwnDevCards.Count > 0
                    ? $"Entw: {p.DevCardsInHand} ({string.Join(", ", p.OwnDevCards)}, Ritter: {p.KnightsPlayed})"
                    : $"Entw: {p.DevCardsInHand} (Ritter: {p.KnightsPlayed})";

                var harbors = _boardView?.GetPlayerHarbors(p.Index) ?? new List<string>();
                string harborTxt = harbors.Count > 0 ? $" | Häfen: {string.Join(", ", harbors)}" : "";

                sb.AppendLine($"SPLR: {role} {col} [{p.Name}{eloTxt}] (Pos {p.Index + 1}, {vpTxt}) | Hand: {p.TotalCards} ({handTxt}) | {devTxt}{harborTxt}");
            }
            sb.AppendLine();

            var incomeStats = CalculateIncomeStats();
            sb.AppendLine("// STATISTIK (ERTRAG / WURF)");
            var statParts = orderedPlayers.Select(p =>
            {
                string col = CatanBoardControl.GetPlayerColorName(p.Index);
                string shortName = p.Name.Length > 10 ? p.Name.Substring(0, 10) : p.Name;
                string label = p.Index == _myPlayerIndex ? $"ICH({col})" : (p.IsBot ? $"BOT({col})/{shortName}" : $"{col}/{shortName}");
                double pct = incomeStats.TryGetValue(p.Index, out var v) ? Math.Round(v, 1) : 0.0;
                return $"{label}: {pct}%";
            });
            sb.AppendLine(string.Join(" | ", statParts));
            sb.AppendLine();

            sb.AppendLine("// STAND");
            var robberTile = _boardView?.Tiles?.FirstOrDefault(t => t.HasRobber);
            string robberStr = robberTile != null && CatanBoardControl.TryMapAxialToRowCol(robberTile.X, robberTile.Y, out int rRow, out int rCol)
                ? $"T({rRow}-{rCol})"
                : "-";
            sb.AppendLine($"RÄUB: {robberStr}");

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
            string activeLabel = _activePlayerIndex >= 0 ? GetShortPlayerLabel(_activePlayerIndex) : "-";
            sb.AppendLine($"AM-ZUG: {activeLabel} -> {_lastActionHint} (Letzter Wurf: {_lastDiceText})");
            if (!string.IsNullOrWhiteSpace(_activeTradeOffer))
                sb.AppendLine($"HANDEL-OFFEN: {_activeTradeOffer}");

            return sb.ToString();
        }

        private static string FormatResourceList(int[] res, int unknownGained, bool uncertain)
        {
            string[] names = { "Holz", "Lehm", "Schaf", "Weiz", "Erz" };
            var parts = new List<string>();
            for (int i = 0; i < 5; i++)
            {
                if (res[i] > 0) parts.Add($"{res[i]} {names[i]}");
            }
            if (unknownGained > 0) parts.Add($"{unknownGained}?");
            if (parts.Count == 0) return uncertain ? "~leer" : "leer";
            if (uncertain && unknownGained == 0) parts.Add("~unsicher");
            return string.Join(", ", parts);
        }

        private void listBox1_SelectedIndexChanged(object sender, EventArgs e)
        {
            textBox1.Text = listBox1.SelectedItem?.ToString() ?? string.Empty;
        }

        private void TreeView1_AfterSelect(object sender, TreeViewEventArgs e)
        {
            if (e.Node?.Tag is string jsonContent)
            {
                textBox1.Text = jsonContent;
            }
        }
    }
}
//======================================================================