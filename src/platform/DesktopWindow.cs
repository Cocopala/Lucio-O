using System;
using Godot;
using LucioO.Platform.Win32;

namespace LucioO.Platform;

/// <summary>
/// Owns the OS window: a transparent, borderless, always-on-top window covering the primary
/// screen's usable area (taskbar excluded). Everywhere outside the interactive region, mouse
/// input passes through to whatever is underneath, so the pet never blocks the desktop.
/// </summary>
/// <remarks>
/// Click-through is done by toggling WS_EX_TRANSPARENT on a layered window as the cursor enters and
/// leaves the pet, not with Godot's passthrough polygon: on Windows that polygon becomes a window
/// region (SetWindowRgn), which also clips drawing, so effects outside the pet would be cut off.
/// </remarks>
public partial class DesktopWindow : Node
{
	/// <summary>Window rectangle in screen pixels. Logic coordinates are relative to its origin.</summary>
	public Rect2I ScreenRect { get; private set; }

	/// <summary>
	/// The primary monitor's top-left in Godot screen coordinates. Godot puts its screen origin at the
	/// top-left of all monitors together; Win32 APIs use the primary monitor's top-left. With a monitor
	/// left of or above the primary one the two differ, so Win32 positions are converted with this
	/// (see <see cref="LucioO.Core.ScreenSpace"/>).
	/// </summary>
	public Vector2I NativeOffset { get; private set; }

	private Vector2[]? _petRegion;
	private bool _capturing;
	private IntPtr _hwnd;
	private long _baseExStyle;
	private bool _interactive = true;
	private double _sinceRectCheck;

	/// <summary>How often (s) to check that nothing (a fullscreen game switching resolution) resized the window.</summary>
	private const double RectCheckInterval = 1.0;

	public override void _Ready()
	{
		Window window = GetWindow();
		window.Borderless = true;
		window.AlwaysOnTop = true;
		window.Transparent = true;
		window.TransparentBg = true;

		int screen = DisplayServer.GetPrimaryScreen();
		NativeOffset = DisplayServer.ScreenGetPosition(screen);
		Rect2I usable = DisplayServer.ScreenGetUsableRect(screen);
		var full = new Rect2I(DisplayServer.ScreenGetPosition(screen), DisplayServer.ScreenGetSize(screen));
		if (usable == full)
		{
			// Happens with an auto-hidden taskbar. A borderless window that exactly covers the
			// monitor can be promoted to exclusive fullscreen, which breaks per-pixel transparency.
			usable.Size -= new Vector2I(0, 1);
		}

		window.Position = usable.Position;
		window.Size = usable.Size;
		ScreenRect = usable;

		_hwnd = (IntPtr)DisplayServer.WindowGetNativeHandle(DisplayServer.HandleType.WindowHandle);
		if (_hwnd != IntPtr.Zero)
		{
			// Layered with full opacity keeps per-pixel transparency and lets WS_EX_TRANSPARENT pass clicks through.
			_baseExStyle = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GwlExStyle).ToInt64() & ~NativeMethods.WsExTransparent | NativeMethods.WsExLayered;
			NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GwlExStyle, new IntPtr(_baseExStyle));
			NativeMethods.SetLayeredWindowAttributes(_hwnd, 0, 255, NativeMethods.LwaAlpha);
		}
		// Until the pet reports its region, the full-screen window must not swallow clicks.
		SetInteractive(false);
	}

	public override void _Process(double delta)
	{
		bool overPet = _petRegion is not null && Geometry2D.IsPointInPolygon(MouseLocalPosition(), _petRegion);
		SetInteractive(_capturing || overPet);

		_sinceRectCheck += delta;
		if (_sinceRectCheck >= RectCheckInterval)
		{
			_sinceRectCheck = 0;
			RestoreRect();
		}
	}

	/// <summary>
	/// A fullscreen game changing the display mode makes Windows shrink and move the window; put it
	/// back, or the pet would be stuck drawing into a small box in the middle of the screen.
	/// </summary>
	private void RestoreRect()
	{
		Window window = GetWindow();
		if (window.Mode == Window.ModeEnum.Minimized)
		{
			window.Mode = Window.ModeEnum.Windowed;
		}
		if (window.Position != ScreenRect.Position || window.Size != ScreenRect.Size)
		{
			window.Position = ScreenRect.Position;
			window.Size = ScreenRect.Size;
		}
	}

	/// <summary>Cursor position in window-local coordinates, valid even when the window is click-through.</summary>
	public Vector2 MouseLocalPosition() => DisplayServer.MouseGetPosition() - ScreenRect.Position;

	/// <summary>
	/// Only this polygon (window-local) receives mouse input; everything else clicks through.
	/// </summary>
	public void SetInteractiveRegion(Vector2[] polygon)
	{
		if (polygon.Length < 3)
		{
			throw new ArgumentException("Interactive region needs at least 3 points.", nameof(polygon));
		}
		_petRegion = polygon;
	}

	/// <summary>No mouse input anywhere (the pet is hidden) until the next <see cref="SetInteractiveRegion"/>.</summary>
	public void ClearInteractiveRegion()
	{
		_petRegion = null;
		_capturing = false;
	}

	/// <summary>
	/// While dragging, the whole window takes the mouse so a fast drag cannot slip off the pet
	/// and lose the release.
	/// </summary>
	public void BeginCapture()
	{
		_capturing = true;
		SetInteractive(true);
	}

	public void EndCapture() => _capturing = false;

	private void SetInteractive(bool interactive)
	{
		if (interactive == _interactive || _hwnd == IntPtr.Zero)
		{
			return;
		}
		_interactive = interactive;
		long style = interactive ? _baseExStyle : _baseExStyle | NativeMethods.WsExTransparent;
		NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GwlExStyle, new IntPtr(style));
	}
}
