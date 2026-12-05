using Godot;
using LucioO.Core;
using Xunit;

namespace LucioO.Tests;

public class IconShieldsTests
{
	private static readonly Rect2 Box = new(0, 0, 80, 80);

	[Fact]
	public void ShieldExpiresAfterDuration()
	{
		var shields = new IconShields();
		shields.Add(3, new Vector2(10, 10), Box);
		shields.Step(4.9f, 5f);
		Assert.True(shields.IsShielded(3));
		shields.Step(0.2f, 5f);
		Assert.False(shields.IsShielded(3));
		Assert.False(shields.Any);
	}

	[Fact]
	public void AddingAgainRenewsTheShield()
	{
		var shields = new IconShields();
		shields.Add(3, new Vector2(10, 10), Box);
		shields.Step(4f, 5f);
		shields.Add(3, new Vector2(50, 10), Box);
		Assert.Single(shields.Items);
		Assert.Equal(0f, shields.Items[0].Age);
		Assert.Equal(new Vector2(50, 10), shields.Items[0].Locked);
		shields.Step(4f, 5f);
		Assert.True(shields.IsShielded(3));
	}

	[Fact]
	public void ShieldsAgeIndependently()
	{
		var shields = new IconShields();
		shields.Add(1, Vector2.Zero, Box);
		shields.Step(3f, 5f);
		shields.Add(2, Vector2.Zero, Box);
		shields.Step(2.5f, 5f);
		Assert.False(shields.IsShielded(1));
		Assert.True(shields.IsShielded(2));
	}

	[Fact]
	public void AlphaFadesInHoldsAndFadesOut()
	{
		Assert.Equal(0.5f, IconShields.Alpha(0.1f, 5f, 0.2f, 1f), 3);
		Assert.Equal(1f, IconShields.Alpha(2f, 5f, 0.2f, 1f), 3);
		Assert.Equal(0.5f, IconShields.Alpha(4.5f, 5f, 0.2f, 1f), 3);
		Assert.Equal(0f, IconShields.Alpha(5f, 5f, 0.2f, 1f));
	}

	[Fact]
	public void SmallJitterIsNotAMove()
	{
		Assert.False(IconShields.IsMoved(new Vector2(101, 100), new Vector2(100, 100), 2f));
		Assert.True(IconShields.IsMoved(new Vector2(140, 100), new Vector2(100, 100), 2f));
	}
}
