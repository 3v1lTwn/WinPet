using System.Diagnostics;
using System.Drawing;
using System.Windows;
using System.Windows.Threading;
using WinPet.Core;
using Forms = System.Windows.Forms;

namespace WinPet;

public partial class App : System.Windows.Application
{
    private PetStore _store = null!;
    private readonly Dictionary<Guid, PetOverlayWindow> _overlays = [];
    private StudioWindow? _studioWindow;
    private Forms.NotifyIcon? _trayIcon;
    private DispatcherTimer? _frameTimer;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private double _lastFrameTime;
    private double _lastPerchScanTime;
    private double _nextAutonomousToyTime = 24.0;
    private PetToyEngine? _activeToy;
    private List<Rect2D> _cachedPerches = [];

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _store = new PetStore();
        _store.StateChanged += SyncOverlays;

        SetupTrayIcon();
        SyncOverlays();

        _lastFrameTime = _clock.Elapsed.TotalSeconds;
        _frameTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(16)
        };
        _frameTimer.Tick += OnFrameTick;
        _frameTimer.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _frameTimer?.Stop();
        foreach (var win in _overlays.Values) win.Close();
        _overlays.Clear();
        if (_trayIcon is not null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }
        base.OnExit(e);
    }

    private void SetupTrayIcon()
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open WinPet Studio...", null, (_, _) => OpenStudio());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Throw Ball", null, (_, _) => SpawnToy(PetToyKind.Ball));
        menu.Items.Add("Drop Treat", null, (_, _) => SpawnToy(PetToyKind.Treat));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Show / Hide Pet", null, (_, _) =>
        {
            _store.Settings.IsVisible = !_store.Settings.IsVisible;
            _store.SaveSettings();
        });
        menu.Items.Add("Quit WinPet", null, (_, _) => Shutdown());

        _trayIcon = new Forms.NotifyIcon
        {
            Text = "WinPet — Desktop Pet Companion",
            Icon = CreatePawTrayIcon(),
            Visible = true,
            ContextMenuStrip = menu
        };
        _trayIcon.DoubleClick += (_, _) => OpenStudio();
    }

    private static Icon CreatePawTrayIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        using var brush = new SolidBrush(Color.FromArgb(255, 245, 166, 35));
        g.FillEllipse(brush, 8, 15, 16, 13);
        g.FillEllipse(brush, 4, 9, 6, 7);
        g.FillEllipse(brush, 10, 5, 6, 7);
        g.FillEllipse(brush, 16, 5, 6, 7);
        g.FillEllipse(brush, 22, 9, 6, 7);
        return Icon.FromHandle(bmp.GetHicon());
    }

    private void OpenStudio()
    {
        if (_studioWindow is null || !_studioWindow.IsLoaded)
        {
            _studioWindow = new StudioWindow(_store, SpawnToy);
            _studioWindow.Show();
        }
        else
        {
            _studioWindow.Activate();
        }
    }

    private void SyncOverlays()
    {
        var activeProfiles = _store.ActiveProfiles;
        var activeIds = activeProfiles.Select(p => p.Id).ToHashSet();

        foreach (var staleId in _overlays.Keys.Where(id => !activeIds.Contains(id)).ToList())
        {
            _overlays[staleId].Close();
            _overlays.Remove(staleId);
        }

        var primary = Forms.Screen.PrimaryScreen ?? Forms.Screen.AllScreens[0];
        ulong seedCounter = 1;
        foreach (var profile in activeProfiles)
        {
            if (!_overlays.TryGetValue(profile.Id, out var win))
            {
                win = new PetOverlayWindow(
                    _store,
                    profile,
                    primary,
                    OpenStudio,
                    SpawnToy,
                    () => Shutdown(),
                    seed: 0x5EED_CAFE_0000UL + seedCounter * 7919UL)
                {
                    GetActiveToy = () => _activeToy
                };
                _overlays[profile.Id] = win;
                if (_store.Settings.IsVisible) win.Show();
            }
            win.SyncSettings();
            seedCounter++;
        }
    }

    private void SpawnToy(PetToyKind kind)
    {
        var primaryOverlay = _overlays.Values.FirstOrDefault();
        var bounds = primaryOverlay?.Engine.ScreenBounds ?? new Rect2D(0, 0, 1280, 720);
        var startX = Math.Clamp(bounds.MidX + (Random.Shared.NextDouble() - 0.5) * 320, 80, Math.Max(100, bounds.MaxX - 80));
        var startY = kind == PetToyKind.Ball ? Math.Min(bounds.MaxY - 80, bounds.Height * 0.65) : Math.Min(bounds.MaxY - 80, bounds.Height * 0.50);
        var vx = kind == PetToyKind.Ball ? (Random.Shared.NextDouble() > 0.5 ? 240 : -240) : 0;
        var vy = kind == PetToyKind.Ball ? 140 : 0;

        _activeToy = new PetToyEngine(kind, new Point2D(startX, startY), new Vector2D(vx, vy), bounds)
        {
            PerchSurfaces = _cachedPerches
        };
    }

    private void OnFrameTick(object? sender, EventArgs e)
    {
        var now = _clock.Elapsed.TotalSeconds;
        var dt = Math.Clamp(now - _lastFrameTime, 0.001, 0.05);
        _lastFrameTime = now;

        // 4 Hz visible window perch scan (front-to-back occluded)
        if (_store.Settings.IsPerchOnWindowsEnabled && now - _lastPerchScanTime >= 0.25)
        {
            _lastPerchScanTime = now;
            var primaryOverlay = _overlays.Values.FirstOrDefault();
            if (primaryOverlay is not null)
            {
                var dpi = primaryOverlay.GetDpiScale();
                _cachedPerches = Win32WindowDetector.VisibleWindowPerches(
                    primaryOverlay.CurrentScreen.WorkingArea,
                    dpi.X,
                    dpi.Y);
                foreach (var overlay in _overlays.Values)
                {
                    overlay.UpdatePerchSurfaces(_cachedPerches);
                }
                if (_activeToy is not null)
                {
                    _activeToy.PerchSurfaces = _cachedPerches;
                }
            }
        }

        // Autonomous Living Mode: occasionally toss a ball for the pet
        if (_store.Settings.IsAutonomousLivingEnabled &&
            _store.Settings.IsVisible &&
            _store.Settings.BehaviorMode == PetBehaviorMode.Roam &&
            _activeToy is null &&
            now >= _nextAutonomousToyTime)
        {
            _nextAutonomousToyTime = now + 26.0 + Random.Shared.NextDouble() * 24.0;
            SpawnToy(PetToyKind.Ball);
        }

        // Step active toy
        if (_activeToy is not null)
        {
            _activeToy.Step(dt);
            if (!_activeToy.IsActive)
            {
                _activeToy = null;
            }
        }

        // Step all active pet overlays
        foreach (var overlay in _overlays.Values)
        {
            overlay.StepFrame(dt);
        }
    }
}
