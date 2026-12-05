namespace WinPet.Core;

public enum PetState
{
    Idle,
    Walking,
    ChasingCursor,
    Dragged,
    Falling,
    Climbing,
    Happy,
    Eating,
    Sleeping
}

public enum PetFacing
{
    Left,
    Right
}

public enum PetInteractionEvent
{
    Heart,
    SleepZ,
    Landed,
    Clicked,
    CaughtToy,
    AteTreat
}

/// <summary>
/// Deterministic, UI-independent 60 FPS state machine and 2D physics engine for WinPet.
/// Coordinates follow bottom-left Y-up space (ScreenBounds.MinY is the floor, surface.MaxY is the window title bar).
/// </summary>
public sealed class PetBehaviorEngine
{
    public const double Gravity = 1500;
    public const double CursorStopDistance = 65;
    public const double MaxTossSpeed = 900;
    public const double WalkAcceleration = 420;
    public const double WalkDeceleration = 520;
    public const double ChaseAcceleration = 680;

    public Point2D Position { get; private set; }
    public Vector2D Velocity { get; private set; } = Vector2D.Zero;
    public PetState State { get; private set; } = PetState.Idle;
    public PetFacing Facing { get; private set; } = PetFacing.Right;
    public double AnimationPhase { get; private set; }
    public double GaitPhase { get; private set; }
    public double SpeedRatio { get; private set; }
    public double TurnProgress { get; private set; } = 1.0;
    public double HorizontalAcceleration { get; private set; }
    public double SquashY { get; private set; } = 1.0;

    private double _petSize;
    public double PetSize
    {
        get => _petSize;
        set
        {
            _petSize = Math.Max(32, double.IsFinite(value) ? value : 140);
            ClampToScreen();
        }
    }

    private Rect2D _screenBounds;
    public Rect2D ScreenBounds
    {
        get => _screenBounds;
        set
        {
            _screenBounds = value;
            ClampToScreen();
        }
    }

    public PetBehaviorMode BehaviorMode { get; set; }
    public double MovementSpeed { get; set; }
    public List<Rect2D> PerchSurfaces { get; set; } = [];
    public bool PerchOnWindows { get; set; } = true;
    public bool AutonomousLiving { get; set; } = true;

    public double FloorY => _screenBounds.MinY;
    public double MaxX => Math.Max(_screenBounds.MinX, _screenBounds.MaxX - _petSize);
    public double MaxY => Math.Max(_screenBounds.MinY, _screenBounds.MaxY - _petSize);
    public Point2D PetCenter => new(Position.X + _petSize * 0.5, Position.Y + _petSize * 0.5);

    private double _stateTimer;
    private double _stateDuration = 2.5;
    private double _sleepParticleTimer;
    private double _dragIdleTime;
    private double _dropThroughTimer;
    private double _windowLeapCooldown;
    private double? _climbingTargetY;
    private double? _climbingLandingX;
    private Rect2D? _pendingClimbSurface;
    private bool _pendingClimbFromLeft = true;
    private double _pendingClimbLatchY;
    private double? _walkTargetX;
    private double _roamSpeedMultiplier = 1.0;
    private int _idleStreak;
    private ulong _rngState;

    public PetBehaviorEngine(
        Rect2D screenBounds,
        double petSize = 140,
        PetBehaviorMode behaviorMode = PetBehaviorMode.Roam,
        double movementSpeed = 150,
        ulong seed = 0x5EED_CAFE_1234)
    {
        _screenBounds = screenBounds;
        _petSize = Math.Max(32, double.IsFinite(petSize) ? petSize : 140);
        BehaviorMode = behaviorMode;
        MovementSpeed = Math.Max(20, double.IsFinite(movementSpeed) ? movementSpeed : 150);
        _rngState = seed == 0 ? 1UL : seed;

        Position = new Point2D(screenBounds.MidX - _petSize * 0.5, screenBounds.MinY);
        ClampToScreen();
    }

