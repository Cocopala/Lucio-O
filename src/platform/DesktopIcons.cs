using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Godot;
using LucioO.Core;
using LucioO.Platform.Win32;

namespace LucioO.Platform;

/// <summary>A desktop icon: its list index, its bounds and its anchor position, both in Godot screen pixels.</summary>
public readonly record struct DesktopIcon(int Index, Rect2 Bounds, Vector2 Position);

/// <summary>
/// Reads and moves the icons on the Windows desktop. They are items of a list view owned by
/// explorer.exe, so reading positions goes through a small buffer allocated inside that process.
/// Moves are real: explorer keeps the new layout. Every call is short and uses a timeout, so a busy
/// explorer can never freeze the pet. Unavailable (finds nothing) when explorer's desktop isn't there.
/// </summary>
public sealed class DesktopIcons
{
	private const uint TimeoutMs = 100;

	private readonly IntPtr _ownWindow;
	private readonly NativeMethods.EnumWindowsProc _coverCallback;
	private readonly List<Rect2> _covering = new();
	private IntPtr _listView;
	private IntPtr _desktopRoot;
	/// <summary>The list view's client origin in Windows screen coordinates, physical pixels (origin = primary monitor).</summary>
	private Vector2 _clientOrigin;
	/// <summary>Where the primary monitor's top-left is in Godot screen coordinates; see <see cref="ScreenSpace"/>.</summary>
	private readonly Vector2I _nativeOffset;
	private ShellInterop.IFolderView? _folderView;

	/// <param name="ownWindow">The pet's window, which never counts as covering an icon.</param>
	/// <param name="nativeOffset">Primary monitor's position in Godot screen coordinates (<see cref="DesktopWindow.NativeOffset"/>).</param>
	public DesktopIcons(IntPtr ownWindow, Vector2I nativeOffset)
	{
		_ownWindow = ownWindow;
		_nativeOffset = nativeOffset;
		_coverCallback = CollectCovering;
	}

	/// <summary>Whether explorer would keep a moved icon where it is put (false with "Auto arrange icons").</summary>
	public bool CanMove => Find() && (NativeMethods.GetWindowLongPtr(_listView, NativeMethods.GwlStyle).ToInt64() & NativeMethods.LvsAutoArrange) == 0;

	/// <summary>
	/// Adds every desktop icon not hidden behind a window to <paramref name="into"/>. Returns false if the
	/// desktop could not be read.
	/// </summary>
	public bool CollectVisible(List<DesktopIcon> into)
	{
		into.Clear();
		if (!Find() || !Send(NativeMethods.LvmGetItemCount, IntPtr.Zero, IntPtr.Zero, out IntPtr countResult))
		{
			return false;
		}
		int count = countResult.ToInt32();
		if (count <= 0)
		{
			return true;
		}

		NativeMethods.GetWindowThreadProcessId(_listView, out uint pid);
		IntPtr process = NativeMethods.OpenProcess(
			NativeMethods.ProcessVmOperation | NativeMethods.ProcessVmRead | NativeMethods.ProcessVmWrite, false, pid);
		if (process == IntPtr.Zero)
		{
			return false;
		}
		var size = (UIntPtr)Marshal.SizeOf<NativeMethods.Rect>();
		IntPtr remote = NativeMethods.VirtualAllocEx(process, IntPtr.Zero, size, NativeMethods.MemCommitReserve, NativeMethods.PageReadWrite);
		try
		{
			if (remote == IntPtr.Zero)
			{
				return false;
			}
			UpdateCovering();
			for (int i = 0; i < count; i++)
			{
				// LVM_GETITEMRECT reads which rectangle to return from rect.left: 0 = LVIR_BOUNDS.
				var rect = new NativeMethods.Rect();
				if (!NativeMethods.WriteProcessMemory(process, remote, ref rect, size, out _)
					|| !Send(NativeMethods.LvmGetItemRect, (IntPtr)i, remote, out _)
					|| !NativeMethods.ReadProcessMemory(process, remote, out rect, size, out _)
					|| !Send(NativeMethods.LvmGetItemPosition, (IntPtr)i, remote, out _)
					|| !NativeMethods.ReadProcessMemory(process, remote, out NativeMethods.Point point, (UIntPtr)Marshal.SizeOf<NativeMethods.Point>(), out _))
				{
					continue;
				}
				var bounds = new Rect2(rect.Left + ViewOrigin.X, rect.Top + ViewOrigin.Y, rect.Right - rect.Left, rect.Bottom - rect.Top);
				if (!IsCovered(ScreenSpace.GodotToNative(bounds.GetCenter(), _nativeOffset)))
				{
					into.Add(new DesktopIcon(i, bounds, new Vector2(point.X, point.Y) + ViewOrigin));
				}
			}
			return true;
		}
		finally
		{
			if (remote != IntPtr.Zero)
			{
				NativeMethods.VirtualFreeEx(process, remote, UIntPtr.Zero, NativeMethods.MemRelease);
			}
			NativeMethods.CloseHandle(process);
		}
	}

