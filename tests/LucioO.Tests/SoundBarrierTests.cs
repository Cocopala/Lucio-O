using Godot;
using LucioO.Core;
using Xunit;

namespace LucioO.Tests;

public class SoundBarrierTests
{
	private static readonly Rect2 Screen = new(0, 0, 1000, 600);

	[Fact]
	public void CoverRadiusReachesTheFarthestCorner()
	{
		Assert.Equal(new Vector2(900, 500).Length(), SoundBarrier.CoverRadius(new Vector2(100, 100), Screen), 3);
		Assert.Equal(new Vector2(500, 300).Length(), SoundBarrier.CoverRadius(new Vector2(500, 300), Screen), 3);
	}

	[Fact]
	public void ReachesWhenTheRingTouchesTheNearestEdge()
	{
		var icon = new Rect2(300, 0, 80, 80);
		var origin = new Vector2(100, 40);
		Assert.False(SoundBarrier.Reaches(origin, 199f, icon));
		Assert.True(SoundBarrier.Reaches(origin, 200f, icon));
	}

	[Fact]
	public void ReachesAnIconContainingTheOrigin()
	{
		Assert.True(SoundBarrier.Reaches(new Vector2(10, 10), 0f, new Rect2(0, 0, 80, 80)));
	}

	[Fact]
	public void PushesStraightAwayFromTheOrigin()
	{
		var icon = new Rect2(460, 260, 80, 80); // center (500, 300)
		Vector2 shift = SoundBarrier.Shift(new Vector2(200, 300), icon, 100f, Screen);
		Assert.Equal(100f, shift.X, 3);
		Assert.Equal(0f, shift.Y, 3);
	}

	[Fact]
	public void StopsAtTheScreenEdge()
	{
		var icon = new Rect2(900, 260, 80, 80);
		Vector2 shift = SoundBarrier.Shift(new Vector2(200, 300), icon, 400f, Screen);
		Assert.Equal(20f, shift.X, 3); // right edge 1000 - width 80 = 920
	}

	[Fact]
	public void IconOnTheOriginGoesUp()
	{
		var icon = new Rect2(460, 260, 80, 80);
		Vector2 shift = SoundBarrier.Shift(new Vector2(500, 300), icon, 100f, Screen);
		Assert.Equal(new Vector2(0, -100), shift);
	}
}
