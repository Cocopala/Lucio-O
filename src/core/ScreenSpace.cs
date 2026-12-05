using Godot;

namespace LucioO.Core;

/// <summary>
/// Converts between the two screen coordinate systems a multi-monitor desktop has. Win32 ("native")
/// puts (0, 0) at the primary monitor's top-left, so monitors left of or above it have negative
/// coordinates. Godot puts (0, 0) at the top-left of all monitors together. The primary monitor sits at
/// <c>offset</c> in Godot's system (DisplayServer.ScreenGetPosition of the primary screen); with a
/// single monitor, or the primary one at the top-left, the offset is zero and the systems agree.
/// "Native" here means physical pixels, which is what DWM frame bounds and desktop icon positions are in.
/// On the primary monitor physical pixels equal Godot's (system-DPI) pixels, so the conversion is exact
/// there; on other monitors with a different DPI it is not, which is fine while the pet stays on the
/// primary monitor.
/// </summary>
public static class ScreenSpace
{
	public static Vector2 NativeToGodot(Vector2 native, Vector2I offset) => native + offset;

	public static Vector2 GodotToNative(Vector2 godot, Vector2I offset) => godot - offset;

	public static Rect2 NativeToGodot(Rect2 native, Vector2I offset) => new(native.Position + offset, native.Size);
}
