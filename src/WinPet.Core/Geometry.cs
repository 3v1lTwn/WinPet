namespace WinPet.Core;

public readonly record struct Point2D(double X, double Y)
{
    public static Point2D Zero => new(0, 0);
}

public readonly record struct Vector2D(double Dx, double Dy)
{
    public static Vector2D Zero => new(0, 0);
}

/// <summary>
/// Axis-aligned rectangle in bottom-left Y-up physics space (MinY = bottom / floor, MaxY = top / title bar).
/// </summary>
public readonly record struct Rect2D(double X, double Y, double Width, double Height)
{
    public double MinX => X;
    public double MaxX => X + Width;
    public double MidX => X + Width * 0.5;
    public double MinY => Y;
    public double MaxY => Y + Height;
    public double MidY => Y + Height * 0.5;
}
