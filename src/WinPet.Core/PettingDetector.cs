namespace WinPet.Core;

/// <summary>
/// 120Hz-safe back-and-forth cursor rubbing gesture detector for petting the companion.
/// </summary>
public sealed class PettingDetector
{
    private Point2D? _lastPoint;
    private double _lastTimestamp = -1;
    private Vector2D? _lastDirection;
    private int _reversalCount;
    private double _accumulatedDistance;
    private double _lastTriggerTime = -100;

    public double MinSegmentDistance { get; init; } = 8.0;
    public double RequiredDistance { get; init; } = 85.0;
    public int RequiredReversals { get; init; } = 2;
    public double IdleResetSeconds { get; init; } = 0.65;
    public double CooldownSeconds { get; init; } = 0.85;

    public bool RecordPoint(Point2D point, double timestamp)
    {
        if (!double.IsFinite(point.X) || !double.IsFinite(point.Y) || !double.IsFinite(timestamp))
        {
            return false;
        }

        if (_lastPoint is null || timestamp - _lastTimestamp > IdleResetSeconds)
        {
            Reset(point, timestamp);
            return false;
        }

        var dx = point.X - _lastPoint.Value.X;
        var dy = point.Y - _lastPoint.Value.Y;
        var dist = double.Hypot(dx, dy);
        if (dist < MinSegmentDistance)
        {
            return false;
        }

        var dir = new Vector2D(dx / dist, dy / dist);
        if (_lastDirection is Vector2D prevDir)
        {
            var dot = prevDir.Dx * dir.Dx + prevDir.Dy * dir.Dy;
            if (dot < -0.35)
            {
                _reversalCount++;
                _lastDirection = dir;
            }
            else if (dot > 0.2)
            {
                _lastDirection = dir;
            }
        }
        else
        {
            _lastDirection = dir;
        }

        _accumulatedDistance += dist;
        _lastPoint = point;
        _lastTimestamp = timestamp;

        if (_reversalCount >= RequiredReversals &&
            _accumulatedDistance >= RequiredDistance &&
            timestamp - _lastTriggerTime >= CooldownSeconds)
        {
            _lastTriggerTime = timestamp;
            Reset(point, timestamp);
            return true;
        }

        return false;
    }

    public void Reset()
    {
        _lastPoint = null;
        _lastTimestamp = -1;
        _lastDirection = null;
        _reversalCount = 0;
        _accumulatedDistance = 0;
    }

    private void Reset(Point2D point, double timestamp)
    {
        _lastPoint = point;
        _lastTimestamp = timestamp;
        _lastDirection = null;
        _reversalCount = 0;
        _accumulatedDistance = 0;
    }
}
