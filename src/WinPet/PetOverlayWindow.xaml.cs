using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using WinPet.Core;
using WpfMouseEventArgs = System.Windows.Input.MouseEventArgs;
using WpfPoint = System.Windows.Point;
using WpfRect = System.Windows.Rect;

namespace WinPet;

internal sealed class OverlayCanvasElement : FrameworkElement
{
    public Action<DrawingContext>? OnRenderCallback { get; set; }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        OnRenderCallback?.Invoke(drawingContext);
    }
}

public partial class PetOverlayWindow : Window
{
    private readonly PetStore _store;
    private readonly PetProfile _profile;
    private readonly PetBehaviorEngine _engine;
    private readonly PettingDetector _pettingDetector = new();
    private readonly List<ReactionParticle> _particles = [];
    private readonly OverlayCanvasElement _canvas = new();
    private readonly Action _openStudioAction;
    private readonly Action<PetToyKind> _spawnToyAction;
    private readonly Action _quitAction;

    private System.Windows.Forms.Screen _currentScreen;
    private IntPtr _hwnd = IntPtr.Zero;
    private bool _isClickThrough = true;
    private bool _isDraggingPet;
    private bool _isDraggingToy;
    private WpfPoint _dragOffset;
    private double _lastDragTime;
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    public Func<PetToyEngine?>? GetActiveToy { get; set; }
    public Action? OnToyCaught { get; set; }

    public PetOverlayWindow(
        PetStore store,
        PetProfile profile,
        System.Windows.Forms.Screen initialScreen,
        Action openStudioAction,
        Action<PetToyKind> spawnToyAction,
        Action quitAction,
        ulong seed)
    {
        InitializeComponent();
        _store = store;
        _profile = profile;
        _currentScreen = initialScreen;
        _openStudioAction = openStudioAction;
        _spawnToyAction = spawnToyAction;
        _quitAction = quitAction;

        var bounds = ScreenBoundsInDips(initialScreen);
        _engine = new PetBehaviorEngine(
            bounds,
            petSize: store.Settings.PetSize,
            behaviorMode: store.Settings.BehaviorMode,
            movementSpeed: store.Settings.MovementSpeed,
            seed: seed)
        {
            PerchOnWindows = store.Settings.IsPerchOnWindowsEnabled,
            AutonomousLiving = store.Settings.IsAutonomousLivingEnabled
        };

        _canvas.OnRenderCallback = RenderOverlay;
        RootGrid.Children.Add(_canvas);

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            Win32WindowDetector.ConfigureOverlayWindow(_hwnd, clickThrough: true);
            ApplyScreenBounds(_currentScreen);
        };

        MouseLeftButtonDown += OnMouseLeftDown;
        MouseMove += OnMouseMove;
        MouseLeftButtonUp += OnMouseLeftUp;
        MouseRightButtonUp += OnMouseRightUp;

