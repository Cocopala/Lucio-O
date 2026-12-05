using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Godot;
using LucioO.Core;
using LucioO.Platform.Win32;

namespace LucioO.Platform;

/// <summary>
/// Polls the visible top-level windows of other apps and reports the ones the pet can ride as
/// window-local rectangles. Skips our own window, minimized/cloaked/tool windows, tiny windows,
/// windows that nearly fill the screen (maximized), and windows mostly hidden behind ones above them.
/// </summary>
public partial class WindowTracker : Node
{
	[Export] public bool Enabled { get; set; } = true;
	[Export] public float PollInterval { get; set; } = 0.1f;
	[Export] public Vector2 MinWindowSize { get; set; } = new(200f, 120f);
	/// <summary>Windows covering more than this fraction of the screen are treated as background, not walls.</summary>
	[Export] public float MaxScreenCoverage { get; set; } = 0.85f;
	/// <summary>Windows hidden more than this fraction behind a single higher window are skipped.</summary>
	[Export] public float MaxOcclusion { get; set; } = 0.35f;
	/// <summary>Windows whose area is less than this fraction on screen (e.g. the taskbar, off-screen windows) are skipped.</summary>
	[Export] public float MinOnScreenFraction { get; set; } = 0.5f;
	[Export] public int MaxWindows { get; set; } = 12;

	/// <summary>Raised only when the set of rideable windows or their rectangles changed.</summary>
	public event Action<IReadOnlyList<ObstacleRect>>? WindowsChanged;

	private readonly List<Rect2> _higher = new();
	private readonly List<ObstacleRect> _found = new();
	private List<ObstacleRect> _reported = new();
	// Held in a field so the GC cannot collect the delegate while native code still calls it.
	private NativeMethods.EnumWindowsProc? _callback;
	private Rect2I _screen;
	private Vector2I _nativeOffset;
	private IntPtr _ownWindow;
	private float _untilPoll;
	private bool _running;
	private bool _log;

	/// <param name="screenRect">The pet window's rectangle, Godot screen coordinates.</param>
	/// <param name="nativeOffset">Primary monitor's position in Godot screen coordinates (<see cref="DesktopWindow.NativeOffset"/>).</param>
	public void Begin(Rect2I screenRect, Vector2I nativeOffset)
	{
		if (!OperatingSystem.IsWindows())
		{
			return;
		}
		_screen = screenRect;
		_nativeOffset = nativeOffset;
		_ownWindow = (IntPtr)DisplayServer.WindowGetNativeHandle(DisplayServer.HandleType.WindowHandle);
		_callback = OnWindow;
		// Run with `-- --debug-windows` to print what is detected.
		_log = Array.IndexOf(OS.GetCmdlineUserArgs(), "--debug-windows") >= 0;
		if (_log)
		{
			GD.Print($"[windows] screen={_screen} nativeOffset={_nativeOffset}");
		}
		_running = true;
	}

	public override void _Process(double delta)
	{
		if (!_running || !Enabled)
		{
			return;
		}
		_untilPoll -= (float)delta;
		if (_untilPoll > 0f)
		{
			return;
		}
		_untilPoll = PollInterval;

		_higher.Clear();
		_found.Clear();
		NativeMethods.EnumWindows(_callback!, IntPtr.Zero);

		if (!SameAs(_reported, _found))
		{
			_reported = new List<ObstacleRect>(_found);
			if (_log)
			{
				GD.Print($"[windows] {_reported.Count}: {string.Join(" | ", _reported)}");
			}
			WindowsChanged?.Invoke(_reported);
		}
	}

	/// <summary>Called for each top-level window, front to back.</summary>
	private bool OnWindow(IntPtr hWnd, IntPtr lParam)
	{
		if (hWnd == _ownWindow || !NativeMethods.IsWindowVisible(hWnd) || NativeMethods.IsIconic(hWnd))
		{
			return true;
		}
		long exStyle = NativeMethods.GetWindowLongPtr(hWnd, NativeMethods.GwlExStyle).ToInt64();
		if ((exStyle & (NativeMethods.WsExToolWindow | NativeMethods.WsExTransparent | NativeMethods.WsExNoActivate)) != 0)
		{
			return true;
		}
		if (NativeMethods.DwmGetWindowAttribute(hWnd, NativeMethods.DwmwaCloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
		{
			return true;
		}
		// The extended frame bounds exclude the invisible resize border/shadow that GetWindowRect includes.
		if (NativeMethods.DwmGetWindowAttribute(hWnd, NativeMethods.DwmwaExtendedFrameBounds, out NativeMethods.Rect r, Marshal.SizeOf<NativeMethods.Rect>()) != 0)
		{
			return true;
		}

		// DWM reports Windows screen coordinates; everything else here is Godot screen coordinates.
		Rect2 screenRect = ScreenSpace.NativeToGodot(new Rect2(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top), _nativeOffset);
		float area = screenRect.Size.X * screenRect.Size.Y;
		if (area <= 0f)
		{
			return true;
		}

		var screen = new Rect2(_screen.Position, _screen.Size);
		bool untitled = NativeMethods.GetWindowTextLength(hWnd) == 0;
		bool tooSmall = screenRect.Size.X < MinWindowSize.X || screenRect.Size.Y < MinWindowSize.Y;
		bool background = area >= MaxScreenCoverage * screen.Size.X * screen.Size.Y;
		bool offScreen = screenRect.Intersection(screen).Area < MinOnScreenFraction * area;
		bool hidden = IsMostlyHidden(screenRect, area);

		// Every titled window hides what is behind it, even ones we do not ride (e.g. a maximized editor).
		if (!untitled && !tooSmall)
		{
			_higher.Add(screenRect);
		}

		if (!untitled && !tooSmall && !background && !offScreen && !hidden && _found.Count < MaxWindows)
		{
			var local = new Rect2(screenRect.Position - _screen.Position, screenRect.Size);
			_found.Add(new ObstacleRect(hWnd.ToInt64(), local));
		}
		return true;
	}

	private bool IsMostlyHidden(Rect2 rect, float area)
	{
		foreach (Rect2 above in _higher)
		{
			if (rect.Intersection(above).Area >= MaxOcclusion * area)
			{
				return true;
			}
		}
		return false;
	}

	private static bool SameAs(List<ObstacleRect> a, List<ObstacleRect> b)
	{
		if (a.Count != b.Count)
		{
			return false;
		}
		for (int i = 0; i < a.Count; i++)
		{
			if (a[i] != b[i])
			{
				return false;
			}
		}
		return true;
	}
}
