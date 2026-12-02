namespace SnapKit;

public enum SelectionEdge
{
    Move,
    NorthWest,
    North,
    NorthEast,
    East,
    SouthEast,
    South,
    SouthWest,
    West
}

public static class SelectionAdjust
{
    public const int MinSize = 16;

    public static IntRect Apply(IntRect start, SelectionEdge edge, int dx, int dy, int boundsWidth, int boundsHeight)
    {
        if (edge == SelectionEdge.Move)
            return new IntRect(start.X + dx, start.Y + dy, start.Width, start.Height).Clamp(boundsWidth, boundsHeight, MinSize);

        int min = Math.Min(MinSize, Math.Min(Math.Max(1, boundsWidth), Math.Max(1, boundsHeight)));
        int left = start.X;
        int top = start.Y;
        int right = start.Right;
        int bottom = start.Bottom;
        switch (edge)
        {
            case SelectionEdge.NorthWest:
                left = Math.Clamp(start.X + dx, 0, start.Right - min);
                top = Math.Clamp(start.Y + dy, 0, start.Bottom - min);
                break;
            case SelectionEdge.North:
                top = Math.Clamp(start.Y + dy, 0, start.Bottom - min);
                break;
            case SelectionEdge.NorthEast:
                right = Math.Clamp(start.Right + dx, start.X + min, boundsWidth);
                top = Math.Clamp(start.Y + dy, 0, start.Bottom - min);
                break;
            case SelectionEdge.East:
                right = Math.Clamp(start.Right + dx, start.X + min, boundsWidth);
                break;
            case SelectionEdge.SouthEast:
                right = Math.Clamp(start.Right + dx, start.X + min, boundsWidth);
                bottom = Math.Clamp(start.Bottom + dy, start.Y + min, boundsHeight);
                break;
            case SelectionEdge.South:
                bottom = Math.Clamp(start.Bottom + dy, start.Y + min, boundsHeight);
                break;
            case SelectionEdge.SouthWest:
                left = Math.Clamp(start.X + dx, 0, start.Right - min);
                bottom = Math.Clamp(start.Bottom + dy, start.Y + min, boundsHeight);
                break;
            case SelectionEdge.West:
                left = Math.Clamp(start.X + dx, 0, start.Right - min);
                break;
        }

        return new IntRect(left, top, Math.Max(min, right - left), Math.Max(min, bottom - top));
    }

    /// <summary>
    /// Repositions an in-progress selection rectangle (e.g., while holding Space during drag)
    /// within the monitor bounds while shifting the drag anchor by the exact clamped delta so
    /// releasing Space resumes resizing seamlessly.
    /// </summary>
    public static (int StartX, int StartY, int DragX, int DragY) MoveDuringDrag(
        int startX,
        int startY,
        int dragX,
        int dragY,
        int dragW,
        int dragH,
        int dx,
        int dy,
        int boundsWidth,
        int boundsHeight)
    {
        int maxX = Math.Max(0, boundsWidth - dragW);
        int maxY = Math.Max(0, boundsHeight - dragH);
        int nextX = Math.Clamp(dragX + dx, 0, maxX);
        int nextY = Math.Clamp(dragY + dy, 0, maxY);
        int appliedDx = nextX - dragX;
        int appliedDy = nextY - dragY;
        return (startX + appliedDx, startY + appliedDy, nextX, nextY);
    }
}