        ApplyScreenBounds(initialScreen);
    }

    public PetBehaviorEngine Engine => _engine;
    public System.Windows.Forms.Screen CurrentScreen => _currentScreen;

    public void SyncSettings()
    {
        _engine.PetSize = _store.Settings.PetSize;
        _engine.MovementSpeed = _store.Settings.MovementSpeed;
        _engine.BehaviorMode = _store.Settings.BehaviorMode;
        _engine.PerchOnWindows = _store.Settings.IsPerchOnWindowsEnabled;
        _engine.AutonomousLiving = _store.Settings.IsAutonomousLivingEnabled;
    }

    public void UpdatePerchSurfaces(List<Rect2D> surfaces)
    {
        _engine.PerchSurfaces = surfaces;
    }

    public void StepFrame(double dt)
    {
        if (!_store.Settings.IsVisible)
        {
            if (Visibility == Visibility.Visible) Hide();
            return;
        }
        if (Visibility != Visibility.Visible) Show();

        var dpi = GetDpiScale();
        var cursorPx = Win32WindowDetector.GetCursorScreenPosition();
        var workPx = _currentScreen.WorkingArea;
        var cursorDipX = (cursorPx.X - workPx.Left) / dpi.X;
        var cursorDipYTop = (cursorPx.Y - workPx.Top) / dpi.Y;
        var cursorPhysics = new Point2D(cursorDipX, (workPx.Height / dpi.Y) - cursorDipYTop);

        // Update dynamic click-through so desktop clicks pass through outside the pet & toy
        UpdateClickThrough(new WpfPoint(cursorDipX, cursorDipYTop));

        // Detect back-and-forth petting when cursor hovers over pet
        var petWpfRect = PetWpfRect();
        if (!_isDraggingPet && !_isDraggingToy && petWpfRect.Contains(new WpfPoint(cursorDipX, cursorDipYTop)))
        {
            if (_pettingDetector.RecordPoint(cursorPhysics, _clock.Elapsed.TotalSeconds))
            {
                var pettedEvents = _engine.HandlePetted();
                EmitParticles(pettedEvents);
            }
        }

        // Advance simulation
        var toy = GetActiveToy?.Invoke();
        Point2D? toyLoc = toy is { IsActive: true } ? toy.Center : null;
        var toyKind = toy?.Kind ?? PetToyKind.Ball;

        var events = _engine.Step(dt, cursorPhysics, toyLoc, toyKind);
        EmitParticles(events);

        if (events.Contains(PetInteractionEvent.CaughtToy) && toy is { IsActive: true })
        {
            toy.HandlePetCatch(_engine.Facing);
            OnToyCaught?.Invoke();
        }

        // Seamless automatic multi-monitor crossing
        MaybeCrossToAdjacentScreen();

        // Advance particles
        for (var i = _particles.Count - 1; i >= 0; i--)
        {
            var p = _particles[i];
            var nextAge = p.Age + dt;
            if (nextAge >= p.MaxAge)
                _particles.RemoveAt(i);
            else
                _particles[i] = p with { Age = nextAge };
        }

        _canvas.InvalidateVisual();
    }

    private void MaybeCrossToAdjacentScreen()
    {
        if (_isDraggingPet || _engine.State == PetState.Climbing) return;
        var allScreens = System.Windows.Forms.Screen.AllScreens;
        if (allScreens.Length < 2) return;

        var atLeftEdge = _engine.Position.X <= _engine.ScreenBounds.MinX + 2 && _engine.Velocity.Dx < -15;
        var atRightEdge = _engine.Position.X >= _engine.MaxX - 2 && _engine.Velocity.Dx > 15;
        if (!atLeftEdge && !atRightEdge) return;

        var curWork = _currentScreen.WorkingArea;
        var probeX = atLeftEdge ? curWork.Left - 24 : curWork.Right + 24;
        var probeY = curWork.Top + curWork.Height / 2;

        foreach (var screen in allScreens)
        {
            if (screen.DeviceName == _currentScreen.DeviceName) continue;
            if (screen.Bounds.Contains(probeX, probeY))
            {
                var relY = _engine.Position.Y;
                _currentScreen = screen;
                ApplyScreenBounds(screen);
                var newBounds = _engine.ScreenBounds;
                var newX = atLeftEdge ? newBounds.MaxX - _engine.PetSize - 8 : newBounds.MinX + 8;
                _engine.SetPosition(new Point2D(newX, Math.Min(relY, _engine.MaxY)));
                break;
            }
        }
    }

    private void UpdateClickThrough(WpfPoint cursorLocalWpf)
    {
        if (_hwnd == IntPtr.Zero) return;
        var overPet = PetWpfRect().Contains(cursorLocalWpf);
        var overToy = ToyWpfRect()?.Contains(cursorLocalWpf) ?? false;
        var shouldBeClickThrough = !(_isDraggingPet || _isDraggingToy || overPet || overToy);

        if (shouldBeClickThrough != _isClickThrough)
        {
            _isClickThrough = shouldBeClickThrough;
            Win32WindowDetector.ConfigureOverlayWindow(_hwnd, _isClickThrough);
        }
    }

    private void OnMouseLeftDown(object sender, MouseButtonEventArgs e)
    {
        var pos = e.GetPosition(this);
        var toy = GetActiveToy?.Invoke();
        if (toy is { IsActive: true } && ToyWpfRect() is WpfRect toyRect && toyRect.Contains(pos))
        {
            _isDraggingToy = true;
            _lastDragTime = _clock.Elapsed.TotalSeconds;
            toy.BeginDrag();
            CaptureMouse();
            e.Handled = true;
            return;
        }

        if (PetWpfRect().Contains(pos))
        {
            _isDraggingPet = true;
            var petRect = PetWpfRect();
            _dragOffset = new WpfPoint(pos.X - petRect.Left, pos.Y - petRect.Top);
            _lastDragTime = _clock.Elapsed.TotalSeconds;
            _engine.BeginDrag();
            CaptureMouse();
            e.Handled = true;
        }
    }

    private void OnMouseMove(object sender, WpfMouseEventArgs e)
    {
        if (!_isDraggingPet && !_isDraggingToy) return;
        var now = _clock.Elapsed.TotalSeconds;
        var dt = Math.Max(0.004, now - _lastDragTime);
        _lastDragTime = now;
        var pos = e.GetPosition(this);

        if (_isDraggingToy)
        {
            var toy = GetActiveToy?.Invoke();
            if (toy is not null)
            {
                var physX = pos.X - toy.Radius;
                var physY = ActualHeight - pos.Y - toy.Radius;
                toy.UpdateDrag(new Point2D(physX, physY), dt);
            }
            return;
        }

        var petLeft = pos.X - _dragOffset.X;
        var petTop = pos.Y - _dragOffset.Y;
        var physPetY = ActualHeight - (petTop + _engine.PetSize);
        _engine.UpdateDrag(new Point2D(petLeft, physPetY), dt);
    }

    private void OnMouseLeftUp(object sender, MouseButtonEventArgs e)
    {
        if (_isDraggingToy)
        {
            _isDraggingToy = false;
            GetActiveToy?.Invoke()?.EndDrag();
            ReleaseMouseCapture();
            e.Handled = true;
            return;
        }

        if (_isDraggingPet)
        {
            _isDraggingPet = false;
            var movedSpeed = double.Hypot(_engine.Velocity.Dx, _engine.Velocity.Dy);
            _engine.EndDrag();
            if (movedSpeed < 18 && _engine.Position.Y <= _engine.FloorY + 4)
            {
                EmitParticles(_engine.HandleClick());
            }
            ReleaseMouseCapture();
            e.Handled = true;
        }
    }

    private void OnMouseRightUp(object sender, MouseButtonEventArgs e)
    {
        if (!PetWpfRect().Contains(e.GetPosition(this))) return;

        var menu = new ContextMenu();
        menu.Items.Add(MakeItem("Open WinPet Studio...", _openStudioAction));
        menu.Items.Add(new Separator());
        menu.Items.Add(MakeItem("🎾 Throw Ball", () => _spawnToyAction(PetToyKind.Ball)));
        menu.Items.Add(MakeItem("🦴 Drop Treat", () => _spawnToyAction(PetToyKind.Treat)));
        menu.Items.Add(new Separator());

        var living = new MenuItem { Header = "✨ Living Mode", IsCheckable = true, IsChecked = _store.Settings.IsAutonomousLivingEnabled };
        living.Click += (_, _) => { _store.Settings.IsAutonomousLivingEnabled = living.IsChecked; _store.SaveSettings(); };
        menu.Items.Add(living);

        menu.Items.Add(MakeItem("Roam Freely", () => { _store.Settings.BehaviorMode = PetBehaviorMode.Roam; _store.SaveSettings(); }));
        menu.Items.Add(MakeItem("Follow Mouse", () => { _store.Settings.BehaviorMode = PetBehaviorMode.FollowMouse; _store.SaveSettings(); }));
        menu.Items.Add(MakeItem("Stay Put", () => { _store.Settings.BehaviorMode = PetBehaviorMode.StayPut; _store.SaveSettings(); }));
        menu.Items.Add(new Separator());
        menu.Items.Add(MakeItem(_engine.State == PetState.Sleeping ? "Wake Up" : "Take a Nap", () => _engine.ToggleSleep()));
        menu.Items.Add(MakeItem("Hide Pet", () => { _store.Settings.IsVisible = false; _store.SaveSettings(); }));
        menu.Items.Add(new Separator());
        menu.Items.Add(MakeItem("Quit WinPet", _quitAction));

        menu.IsOpen = true;
        e.Handled = true;
    }

    private static MenuItem MakeItem(string header, Action onClick)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => onClick();
        return item;
    }

    private void EmitParticles(List<PetInteractionEvent> events)
    {
        if (!_store.Settings.ShowParticles || events.Count == 0) return;
        var rect = PetWpfRect();
        var cx = rect.Left + rect.Width * 0.5;
        var cy = rect.Top + rect.Height * 0.12;

        foreach (var ev in events)
        {
            var sym = ev switch
            {
                PetInteractionEvent.Heart => "❤️",
                PetInteractionEvent.SleepZ => "💤",
                PetInteractionEvent.AteTreat => "😋",
                PetInteractionEvent.CaughtToy => "✨",
                _ => null
            };
            if (sym is not null)
            {
                _particles.Add(new ReactionParticle(sym, cx, cy, 0, 1.15));
            }
        }
    }

    private void RenderOverlay(DrawingContext dc)
    {
        var dpi = GetDpiScale().X;

        // Draw active toy if present on this screen
        var toy = GetActiveToy?.Invoke();
        if (toy is { IsActive: true })
        {
            var centerWpf = new WpfPoint(toy.Center.X, ActualHeight - toy.Center.Y);
            PetRenderer.DrawToy(dc, centerWpf, toy);
        }

        // Draw pet
        var baseImg = _store.GetBaseImage(_profile);
        var poses = _store.GetPoseImages(_profile);
        PetRenderer.DrawPet(dc, PetWpfRect(), _engine, _profile, baseImg, poses);

        // Draw floating particles
        if (_particles.Count > 0)
        {
            PetRenderer.DrawParticles(dc, _particles, dpi);
        }
    }

    private WpfRect PetWpfRect()
    {
        var h = ActualHeight > 0 ? ActualHeight : _engine.ScreenBounds.Height;
        var top = h - (_engine.Position.Y + _engine.PetSize);
        return new WpfRect(_engine.Position.X, top, _engine.PetSize, _engine.PetSize);
    }

    private WpfRect? ToyWpfRect()
    {
        var toy = GetActiveToy?.Invoke();
        if (toy is not { IsActive: true }) return null;
        var h = ActualHeight > 0 ? ActualHeight : _engine.ScreenBounds.Height;
        var d = toy.Radius * 2;
        var top = h - (toy.Position.Y + d);
        return new WpfRect(toy.Position.X - 6, top - 6, d + 12, d + 12);
    }

    private void ApplyScreenBounds(System.Windows.Forms.Screen screen)
    {
        var dpi = GetDpiScale();
        var work = screen.WorkingArea;
        Left = work.Left / dpi.X;
        Top = work.Top / dpi.Y;
        Width = work.Width / dpi.X;
        Height = work.Height / dpi.Y;
        _engine.ScreenBounds = new Rect2D(0, 0, Width, Height);
    }

    private Rect2D ScreenBoundsInDips(System.Windows.Forms.Screen screen)
    {
        var dpi = GetDpiScale();
        return new Rect2D(0, 0, screen.WorkingArea.Width / dpi.X, screen.WorkingArea.Height / dpi.Y);
    }

    public (double X, double Y) GetDpiScale()
    {
        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget is not null)
        {
            var m = source.CompositionTarget.TransformToDevice;
            return (Math.Max(0.5, m.M11), Math.Max(0.5, m.M22));
        }
        return (1.0, 1.0);
    }
}