    public List<PetInteractionEvent> Step(
        double rawDt,
        Point2D? cursorLocation = null,
        Point2D? toyLocation = null,
        PetToyKind toyKind = PetToyKind.Ball)
    {
        if (!double.IsFinite(rawDt) || rawDt <= 0) return [];
        var dt = Math.Min(rawDt, 0.1);
        var events = new List<PetInteractionEvent>();
        var prevX = Position.X;
        var prevVx = Velocity.Dx;

        AnimationPhase += dt;
        if (_dropThroughTimer > 0) _dropThroughTimer = Math.Max(0, _dropThroughTimer - dt);
        if (_windowLeapCooldown > 0) _windowLeapCooldown = Math.Max(0, _windowLeapCooldown - dt);
        SquashY += (1.0 - SquashY) * Math.Min(1.0, dt * 10.0);

        switch (State)
        {
            case PetState.Dragged:
                SquashY = 1.08;
                _dragIdleTime += dt;
                if (_dragIdleTime > 0.06)
                {
                    var decay = Math.Max(0, 1.0 - dt * 18.0);
                    Velocity = new Vector2D(Velocity.Dx * decay, Velocity.Dy * decay);
                    if (double.Hypot(Velocity.Dx, Velocity.Dy) < 5) Velocity = Vector2D.Zero;
                }
                UpdateMotionTelemetry(dt, prevX, prevVx);
                return events;

            case PetState.Falling:
                StepFalling(dt, events);
                break;

            case PetState.Climbing:
                StepClimbing(dt, events);
                break;

            case PetState.Sleeping:
                Velocity = Vector2D.Zero;
                var sleepPerch = ActivePerchSurface();
                if (sleepPerch is Rect2D sp)
                {
                    Position = new Point2D(Position.X, sp.MaxY);
                }
                else if (Position.Y > FloorY + 1)
                {
                    State = PetState.Falling;
                    StepFalling(dt, events);
                }
                else
                {
                    Position = new Point2D(Position.X, FloorY);
                }
                _sleepParticleTimer += dt;
                if (_sleepParticleTimer >= 1.8)
                {
                    _sleepParticleTimer = 0;
                    events.Add(PetInteractionEvent.SleepZ);
                }
                break;

            case PetState.Happy:
                StepHappy(dt);
                break;

            case PetState.Eating:
                _stateTimer += dt;
                Velocity = Vector2D.Zero;
                if (_stateTimer >= _stateDuration)
                {
                    State = PetState.Idle;
                    _stateTimer = 0;
                    _stateDuration = 2.0;
                }
                break;

            case PetState.Idle:
            case PetState.Walking:
            case PetState.ChasingCursor:
                var support = ActivePerchSurface();
                var supportY = support?.MaxY ?? FloorY;
                if (Position.Y > supportY + 2)
                {
                    State = PetState.Falling;
                    StepFalling(dt, events);
                }
                else
                {
                    Position = new Point2D(Position.X, supportY);
                    if (toyLocation is Point2D toy)
                    {
                        StepChasingToy(dt, toy, toyKind, support, events);
                    }
                    else
                    {
                        StepGrounded(dt, cursorLocation, support);
                    }
                }
                break;
        }

        ClampToScreen();
        UpdateMotionTelemetry(dt, prevX, prevVx);
        return events;
    }

    public List<PetInteractionEvent> HandleClick()
    {
        if (State == PetState.Sleeping) WakeUp();
        State = PetState.Happy;
        _stateTimer = 0;
        _stateDuration = 1.4;
        Velocity = new Vector2D(0, 260);
        SquashY = 1.22;
        return [PetInteractionEvent.Clicked, PetInteractionEvent.Heart];
    }

    public List<PetInteractionEvent> HandlePetted()
    {
        if (State == PetState.Sleeping) WakeUp();
        State = PetState.Happy;
        _stateTimer = 0;
        _stateDuration = 1.6;
        Velocity = new Vector2D(0, Velocity.Dy);
        SquashY = 0.86;
        return [PetInteractionEvent.Heart];
    }

    public void BeginDrag()
    {
        State = PetState.Dragged;
        Velocity = Vector2D.Zero;
        _dragIdleTime = 0;
        _walkTargetX = null;
        _climbingTargetY = null;
        _climbingLandingX = null;
        _pendingClimbSurface = null;
        SquashY = 1.08;
    }

    public void UpdateDrag(Point2D newPosition, double dt)
    {
        if (State != PetState.Dragged) return;
        _dragIdleTime = 0;
        if (double.IsFinite(dt) && dt > 0.001)
        {
            var clampedDt = Math.Min(dt, 0.1);
            var vx = Math.Clamp((newPosition.X - Position.X) / clampedDt, -MaxTossSpeed, MaxTossSpeed);
            var vy = Math.Clamp((newPosition.Y - Position.Y) / clampedDt, -MaxTossSpeed, MaxTossSpeed);
            Velocity = new Vector2D(Velocity.Dx * 0.4 + vx * 0.6, Velocity.Dy * 0.4 + vy * 0.6);
            if (Math.Abs(vx) > 25)
            {
                Facing = vx >= 0 ? PetFacing.Right : PetFacing.Left;
            }
        }
        Position = newPosition;
        ClampToScreen();
    }

    public void EndDrag()
    {
        if (State != PetState.Dragged) return;
        if (Position.Y > FloorY + 1 || Velocity.Dy > 20)
        {
            State = PetState.Falling;
        }
        else
        {
            Position = new Point2D(Position.X, FloorY);
            Velocity = Vector2D.Zero;
            State = PetState.Idle;
            _stateTimer = 0;
            _stateDuration = 1.8;
            SquashY = 0.82;
        }
    }

