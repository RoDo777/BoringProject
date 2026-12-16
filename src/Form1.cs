/* =========================================================== 16:12 17:05 =
* Neuerungen in `Form1.cs`:
  - `PlayerTrack.IsBot`: Erkennt Bot-Spieler automatisch (Anzeige als `BOT` statt `GEG` in `// SPIELER`).
  - Hafen-Besitz pro Spieler: Ruft `_boardView.GetPlayerHarbors(p.Index)` ab und zeigt kontrollierte Häfen direkt bei jedem Spieler an (z. B. `| Häfen: 2:1 Erz, 3:1`).
  - Eigene Siegpunkt-Karten: Werden bei `ICH` in der Tabelle und bei den Punkten transparent mitgezählt (z. B. `*1.(9+1)`), damit du deinen echten Siegstand immer sofort siehst.
*/

// --- START Form1.cs ---
using System.Text;
using System.IO;
using System.Diagnostics;
using Microsoft.Web.WebView2.Core;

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
                int hiddenVp = (p.Index == _myPlayerIndex) ? p.OwnDevCards.Count(c => c == "Siegpunkt") : 0;
                string spDisplay = hiddenVp > 0 ? $"{sp}+{hiddenVp}" : $"{sp}";

                int totalSp = sp + hiddenVp;
                int rank = 1 + orderedPlayers.Count(o => {
                    int oSp = GetVisibleVictoryPoints(o) + ((o.Index == _myPlayerIndex) ? o.OwnDevCards.Count(c => c == "Siegpunkt") : 0);
                    if (oSp != totalSp) return oSp > totalSp;
                    return o.Index < p.Index;
                });

                if (rank == 1 && totalSp > 0) return $"**1.({spDisplay})";
                if (rank == 2 && totalSp > 0) return $"*2.({spDisplay})";
                return $"{rank}.({spDisplay})";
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
                string role = p.Index == _myPlayerIndex ? "ICH" : (p.IsBot ? "BOT" : "GEG");
                string col = CatanBoardControl.GetPlayerColorName(p.Index);
                int sp = GetVisibleVictoryPoints(p);
                string handDetail = FormatHandBreakdown(p);
                string eloTag = p.Elo > 0 ? $" ({Math.Round(p.Elo)} ELO)" : "";

                var myHarbors = _boardView?.GetPlayerHarbors(p.Index) ?? new List<string>();
                string harborTag = myHarbors.Count > 0 ? $" | Häfen: {string.Join(", ", myHarbors)}" : "";

                if (p.Index == _myPlayerIndex)
                {
                    int hiddenVp = p.OwnDevCards.Count(c => c == "Siegpunkt");
                    string spDetail = hiddenVp > 0 ? $"{sp}+{hiddenVp}" : $"{sp}";
                    string devDetail = p.OwnDevCards.Count > 0 ? string.Join(", ", p.OwnDevCards) + ", " : "";
                    sb.AppendLine($"SPLR: {role} {col} [{p.Name}{eloTag}] (Pos {p.Index + 1}, {spDetail} SP) | Hand: {p.TotalCards} ({handDetail}) | Entw: {p.DevCardsInHand} ({devDetail}Ritter: {p.KnightsPlayed}){harborTag}");
                }
                else
                {
                    sb.AppendLine($"SPLR: {role} {col} [{p.Name}{eloTag}] (Pos {p.Index + 1}, {sp} SP) | Hand: {p.TotalCards} ({handDetail}) | Entw: {p.DevCardsInHand} (Ritter: {p.KnightsPlayed}){harborTag}");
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

        private void listBox1_SelectedIndexChanged(object sender, EventArgs e) => textBox1.Text = listBox1.SelectedItem?.ToString() ?? string.Empty;

        private void TreeView1_AfterSelect(object sender, TreeViewEventArgs e) => textBox1.Text = e.Node.Tag?.ToString() ?? string.Empty;
    }
}
// --- ENDE Form1.cs ---
//======================================================================