using System;
using System.Runtime.InteropServices;

namespace LucioO.Platform.Win32;

/// <summary>The Win32 calls used to find other apps' windows, make the pet's window click-through and move desktop icons. P/Invoke stays inside src/platform.</summary>
internal static class NativeMethods
{
	public const int GwlExStyle = -20;
	public const int GwlStyle = -16;
	public const long WsExToolWindow = 0x00000080;
	public const long WsExTransparent = 0x00000020;
	public const long WsExNoActivate = 0x08000000;
	public const long WsExLayered = 0x00080000;
	public const uint LwaAlpha = 0x00000002;
	public const int DwmwaExtendedFrameBounds = 9;
	public const int DwmwaCloaked = 14;

	// Desktop icons (a list view inside explorer.exe)
	public const uint LvmGetItemCount = 0x1004;
	public const uint LvmGetItemRect = 0x100E;
	public const uint LvmSetItemPosition = 0x100F;
	public const uint LvmGetItemPosition = 0x1010;
	public const long LvsAutoArrange = 0x0100;
	public const uint SmtoAbortIfHung = 0x0002;
	public const uint ProcessVmOperation = 0x0008;
	public const uint ProcessVmRead = 0x0010;
	public const uint ProcessVmWrite = 0x0020;
	public const uint MemCommitReserve = 0x3000;
	public const uint MemRelease = 0x8000;
	public const uint PageReadWrite = 0x04;
	public const uint GaRoot = 2;

	public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

	[StructLayout(LayoutKind.Sequential)]
	public struct Point
	{
		public int X;
		public int Y;
	}

	[StructLayout(LayoutKind.Sequential)]
	public struct Rect
	{
		public int Left;
		public int Top;
		public int Right;
		public int Bottom;
	}

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool IsWindowVisible(IntPtr hWnd);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool IsIconic(IntPtr hWnd);

	[DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
	public static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int index);

	[DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
	public static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int index, IntPtr value);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool SetLayeredWindowAttributes(IntPtr hWnd, uint colorKey, byte alpha, uint flags);

	[DllImport("user32.dll", EntryPoint = "GetWindowTextLengthW")]
	public static extern int GetWindowTextLength(IntPtr hWnd);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr childAfter, string? className, string? windowName);

	[DllImport("user32.dll")]
	public static extern IntPtr GetAncestor(IntPtr hWnd, uint flags);

	[DllImport("user32.dll")]
	public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool ClientToScreen(IntPtr hWnd, ref Point point);

	/// <summary>DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2: coordinates in physical pixels on every monitor.</summary>
	public static readonly IntPtr DpiAwarenessContextPerMonitorAwareV2 = new(-4);

	/// <summary>Sets the calling thread's DPI awareness and returns the previous one (zero on failure).</summary>
	[DllImport("user32.dll")]
	public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

	[DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")]
	public static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, uint flags, uint timeoutMs, out IntPtr result);

	[DllImport("kernel32.dll", SetLastError = true)]
	public static extern IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint processId);

	[DllImport("kernel32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool CloseHandle(IntPtr handle);

	[DllImport("kernel32.dll", SetLastError = true)]
	public static extern IntPtr VirtualAllocEx(IntPtr process, IntPtr address, UIntPtr size, uint allocationType, uint protect);

	[DllImport("kernel32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool VirtualFreeEx(IntPtr process, IntPtr address, UIntPtr size, uint freeType);

	[DllImport("kernel32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool ReadProcessMemory(IntPtr process, IntPtr address, out Rect buffer, UIntPtr size, out UIntPtr read);

	[DllImport("kernel32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool ReadProcessMemory(IntPtr process, IntPtr address, out Point buffer, UIntPtr size, out UIntPtr read);

	[DllImport("kernel32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool WriteProcessMemory(IntPtr process, IntPtr address, ref Rect buffer, UIntPtr size, out UIntPtr written);

	[DllImport("dwmapi.dll")]
	public static extern int DwmGetWindowAttribute(IntPtr hWnd, int attribute, out Rect value, int size);

	[DllImport("dwmapi.dll")]
	public static extern int DwmGetWindowAttribute(IntPtr hWnd, int attribute, out int value, int size);
}