    public void ToggleSleep()
    {
        if (State == PetState.Sleeping)
        {
            WakeUp();
        }
        else
        {
            State = PetState.Sleeping;
            Velocity = Vector2D.Zero;
            _walkTargetX = null;
            _climbingTargetY = null;
            _climbingLandingX = null;
            _pendingClimbSurface = null;
            Position = new Point2D(Position.X, FloorY);
            _sleepParticleTimer = 1.5;
            SquashY = 0.9;
        }
    }

    public void WakeUp()
    {
        if (State != PetState.Sleeping) return;
        State = PetState.Idle;
        _stateTimer = 0;
        _stateDuration = 1.8;
        _idleStreak = 0;
        SquashY = 1.12;
    }

    public void SetPosition(Point2D point)
    {
        Position = point;
        ClampToScreen();
    }

    public void ClampToScreen()
    {
        if (_screenBounds.Width <= 0 || _screenBounds.Height <= 0) return;
        var x = double.IsFinite(Position.X) ? Position.X : _screenBounds.MinX;
        var y = double.IsFinite(Position.Y) ? Position.Y : _screenBounds.MinY;
        Position = new Point2D(
            Math.Clamp(x, _screenBounds.MinX, MaxX),
            Math.Clamp(y, _screenBounds.MinY, MaxY));
    }

    private void StepFalling(double dt, List<PetInteractionEvent> events)
    {
        var prevY = Position.Y;
        var vy = Velocity.Dy - Gravity * dt;
        var vx = Velocity.Dx;
        var x = Position.X + vx * dt;
        var y = Position.Y + vy * dt;

        if (x <= _screenBounds.MinX)
        {
            x = _screenBounds.MinX;
            vx = Math.Abs(vx) * 0.45;
            Facing = PetFacing.Right;
        }
        else if (x >= MaxX)
        {
            x = MaxX;
            vx = -Math.Abs(vx) * 0.45;
            Facing = PetFacing.Left;
        }

        if (y >= MaxY)
        {
            y = MaxY;
            if (vy > 0) vy = -vy * 0.25;
        }

        Position = new Point2D(x, y);
        Velocity = new Vector2D(vx, vy);

        // Leap-to-corner-then-climb latch onto floating window edge
        if (_pendingClimbSurface is Rect2D targetSurface)
        {
            if (!PerchOnWindows)
            {
                _pendingClimbSurface = null;
            }
            else
            {
                var climbX = _pendingClimbFromLeft
                    ? Math.Max(_screenBounds.MinX, targetSurface.MinX - _petSize * 0.42)
                    : Math.Min(MaxX, targetSurface.MaxX - _petSize * 0.58);
                var reachedCorner = Position.Y >= targetSurface.MinY - 4;
                var reachedLatch = Position.Y >= _pendingClimbLatchY - 8 || Velocity.Dy <= 40;
                if (reachedCorner && reachedLatch)
                {
                    var landX = _pendingClimbFromLeft
                        ? Math.Min(MaxX, targetSurface.MinX + 24)
                        : Math.Max(_screenBounds.MinX, targetSurface.MaxX - _petSize - 24);
                    Position = new Point2D(climbX, Math.Max(targetSurface.MinY, Position.Y));
                    Facing = _pendingClimbFromLeft ? PetFacing.Right : PetFacing.Left;
                    _climbingTargetY = targetSurface.MaxY;
                    _climbingLandingX = landX;
                    _pendingClimbSurface = null;
                    State = PetState.Climbing;
                    Velocity = new Vector2D(0, MovementSpeed * 0.90);
                    SquashY = 0.88;
                    return;
                }
            }
        }

        // Window top-edge landing
        if (PerchOnWindows && _dropThroughTimer <= 0 && Velocity.Dy <= 0)
        {
            var centerX = PetCenter.X;
            double? landedY = null;
            foreach (var surface in PerchSurfaces)
            {
                var topY = surface.MaxY;
                if (topY <= FloorY + 8 || topY > MaxY) continue;
                if (centerX < surface.MinX + 12 || centerX > surface.MaxX - 12) continue;
                if (prevY >= topY - 4 && Position.Y <= topY)
                {
                    landedY = landedY is null ? topY : Math.Max(landedY.Value, topY);
                }
            }

            if (landedY is double perchY)
            {
                _pendingClimbSurface = null;
                Position = new Point2D(Position.X, perchY);
                Velocity = Vector2D.Zero;
                State = PetState.Idle;
                _stateTimer = 0;
                _stateDuration = 1.8;
                SquashY = 0.76;
                events.Add(PetInteractionEvent.Landed);
                return;
            }
        }

        // Floor landing
        if (Position.Y <= FloorY)
        {
            _pendingClimbSurface = null;
            Position = new Point2D(Position.X, FloorY);
            Velocity = Vector2D.Zero;
            State = PetState.Idle;
            _stateTimer = 0;
            _stateDuration = 1.5;
            SquashY = 0.74;
            events.Add(PetInteractionEvent.Landed);
        }
    }

