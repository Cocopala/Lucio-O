using Godot;
using LucioO.Core;
using Xunit;

namespace LucioO.Tests;

public class ScreenSpaceTests
{
	// A primary monitor with one monitor to its left (2560 wide) and one above it (1440 tall).
	private static readonly Vector2I Offset = new(2560, 1440);

	[Fact]
	public void PrimaryOriginMapsToOffset()
	{
		Assert.Equal(new Vector2(2560, 1440), ScreenSpace.NativeToGodot(Vector2.Zero, Offset));
	}

	[Fact]
	public void MonitorLeftOfPrimaryHasNegativeNativeCoordinates()
	{
		Assert.Equal(new Vector2(0, 1440), ScreenSpace.NativeToGodot(new Vector2(-2560, 0), Offset));
	}

	[Fact]
	public void RoundTrips()
	{
		var native = new Vector2(17.5f, -300f);
		Assert.Equal(native, ScreenSpace.GodotToNative(ScreenSpace.NativeToGodot(native, Offset), Offset));
	}

	[Fact]
	public void RectKeepsSize()
	{
		Rect2 godot = ScreenSpace.NativeToGodot(new Rect2(10, 20, 300, 200), Offset);
		Assert.Equal(new Rect2(2570, 1460, 300, 200), godot);
	}

	[Fact]
	public void SingleMonitorIsIdentity()
	{
		var p = new Vector2(123, 456);
		Assert.Equal(p, ScreenSpace.NativeToGodot(p, Vector2I.Zero));
	}
}
