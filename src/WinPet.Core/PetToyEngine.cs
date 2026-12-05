namespace WinPet.Core;

public enum PetToyKind
{
    Ball,
    Treat
}

public enum PetToyEvent
{
    Bounced,
    Caught,
    Consumed,
    Expired
}

/// <summary>
/// 2D physics simulation for interactive desktop toys (throwable bouncing ball and biscuit treat).
/// </summary>
public sealed class PetToyEngine
{
    public const double Gravity = 1350;
    public const int MaxBats = 4;

    public PetToyKind Kind { get; }
    public Point2D Position { get; private set; }
    public Vector2D Velocity { get; private set; }
    public double Radius { get; }
    public double Rotation { get; private set; }
    public double SquashY { get; private set; } = 1.0;
    public bool IsActive { get; private set; } = true;
    public bool IsDragged { get; private set; }
    public Rect2D ScreenBounds { get; set; }
    public List<Rect2D> PerchSurfaces { get; set; } = [];

    private double _lifetime;
    private readonly double _maxLifetime;
    private double _catchCooldown;
    private int _batCount;

    public Point2D Center => new(Position.X + Radius, Position.Y + Radius);

    public PetToyEngine(
        PetToyKind kind,
        Point2D position,
        Vector2D velocity,
        Rect2D screenBounds,
        double radius = 18)
    {
        Kind = kind;
        Position = position;
        Velocity = velocity;
        ScreenBounds = screenBounds;
        Radius = Math.Max(10, radius);
        _maxLifetime = kind == PetToyKind.Ball ? 22.0 : 28.0;
    }

    public List<PetToyEvent> Step(double rawDt)
    {
        if (!IsActive || !double.IsFinite(rawDt) || rawDt <= 0)
        {
            return [];
        }

        var dt = Math.Min(rawDt, 0.08);
        var events = new List<PetToyEvent>();

        if (_catchCooldown > 0)
        {
            _catchCooldown = Math.Max(0, _catchCooldown - dt);
        }

        if (IsDragged)
        {
            SquashY += (1.0 - SquashY) * Math.Min(1.0, dt * 14.0);
            return events;
        }

        _lifetime += dt;
        if (_lifetime >= _maxLifetime)
        {
            IsActive = false;
            events.Add(PetToyEvent.Expired);
            return events;
        }

        SquashY += (1.0 - SquashY) * Math.Min(1.0, dt * 12.0);

        var prevY = Position.Y;
        var vy = Velocity.Dy - Gravity * dt;
        var vx = Velocity.Dx;
        var x = Position.X + vx * dt;
        var y = Position.Y + vy * dt;

        var restitution = Kind == PetToyKind.Ball ? 0.68 : 0.25;
        var friction = Kind == PetToyKind.Ball ? 0.992 : 0.92;

        // Horizontal wall bounces
        var minX = ScreenBounds.MinX;
        var maxX = Math.Max(minX, ScreenBounds.MaxX - Radius * 2);
        if (x <= minX)
        {
            x = minX;
            vx = Math.Abs(vx) * 0.72;
        }
        else if (x >= maxX)
        {
            x = maxX;
            vx = -Math.Abs(vx) * 0.72;
        }

        // Window top-edge bounce/rest
        var landedOnSurface = false;
        if (vy <= 0)
        {
            var centerX = x + Radius;
            double? hitY = null;
            foreach (var surface in PerchSurfaces)
            {
                if (surface.MaxY <= ScreenBounds.MinY + 8) continue;
                if (centerX < surface.MinX + 4 || centerX > surface.MaxX - 4) continue;
                if (prevY >= surface.MaxY - 4 && y <= surface.MaxY)
                {
                    hitY = hitY is null ? surface.MaxY : Math.Max(hitY.Value, surface.MaxY);
                }
            }

            if (hitY is double surfaceY)
            {
                y = surfaceY;
                if (Math.Abs(vy) > 95)
                {
                    vy = Math.Abs(vy) * restitution;
                    SquashY = Kind == PetToyKind.Ball ? 0.74 : 0.88;
                    events.Add(PetToyEvent.Bounced);
                }
                else
                {
                    vy = 0;
                    vx *= friction;
                    if (Math.Abs(vx) < 8) vx = 0;
                }
                landedOnSurface = true;
            }
        }

        // Floor bounce/rest
        if (!landedOnSurface && y <= ScreenBounds.MinY)
        {
            y = ScreenBounds.MinY;
            if (Math.Abs(vy) > 95)
            {
                vy = Math.Abs(vy) * restitution;
                SquashY = Kind == PetToyKind.Ball ? 0.72 : 0.88;
                events.Add(PetToyEvent.Bounced);
            }
            else
            {
                vy = 0;
                vx *= friction;
                if (Math.Abs(vx) < 8) vx = 0;
            }
        }

        if (Kind == PetToyKind.Ball)
        {
            Rotation -= (vx * dt) / Math.Max(8, Radius);
        }

        Position = new Point2D(x, y);
        Velocity = new Vector2D(vx, vy);
        return events;
    }

    public void BeginDrag()
    {
        IsDragged = true;
        Velocity = Vector2D.Zero;
        _lifetime = 0;
        _batCount = 0;
    }

    public void UpdateDrag(Point2D newPosition, double dt)
    {
        if (!IsDragged) return;
        if (double.IsFinite(dt) && dt > 0.001)
        {
            var clampedDt = Math.Min(dt, 0.1);
            var vx = Math.Clamp((newPosition.X - Position.X) / clampedDt, -1100, 1100);
            var vy = Math.Clamp((newPosition.Y - Position.Y) / clampedDt, -1100, 1100);
            Velocity = new Vector2D(Velocity.Dx * 0.35 + vx * 0.65, Velocity.Dy * 0.35 + vy * 0.65);
        }
        Position = newPosition;
    }

    public void EndDrag()
    {
        IsDragged = false;
    }

    public List<PetToyEvent> HandlePetCatch(PetFacing petFacing)
    {
        if (!IsActive || IsDragged || _catchCooldown > 0)
        {
            return [];
        }

        if (Kind == PetToyKind.Treat)
        {
            IsActive = false;
            return [PetToyEvent.Caught, PetToyEvent.Consumed];
        }

        _batCount++;
        if (_batCount >= MaxBats)
        {
            IsActive = false;
            return [PetToyEvent.Caught, PetToyEvent.Expired];
        }

        var dir = petFacing == PetFacing.Right ? 1.0 : -1.0;
        Velocity = new Vector2D(dir * 320, 440);
        SquashY = 0.72;
        _catchCooldown = 0.35;
        return [PetToyEvent.Caught];
    }
}