    private void StepHappy(double dt)
    {
        _stateTimer += dt;
        var supportY = ActivePerchSurface()?.MaxY ?? FloorY;
        if (Position.Y > supportY || Velocity.Dy > 0)
        {
            var vy = Velocity.Dy - Gravity * dt;
            var y = Position.Y + vy * dt;
            if (y <= supportY)
            {
                y = supportY;
                vy = 0;
                SquashY = 0.84;
            }
            Position = new Point2D(Position.X, y);
            Velocity = new Vector2D(Velocity.Dx, vy);
        }

        if (_stateTimer >= _stateDuration && Position.Y <= supportY + 0.5)
        {
            State = PetState.Idle;
            _stateTimer = 0;
            _stateDuration = 2.0;
        }
    }

    private void StepChasingToy(
        double dt,
        Point2D toyLocation,
        PetToyKind toyKind,
        Rect2D? support,
        List<PetInteractionEvent> events)
    {
        var dx = toyLocation.X - PetCenter.X;
        var dy = toyLocation.Y - PetCenter.Y;
        var desiredDir = dx >= 0 ? 1.0 : -1.0;

        if (Math.Abs(dx) <= _petSize * 0.42 && Math.Abs(dy) <= _petSize * 0.75)
        {
            Facing = desiredDir > 0 ? PetFacing.Right : PetFacing.Left;
            _stateTimer = 0;
            if (toyKind == PetToyKind.Treat)
            {
                State = PetState.Eating;
                _stateDuration = 1.8;
                Velocity = Vector2D.Zero;
                SquashY = 0.90;
                events.Add(PetInteractionEvent.AteTreat);
                events.Add(PetInteractionEvent.CaughtToy);
                events.Add(PetInteractionEvent.Heart);
            }
            else
            {
                State = PetState.Happy;
                _stateDuration = 0.42;
                Velocity = new Vector2D(desiredDir * 90, 270);
                SquashY = 1.24;
                events.Add(PetInteractionEvent.CaughtToy);
                events.Add(PetInteractionEvent.Heart);
            }
            return;
        }

        if (toyKind == PetToyKind.Ball &&
            Math.Abs(dx) < _petSize * 0.72 &&
            toyLocation.Y > Position.Y + _petSize * 0.70 &&
            toyLocation.Y < Position.Y + _petSize * 1.95)
        {
            Facing = desiredDir > 0 ? PetFacing.Right : PetFacing.Left;
            State = PetState.Happy;
            _stateTimer = 0;
            _stateDuration = 0.55;
            Velocity = new Vector2D(desiredDir * MovementSpeed * 0.9, 430);
            SquashY = 1.26;
            return;
        }

        if (support is not null && toyLocation.Y < Position.Y - 24)
        {
            TriggerDropFromPerch(toyLocation.X);
            return;
        }

        if (PerchOnWindows &&
            toyLocation.Y > Position.Y + _petSize * 0.85 &&
            WindowSupporting(toyLocation) is Rect2D targetWindow)
        {
            var nearLeft = Math.Abs(PetCenter.X - targetWindow.MinX) <= 65;
            var nearRight = Math.Abs(PetCenter.X - targetWindow.MaxX) <= 65;
            var directlyUnder = PetCenter.X >= targetWindow.MinX && PetCenter.X <= targetWindow.MaxX;

            if (nearLeft || nearRight)
            {
                StartClimbingWindow(targetWindow, nearLeft);
                return;
            }
            if (directlyUnder)
            {
                var distLeft = Math.Abs(PetCenter.X - targetWindow.MinX);
                var distRight = Math.Abs(PetCenter.X - targetWindow.MaxX);
                var edgeDir = distLeft <= distRight ? -1.0 : 1.0;
                var edgeX = edgeDir < 0 ? targetWindow.MinX : targetWindow.MaxX;
                if (Math.Abs(PetCenter.X - edgeX) <= 80)
                {
                    StartClimbingWindow(targetWindow, edgeDir < 0);
                    return;
                }
                State = PetState.ChasingCursor;
                var vx = MoveToward(Velocity.Dx, edgeDir * MovementSpeed * 1.48, ChaseAcceleration * dt);
                Velocity = new Vector2D(vx, 0);
                Facing = edgeDir > 0 ? PetFacing.Right : PetFacing.Left;
                Position = new Point2D(Position.X + vx * dt, Position.Y);
                return;
            }
        }

        if (Math.Abs(dx) <= _petSize * 0.45 && toyLocation.Y > Position.Y + _petSize * 0.75)
        {
            Facing = desiredDir > 0 ? PetFacing.Right : PetFacing.Left;
            State = PetState.Idle;
            Velocity = Vector2D.Zero;
            return;
        }

        var minBoundX = support is Rect2D s1 ? Math.Max(_screenBounds.MinX, s1.MinX) : _screenBounds.MinX;
        var maxBoundX = support is Rect2D s2 ? Math.Min(MaxX, Math.Max(s2.MinX, s2.MaxX - _petSize)) : MaxX;
        var blockedLeft = dx < 0 && Position.X <= minBoundX + 0.5;
        var blockedRight = dx > 0 && Position.X >= maxBoundX - 0.5;

        if (!blockedLeft && !blockedRight)
        {
            State = PetState.ChasingCursor;
            var targetVx = desiredDir * MovementSpeed * 1.48;
            var isReversing = Velocity.Dx * desiredDir < -15;
            var accel = isReversing ? WalkDeceleration * 2.0 : ChaseAcceleration;
            var vx = MoveToward(Velocity.Dx, targetVx, accel * dt);
            Velocity = new Vector2D(vx, 0);
            if (!isReversing || Math.Abs(vx) < 35)
            {
                Facing = desiredDir > 0 ? PetFacing.Right : PetFacing.Left;
            }
            Position = new Point2D(Position.X + vx * dt, Position.Y);
        }
        else if (support is not null && toyLocation.Y < Position.Y - 20)
        {
            Facing = desiredDir > 0 ? PetFacing.Right : PetFacing.Left;
            Position = new Point2D(Position.X + desiredDir * 18, Position.Y);
            State = PetState.Falling;
            Velocity = new Vector2D(desiredDir * 120, 140);
        }
        else
        {
            Facing = desiredDir > 0 ? PetFacing.Right : PetFacing.Left;
            State = PetState.Idle;
            Velocity = Vector2D.Zero;
        }
    }

