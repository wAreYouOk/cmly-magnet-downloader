using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace MagnetDownloader
{
    public partial class MainForm : Form
    {
        // ── shell ──
        BufferedPanel _sidebar, _content, _status;
        FlatButton _navSearch, _navDown, _navSet;
        BufferedPanel _vSearch, _vDown, _vSet;
        Label _stEngine, _stSpeed, _toast;
        Timer _toastTimer;
        // ── search ──
        InputBox _q; DarkPicker _srcCombo, _pageCombo;
        DarkList _lvSearch; Label _searchInfo;
        readonly System.Collections.Generic.Dictionary<DarkList, int[]> _colDesign = new System.Collections.Generic.Dictionary<DarkList, int[]>();
        int _maxDl = 3; TextBox _maxDlBox;
        readonly List<string> _addOrder = new List<string>();
        readonly HashSet<string> _autoPaused = new HashSet<string>();
        readonly Dictionary<string, DateTime> _reannounced = new Dictionary<string, DateTime>();
        CancellationTokenSource _cts;
        readonly List<TorrentItem> _results = new List<TorrentItem>();
        // ── downloads ──
        InputBox _link; DarkList _lvDown; Label _downInfo;
        readonly Dictionary<string, ListViewItem> _rows = new Dictionary<string, ListViewItem>();
        // ── ed2k 任务（仅通过下载页链接添加，无独立搜索页）──
        // ── 设置 ──
        TextBox _setDir, _limD, _limU, _engInfo;
        CardPanel _engCard;
        // ── engines ──
        QbitClient _qbit; AmuleClient _amule;
        string _saveDir; bool _ready, _refreshing;
        Timer _timer, _watch;
        string _activeView = "search";
        int _amuleBusy;
        int _qbitBusy; int _watchBusy;
        FlatButton _wmax;
        bool _closing;
        Action _layoutDownView;
        string _lastKw = "";
        bool _btOk, _edOk; int _btFail, _edFail;
        bool _themeDark = true;
        BufferedPanel _top;
        static readonly StringFormat CellFmt = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };

        public MainForm()
        {
            _saveDir = LoadSettings();
            _themeDark = LoadTheme();
            Theme.Apply(_themeDark);
            Text = "Cmly 下载 · 磁力搜索下载一体 v0.1 正式版";
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { } // 任务栏/Alt-Tab 用本程序图标
            FormBorderStyle = FormBorderStyle.None;
            DoubleBuffered = true;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96F, 96F);
            ClientSize = new Size(1180, 720);
            MinimumSize = new Size(860, 560);
            BackColor = Theme.Bg;
            Font = Theme.FBody;
            ForeColor = Theme.Text;
            BuildShell();
            BuildSearchView();
            BuildDownView();
            BuildSetView();
            _timer = new Timer { Interval = 1000 };
            _timer.Tick += async (s, e) => await RefreshTasks();
            _watch = new Timer { Interval = 10000 };
            _watch.Tick += async (s, e) => await WatchEngines();
            _toastTimer = new Timer { Interval = 2600 };
            _toastTimer.Tick += (s, e) => { _toast.Visible = false; _toastTimer.Stop(); };
            ShowView("search");
            Shown += async (s, e) => { ApplyWindowStyle(); await StartEngines(); };
            HookResize(this);
            FormClosing += (s, e) =>
            {
                foreach (var h in _hooks) { try { h.ReleaseHandle(); } catch { } }
                foreach (var h in _headerLocks) { try { h.ReleaseHandle(); } catch { } }
                _closing = true; _ready = false;
                _timer.Stop(); _watch.Stop();
                try { _cts?.Cancel(); } catch { }
                SaveSettings();
                try { _qbit?.Dispose(); } catch { }
                try { _amule?.Dispose(); } catch { }
            };
            AllowDrop = true;
            DragEnter += (s, e) => { if (e.Data.GetDataPresent(DataFormats.Text) || e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            DragDrop += async (s, e) => await OnDrop(e);
        }
    }
}