	/// <summary>Moves icon <paramref name="index"/> so its anchor is at <paramref name="screenPosition"/>.</summary>
	public void Move(int index, Vector2 screenPosition)
	{
		if (!Find())
		{
			return;
		}
		int x = Mathf.RoundToInt(screenPosition.X - ViewOrigin.X);
		int y = Mathf.RoundToInt(screenPosition.Y - ViewOrigin.Y);
		// MAKELPARAM: two signed 16-bit coordinates.
		var lParam = (IntPtr)((y << 16) | (x & 0xFFFF));
		Send(NativeMethods.LvmSetItemPosition, (IntPtr)index, lParam, out _);
	}

	/// <summary>
	/// Puts icon <paramref name="index"/> at <paramref name="screenPosition"/> through explorer's own desktop
	/// view, so the new spot is part of its layout and survives a desktop refresh. <see cref="Move"/> is
	/// cheaper and fine for the in-between frames of a slide; finish a slide with this.
	/// </summary>
	public void Place(int index, Vector2 screenPosition)
	{
		Move(index, screenPosition);
		IntPtr pidl = IntPtr.Zero;
		try
		{
			if (_folderView is null && OperatingSystem.IsWindows())
			{
				_folderView = ShellInterop.FindDesktopFolderView();
			}
			if (_folderView is null)
			{
				return;
			}
			pidl = _folderView.Item(index);
			var point = new NativeMethods.Point
			{
				X = Mathf.RoundToInt(screenPosition.X - ViewOrigin.X),
				Y = Mathf.RoundToInt(screenPosition.Y - ViewOrigin.Y),
			};
			_folderView.SelectAndPositionItems(1, new[] { pidl }, new[] { point }, ShellInterop.SvsiPositionItem);
		}
		catch (COMException)
		{
			// Explorer restarted or the view went away: look it up again next time.
			_folderView = null;
		}
		catch (InvalidCastException)
		{
			_folderView = null;
		}
		finally
		{
			if (pidl != IntPtr.Zero)
			{
				Marshal.FreeCoTaskMem(pidl);
			}
		}
	}

	/// <summary>For checks: explorer's own idea of an icon's position (screen pixels), or null.</summary>
	public Vector2? ShellPosition(int index)
	{
		IntPtr pidl = IntPtr.Zero;
		try
		{
			if (_folderView is null && OperatingSystem.IsWindows())
			{
				_folderView = ShellInterop.FindDesktopFolderView();
			}
			if (_folderView is null || !Find())
			{
				return null;
			}
			pidl = _folderView.Item(index);
			NativeMethods.Point p = _folderView.GetItemPosition(pidl);
			return new Vector2(p.X, p.Y) + ViewOrigin;
		}
		catch (COMException)
		{
			_folderView = null;
			return null;
		}
		finally
		{
			if (pidl != IntPtr.Zero)
			{
				Marshal.FreeCoTaskMem(pidl);
			}
		}
	}