    private void StepGrounded(double dt, Point2D? cursorLocation, Rect2D? support)
    {
        var minBoundX = support is Rect2D s1 ? Math.Max(_screenBounds.MinX, s1.MinX) : _screenBounds.MinX;
        var maxBoundX = support is Rect2D s2 ? Math.Min(MaxX, Math.Max(s2.MinX, s2.MaxX - _petSize)) : MaxX;

        switch (BehaviorMode)
        {
            case PetBehaviorMode.StayPut:
                State = PetState.Idle;
                Velocity = Vector2D.Zero;
                _walkTargetX = null;
                if (cursorLocation is Point2D c)
                {
                    Facing = c.X >= PetCenter.X ? PetFacing.Right : PetFacing.Left;
                }
                break;

            case PetBehaviorMode.FollowMouse:
                if (cursorLocation is not Point2D cursor)
                {
                    State = PetState.Idle;
                    Velocity = Vector2D.Zero;
                    return;
                }
                if (support is not null && cursor.Y < Position.Y - 70)
                {
                    TriggerDropFromPerch(cursor.X);
                    return;
                }
                var dx = cursor.X - PetCenter.X;
                var desiredDir = dx >= 0 ? 1.0 : -1.0;
                var blockedLeft = dx < 0 && Position.X <= minBoundX + 0.5;
                var blockedRight = dx > 0 && Position.X >= maxBoundX - 0.5;
                if (Math.Abs(dx) > CursorStopDistance && !blockedLeft && !blockedRight)
                {
                    State = PetState.ChasingCursor;
                    var distToStop = Math.Abs(dx) - CursorStopDistance;
                    var easeFactor = Math.Clamp(distToStop / 55.0, 0.28, 1.0);
                    var targetVx = desiredDir * MovementSpeed * 1.35 * easeFactor;
                    var isReversing = Velocity.Dx * desiredDir < -15;
                    var accel = isReversing
                        ? WalkDeceleration * 2.0
                        : Math.Abs(targetVx) > Math.Abs(Velocity.Dx) ? ChaseAcceleration : WalkDeceleration;
                    var vx = MoveToward(Velocity.Dx, targetVx, accel * dt);
                    Velocity = new Vector2D(vx, 0);
                    if (!isReversing || Math.Abs(vx) < 35)
                    {
                        Facing = desiredDir > 0 ? PetFacing.Right : PetFacing.Left;
                    }
                    Position = new Point2D(Position.X + vx * dt, Position.Y);
                }
                else if (blockedLeft || blockedRight)
                {
                    Facing = desiredDir > 0 ? PetFacing.Right : PetFacing.Left;
                    State = PetState.Idle;
                    Velocity = Vector2D.Zero;
                }
                else
                {
                    var vx = MoveToward(Velocity.Dx, 0, WalkDeceleration * 1.35 * dt);
                    Velocity = new Vector2D(vx, 0);
                    if (Math.Abs(vx) < 8)
                    {
                        Velocity = Vector2D.Zero;
                        State = PetState.Idle;
                        Facing = desiredDir > 0 ? PetFacing.Right : PetFacing.Left;
                    }
                    else
                    {
                        if (Math.Abs(vx) < 25) Facing = desiredDir > 0 ? PetFacing.Right : PetFacing.Left;
                        Position = new Point2D(Position.X + vx * dt, Position.Y);
                    }
                }
                break;

            case PetBehaviorMode.Roam:
                StepRoaming(dt, minBoundX, maxBoundX);
                break;
        }
    }

