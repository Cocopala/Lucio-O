using System.Collections.Generic;
using Godot;

namespace LucioO.Core;

/// <summary>
/// Desktop icons the ultimate has just pushed: each wears a shield for a while, and while it does the
/// icon is locked where it landed (moved back if someone drags it away). Pure bookkeeping, advanced by
/// the caller, so the timing and the lock rule are unit tested without the engine.
/// </summary>
public sealed class IconShields
{
	/// <param name="Index">The icon's desktop list index.</param>
	/// <param name="Locked">Where the icon must stay (its anchor position).</param>
	/// <param name="Bounds">Its bounds at that position, for drawing the shield.</param>
	/// <param name="Age">Seconds since the shield went up.</param>
	public readonly record struct Shield(int Index, Vector2 Locked, Rect2 Bounds, float Age);

	private readonly List<Shield> _items = new();

	public IReadOnlyList<Shield> Items => _items;

	public bool Any => _items.Count > 0;

	/// <summary>Raises a shield, or renews it (fresh age, new spot) if the icon already has one.</summary>
	public void Add(int index, Vector2 locked, Rect2 bounds)
	{
		_items.RemoveAll(s => s.Index == index);
		_items.Add(new Shield(index, locked, bounds, 0f));
	}

	public bool IsShielded(int index) => _items.Exists(s => s.Index == index);

	/// <summary>Ages every shield by <paramref name="dt"/> and drops those older than <paramref name="duration"/>.</summary>
	public void Step(float dt, float duration)
	{
		for (int i = _items.Count - 1; i >= 0; i--)
		{
			Shield s = _items[i] with { Age = _items[i].Age + dt };
			if (s.Age >= duration)
			{
				_items.RemoveAt(i);
			}
			else
			{
				_items[i] = s;
			}
		}
	}

	public void Clear() => _items.Clear();

	/// <summary>Shield opacity 0..1: fades in over <paramref name="fadeIn"/>, holds, fades out over the last <paramref name="fadeOut"/> seconds.</summary>
	public static float Alpha(float age, float duration, float fadeIn, float fadeOut)
	{
		if (age < 0f || age >= duration)
		{
			return 0f;
		}
		float rise = fadeIn > 0f ? Mathf.Min(age / fadeIn, 1f) : 1f;
		float fall = fadeOut > 0f ? Mathf.Min((duration - age) / fadeOut, 1f) : 1f;
		return Mathf.Min(rise, fall);
	}

	/// <summary>True when the icon has been moved off its locked spot by more than <paramref name="tolerance"/> pixels.</summary>
	public static bool IsMoved(Vector2 current, Vector2 locked, float tolerance) =>
		current.DistanceSquaredTo(locked) > tolerance * tolerance;
}
