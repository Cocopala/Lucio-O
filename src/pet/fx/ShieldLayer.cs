using Godot;
using LucioO.Core;

namespace LucioO.Pet.Fx;

/// <summary>
/// Draws the green shield bubble around each icon the ultimate pushed (see <see cref="IconShields"/>):
/// a soft fill, a bright rim and a small highlight, fading in as the icon lands and out at the end.
/// Created by <see cref="IconPusher"/>; reads its shields, owns no state of its own.
/// </summary>
public partial class ShieldLayer : Node2D
{
	public Color Color { get; set; } = new(0.3f, 0.95f, 0.45f);
	public float Duration { get; set; } = 5f;
	public float FadeIn { get; set; } = 0.2f;
	public float FadeOut { get; set; } = 1f;
	/// <summary>Bubble radius relative to the icon's larger side.</summary>
	public float RadiusScale { get; set; } = 0.62f;

	private IconShields? _shields;
	/// <summary>Window origin in screen coordinates: icon bounds are screen, drawing is window-local.</summary>
	private Vector2 _origin;
	private float _time;
	private bool _drewLast;

	public void Bind(IconShields shields, Vector2 windowOrigin)
	{
		_shields = shields;
		_origin = windowOrigin;
		// Same reason as FxLayer: the transparent window expects straight alpha.
		Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.PremultAlpha };
	}

	public override void _Process(double delta)
	{
		_time += (float)delta;
		bool any = _shields is { Any: true };
		if (any || _drewLast)
		{
			QueueRedraw();
		}
		_drewLast = any;
	}

	public override void _Draw()
	{
		if (_shields is null)
		{
			return;
		}
		foreach (IconShields.Shield s in _shields.Items)
		{
			float a = IconShields.Alpha(s.Age, Duration, FadeIn, FadeOut);
			if (a <= 0f)
			{
				continue;
			}
			Vector2 center = s.Bounds.GetCenter() - _origin;
			float radius = RadiusScale * Mathf.Max(s.Bounds.Size.X, s.Bounds.Size.Y);
			// A slow shimmer so the bubble reads as energy, not a sticker.
			float shimmer = 0.85f + 0.15f * Mathf.Sin(_time * 4f + s.Index);
			DrawCircle(center, radius, Color with { A = 0.13f * a }, true, -1f, true);
			DrawArc(center, radius, 0f, Mathf.Tau, 64, Color with { A = 0.25f * a }, 9f, true);
			DrawArc(center, radius, 0f, Mathf.Tau, 64, Color with { A = 0.9f * a * shimmer }, 2.5f, true);
			DrawArc(center, radius * 0.78f, -2.5f, -1.6f, 16, Colors.White with { A = 0.55f * a }, 2f, true);
		}
	}
}