    private void StepRoaming(double dt, double minBoundX, double maxBoundX)
    {
        _stateTimer += dt;
        if (State == PetState.Walking)
        {
            if (_walkTargetX is not double targetX)
            {
                EnterIdle();
                return;
            }
            var clampedTarget = Math.Clamp(targetX, minBoundX, maxBoundX);
            var dx = clampedTarget - Position.X;
            var dist = Math.Abs(dx);
            var arrivalThreshold = Math.Max(3.0, Math.Abs(Velocity.Dx) * dt * 1.15);

            if (dist <= arrivalThreshold)
            {
                Position = new Point2D(clampedTarget, Position.Y);
                SquashY = 0.96;
                EnterIdle();
            }
            else
            {
                var dir = dx > 0 ? 1.0 : -1.0;
                Facing = dir > 0 ? PetFacing.Right : PetFacing.Left;
                var cruise = MovementSpeed * _roamSpeedMultiplier;
                var braking = Math.Sqrt(2.0 * WalkDeceleration * dist);
                var desiredSpeed = Math.Min(cruise, Math.Max(20.0, braking));
                var targetVx = dir * desiredSpeed;
                var rate = (Math.Abs(targetVx) >= Math.Abs(Velocity.Dx) && Velocity.Dx * targetVx >= 0)
                    ? WalkAcceleration
                    : WalkDeceleration;
                var vx = MoveToward(Velocity.Dx, targetVx, rate * dt);
                Velocity = new Vector2D(vx, 0);
                Position = new Point2D(Position.X + vx * dt, Position.Y);

                if (AutonomousLiving &&
                    PerchOnWindows &&
                    _windowLeapCooldown <= 0 &&
                    Position.Y <= FloorY + 2 &&
                    ApproachingWindowEdge(dir) is Rect2D approaching)
                {
                    if (NextUnitRandom() < 0.55)
                    {
                        StartClimbingWindow(approaching, dir > 0);
                    }
                    else
                    {
                        LeapOntoWindow(approaching);
                    }
                }
            }
        }
        else
        {
            State = PetState.Idle;
            Velocity = Vector2D.Zero;
            if (_stateTimer >= _stateDuration)
            {
                if (Position.Y > FloorY + 2 && (_idleStreak >= 2 || NextUnitRandom() < 0.30))
                {
                    var targetX = Position.X + (NextUnitRandom() - 0.5) * 260;
                    TriggerDropFromPerch(targetX);
                    return;
                }

                if (AutonomousLiving &&
                    PerchOnWindows &&
                    _windowLeapCooldown <= 0 &&
                    Position.Y <= FloorY + 2 &&
                    ReachableWindowPerch() is Rect2D targetSurface &&
                    NextUnitRandom() < 0.42)
                {
                    LeapOntoWindow(targetSurface);
                    return;
                }

                if (_idleStreak >= 4 && NextUnitRandom() < 0.25)
                {
                    State = PetState.Sleeping;
                    _sleepParticleTimer = 1.2;
                    _idleStreak = 0;
                }
                else
                {
                    PickNewWalkTarget(minBoundX, maxBoundX);
                }
            }
        }
    }

    private void StartClimbingWindow(Rect2D surface, bool fromLeftSide)
    {
        var climbX = fromLeftSide
            ? Math.Max(_screenBounds.MinX, surface.MinX - _petSize * 0.42)
            : Math.Min(MaxX, surface.MaxX - _petSize * 0.58);
        var landX = fromLeftSide
            ? Math.Min(MaxX, surface.MinX + 24)
            : Math.Max(_screenBounds.MinX, surface.MaxX - _petSize - 24);

        var latchOffset = Math.Min(44, Math.Max(16, surface.Height * 0.14));
        var latchY = Math.Min(surface.MaxY - 24, surface.MinY + latchOffset);

        if (Position.Y < surface.MinY - 8)
        {
            var peakY = Math.Min(MaxY, Math.Max(latchY + 26, Position.Y + 60));
            var riseH = Math.Max(24, peakY - Position.Y);
            var vy = Math.Sqrt(2.0 * Gravity * riseH);
            var tUp = vy / Gravity;
            var remH = Math.Max(0, peakY - latchY);
            var tLatch = Math.Max(0.12, tUp - Math.Sqrt(2.0 * remH / Gravity));
            var vx = Math.Clamp((climbX - Position.X) / tLatch, -420, 420);

            _pendingClimbSurface = surface;
            _pendingClimbFromLeft = fromLeftSide;
            _pendingClimbLatchY = latchY;
            _climbingTargetY = null;
            _climbingLandingX = null;
            Facing = fromLeftSide ? PetFacing.Right : PetFacing.Left;
            Velocity = new Vector2D(vx, vy);
            State = PetState.Falling;
            SquashY = 1.28;
            _walkTargetX = null;
            _idleStreak = 0;
            _windowLeapCooldown = 7.5;
            return;
        }

        _pendingClimbSurface = null;
        Position = new Point2D(climbX, Position.Y);
        Facing = fromLeftSide ? PetFacing.Right : PetFacing.Left;
        _climbingTargetY = surface.MaxY;
        _climbingLandingX = landX;
        State = PetState.Climbing;
        Velocity = new Vector2D(0, MovementSpeed * 0.90);
        _walkTargetX = null;
        _idleStreak = 0;
        _windowLeapCooldown = 7.5;
    }

