namespace AudioControl.Core;

// Desktop coordinates in physical pixels. Dpi preserves the logical size across displays.
public sealed record WindowPlacement(int X, int Y, int Width, int Height, int Dpi = 96, bool Maximized = false);