	/// <summary>Finds the desktop's list view (once, and again if explorer restarted).</summary>
	private bool Find()
	{
		if (_listView != IntPtr.Zero && NativeMethods.IsWindowVisible(_listView))
		{
			return true;
		}
		_listView = IntPtr.Zero;

		// The icons live in Progman, or (when a wallpaper engine or slideshow is active) in a WorkerW.
		IntPtr defView = NativeMethods.FindWindowEx(NativeMethods.FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Progman", null), IntPtr.Zero, "SHELLDLL_DefView", null);
		for (IntPtr worker = IntPtr.Zero; defView == IntPtr.Zero;)
		{
			worker = NativeMethods.FindWindowEx(IntPtr.Zero, worker, "WorkerW", null);
			if (worker == IntPtr.Zero)
			{
				return false;
			}
			defView = NativeMethods.FindWindowEx(worker, IntPtr.Zero, "SHELLDLL_DefView", null);
		}

		_listView = NativeMethods.FindWindowEx(defView, IntPtr.Zero, "SysListView32", null);
		if (_listView == IntPtr.Zero)
		{
			return false;
		}
		_desktopRoot = NativeMethods.GetAncestor(defView, NativeMethods.GaRoot);
		// Icon positions are physical pixels relative to the list view, so its origin has to be read in
		// physical pixels too. Godot's process is only system-DPI aware, where ClientToScreen scales
		// coordinates on monitors whose DPI differs from the primary one's.
		var origin = new NativeMethods.Point();
		IntPtr previous = NativeMethods.SetThreadDpiAwarenessContext(NativeMethods.DpiAwarenessContextPerMonitorAwareV2);
		try
		{
			NativeMethods.ClientToScreen(_listView, ref origin);
		}
		finally
		{
			if (previous != IntPtr.Zero)
			{
				NativeMethods.SetThreadDpiAwarenessContext(previous);
			}
		}
		_clientOrigin = new Vector2(origin.X, origin.Y);
		return true;
	}

	/// <summary>The list view's client origin in Godot screen coordinates: every position this class takes or returns is in those.</summary>
	private Vector2 ViewOrigin => ScreenSpace.NativeToGodot(_clientOrigin, _nativeOffset);

	private bool Send(uint message, IntPtr wParam, IntPtr lParam, out IntPtr result) =>
		NativeMethods.SendMessageTimeout(_listView, message, wParam, lParam, NativeMethods.SmtoAbortIfHung, TimeoutMs, out result) != IntPtr.Zero;

	/// <summary>Rectangles of the windows in front of the desktop (z-order walk stops at the desktop itself).</summary>
	private void UpdateCovering()
	{
		_covering.Clear();
		NativeMethods.EnumWindows(_coverCallback, IntPtr.Zero);
	}

	private bool CollectCovering(IntPtr hWnd, IntPtr lParam)
	{
		if (hWnd == _desktopRoot)
		{
			return false;
		}
		// Untitled windows are mostly invisible helpers and overlays, as in WindowTracker.
		if (hWnd == _ownWindow || !NativeMethods.IsWindowVisible(hWnd) || NativeMethods.IsIconic(hWnd)
			|| NativeMethods.GetWindowTextLength(hWnd) == 0)
		{
			return true;
		}
		long exStyle = NativeMethods.GetWindowLongPtr(hWnd, NativeMethods.GwlExStyle).ToInt64();
		if ((exStyle & (NativeMethods.WsExTransparent | NativeMethods.WsExToolWindow | NativeMethods.WsExNoActivate)) != 0)
		{
			return true;
		}
		if (NativeMethods.DwmGetWindowAttribute(hWnd, NativeMethods.DwmwaCloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
		{
			return true;
		}
		if (NativeMethods.DwmGetWindowAttribute(hWnd, NativeMethods.DwmwaExtendedFrameBounds, out NativeMethods.Rect r, Marshal.SizeOf<NativeMethods.Rect>()) == 0
			&& r.Right > r.Left && r.Bottom > r.Top)
		{
			_covering.Add(new Rect2(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top));
		}
		return true;
	}

	private bool IsCovered(Vector2 point)
	{
		foreach (Rect2 rect in _covering)
		{
			if (rect.HasPoint(point))
			{
				return true;
			}
		}
		return false;
	}
}