    private void StepClimbing(double dt, List<PetInteractionEvent> events)
    {
        if (!PerchOnWindows ||
            _climbingTargetY is not double targetY ||
            _climbingLandingX is not double landX ||
            !PerchSurfaces.Exists(s => Math.Abs(s.MaxY - targetY) <= 18))
        {
            _climbingTargetY = null;
            _climbingLandingX = null;
            State = PetState.Falling;
            return;
        }

        var climbSpeed = Math.Max(55, MovementSpeed * 0.90);
        Velocity = new Vector2D(0, climbSpeed);
        Position = new Point2D(Position.X, Position.Y + climbSpeed * dt);
        var stridePixels = Math.Max(60, _petSize * 0.95);
        GaitPhase = (GaitPhase + (climbSpeed * dt / stridePixels)) % 1.0;

        if (Position.Y >= targetY)
        {
            Position = new Point2D(Math.Clamp(landX, _screenBounds.MinX, MaxX), targetY);
            _climbingTargetY = null;
            _climbingLandingX = null;
            Velocity = Vector2D.Zero;
            State = PetState.Idle;
            _stateTimer = 0;
            _stateDuration = 1.6;
            SquashY = 0.80;
            events.Add(PetInteractionEvent.Landed);
        }
    }

    private void LeapOntoWindow(Rect2D surface)
    {
        var minLandX = surface.MinX + 20;
        var maxLandX = Math.Max(minLandX, surface.MaxX - _petSize - 20);
        var preferredX = PetCenter.X < surface.MidX
            ? Math.Min(maxLandX, minLandX + 45)
            : Math.Max(minLandX, maxLandX - 45);
        var landingX = Math.Clamp(preferredX, minLandX, maxLandX);

        var targetTopY = surface.MaxY;
        var peakY = Math.Min(MaxY, Math.Max(targetTopY + 65, Position.Y + 90));
        var riseH = Math.Max(20, peakY - Position.Y);
        var fallH = Math.Max(10, peakY - targetTopY);

        var vy = Math.Sqrt(2.0 * Gravity * riseH);
        var tUp = vy / Gravity;
        var tDown = Math.Sqrt(2.0 * fallH / Gravity);
        var totalTime = Math.Max(0.25, tUp + tDown);
        var vx = Math.Clamp((landingX - Position.X) / totalTime, -520, 520);

        Facing = vx >= 0 ? PetFacing.Right : PetFacing.Left;
        Velocity = new Vector2D(vx, vy);
        State = PetState.Falling;
        SquashY = 1.26;
        _walkTargetX = null;
        _idleStreak = 0;
        _windowLeapCooldown = 7.5;
    }

    private Rect2D? WindowSupporting(Point2D point)
    {
        Rect2D? best = null;
        foreach (var surface in PerchSurfaces)
        {
            var topY = surface.MaxY;
            if (topY <= Position.Y + 30 || topY > MaxY + 20) continue;
            if (point.X < surface.MinX - 40 || point.X > surface.MaxX + 40) continue;
            if (point.Y >= topY - 60 && point.Y <= topY + 180)
            {
                if (best is null || topY < best.Value.MaxY) best = surface;
            }
        }
        return best;
    }

    private Rect2D? ApproachingWindowEdge(double movingDir)
    {
        var centerX = PetCenter.X;
        foreach (var surface in PerchSurfaces)
        {
            var topY = surface.MaxY;
            if (topY <= FloorY + 35 || topY > MaxY - 12) continue;
            if (surface.Width < _petSize * 1.15) continue;
            if (movingDir > 0 && centerX >= surface.MinX - 110 && centerX <= surface.MinX + 20) return surface;
            if (movingDir < 0 && centerX >= surface.MaxX - 20 && centerX <= surface.MaxX + 110) return surface;
        }
        return null;
    }

    private Rect2D? ReachableWindowPerch()
    {
        var centerX = PetCenter.X;
        Rect2D? best = null;
        var bestDist = double.MaxValue;
        foreach (var surface in PerchSurfaces)
        {
            var topY = surface.MaxY;
            if (topY <= FloorY + 35 || topY > MaxY - 12) continue;
            if (surface.Width < _petSize * 1.15) continue;
            if (centerX >= surface.MinX - 260 && centerX <= surface.MaxX + 260)
            {
                var dist = Math.Abs(centerX - surface.MidX);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    best = surface;
                }
            }
        }
        return best;
    }

    private void TriggerDropFromPerch(double targetX)
    {
        var dx = targetX - PetCenter.X;
        var vx = Math.Clamp(dx * 1.1, -240, 240);
        Facing = dx >= 0 ? PetFacing.Right : PetFacing.Left;
        _dropThroughTimer = 0.65;
        State = PetState.Falling;
        Velocity = new Vector2D(vx, 170);
        SquashY = 1.20;
        _walkTargetX = null;
        _idleStreak = 0;
    }

    private Rect2D? ActivePerchSurface()
    {
        if (!PerchOnWindows || _dropThroughTimer > 0) return null;
        var centerX = PetCenter.X;
        Rect2D? best = null;
        foreach (var surface in PerchSurfaces)
        {
            var topY = surface.MaxY;
            if (topY <= FloorY + 8 || topY > MaxY) continue;
            if (centerX < surface.MinX + 10 || centerX > surface.MaxX - 10) continue;
            if (Math.Abs(Position.Y - topY) <= 6)
            {
                if (best is null || topY > best.Value.MaxY) best = surface;
            }
        }
        return best;
    }

    private void EnterIdle()
    {
        State = PetState.Idle;
        Velocity = Vector2D.Zero;
        _walkTargetX = null;
        _stateTimer = 0;
        _stateDuration = 1.5 + NextUnitRandom() * 3.5;
        _idleStreak++;
    }

    private void PickNewWalkTarget(double minBoundX, double maxBoundX)
    {
        var span = maxBoundX - minBoundX;
        if (span <= 20)
        {
            EnterIdle();
            return;
        }
        var candidate = minBoundX + NextUnitRandom() * span;
        if (Math.Abs(candidate - Position.X) < Math.Min(80, span * 0.4))
        {
            var midX = (minBoundX + maxBoundX) * 0.5;
            candidate = Position.X < midX ? maxBoundX - 10 : minBoundX + 10;
            candidate = Math.Clamp(candidate, minBoundX, maxBoundX);
        }
        _walkTargetX = candidate;
        _roamSpeedMultiplier = 0.78 + NextUnitRandom() * 0.40;
        Facing = candidate >= Position.X ? PetFacing.Right : PetFacing.Left;
        State = PetState.Walking;
        _stateTimer = 0;
    }

    private void UpdateMotionTelemetry(double dt, double prevX, double prevVx)
    {
        var deltaX = Position.X - prevX;
        var actualDeltaX = Math.Abs(deltaX);
        var facingSign = Facing == PetFacing.Right ? 1.0 : -1.0;

        if ((State == PetState.Walking || State == PetState.ChasingCursor) &&
            actualDeltaX > 0.0001 &&
            deltaX * facingSign >= 0)
        {
            var strideLength = Math.Max(36, _petSize * (State == PetState.ChasingCursor ? 0.96 : 0.82));
            GaitPhase = (GaitPhase + actualDeltaX / strideLength) % 10_000.0;
        }

        var targetSpeedRatio = Math.Min(2.0, Math.Abs(Velocity.Dx) / Math.Max(1, MovementSpeed));
        SpeedRatio += (targetSpeedRatio - SpeedRatio) * Math.Min(1.0, dt * 14.0);
        if (SpeedRatio < 0.005) SpeedRatio = 0;

        var rawAccel = Math.Clamp((Velocity.Dx - prevVx) / Math.Max(0.001, dt), -1200, 1200);
        HorizontalAcceleration += (rawAccel - HorizontalAcceleration) * Math.Min(1.0, dt * 12.0);
        if (Math.Abs(HorizontalAcceleration) < 1.0 && Math.Abs(Velocity.Dx) < 0.5)
        {
            HorizontalAcceleration = 0;
        }

        var targetTurn = Facing == PetFacing.Right ? 1.0 : -1.0;
        TurnProgress = MoveToward(TurnProgress, targetTurn, dt * 16.0);
    }

    private static double MoveToward(double current, double target, double maxDelta)
    {
        if (Math.Abs(target - current) <= maxDelta) return target;
        return current + (target > current ? maxDelta : -maxDelta);
    }

    private double NextUnitRandom()
    {
        _rngState ^= _rngState >> 12;
        _rngState ^= _rngState << 25;
        _rngState ^= _rngState >> 27;
        var result = unchecked(_rngState * 2685821657736338717UL);
        return (result >> 11) / (double)(1UL << 53);
    }
}
