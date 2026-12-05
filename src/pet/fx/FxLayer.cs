using Godot;
using LucioO.Core;
using LucioO.Pet.Logic;
using LucioO.Pet.View;

namespace LucioO.Pet.Fx;

/// <summary>
/// Skill effects: on each <see cref="PetController.SkillCast"/> the held speaker sprays a short burst
/// of light arcs forward. Speed mode = quick, narrow green sound waves; heal mode = slower, wider
/// yellow waves with a soft glow. Casts are rare (every few seconds, timed by the controller), so the
/// desktop stays calm. The waves stay attached to the speaker so they read as coming out of it while
/// the pet moves. Reads events only; never touches motion. Fixed-size pool, nothing allocated per frame.
/// Sizes are multiples of the body radius so effects scale with the art.
/// On <see cref="PetController.UltCast"/> a full green ring (the sound barrier) grows from the speaker
/// until it has crossed the whole window.
/// </summary>
public partial class FxLayer : Node2D
{
	[Export] public Color SpeedColor { get; set; } = new(0.3f, 0.95f, 0.45f);
	[Export] public Color HealColor { get; set; } = new(1f, 0.82f, 0.2f);
	/// <summary>Arcs per cast, and the delay between them (s).</summary>
	[Export] public int WavesPerCast { get; set; } = 3;
	[Export] public float WaveStagger { get; set; } = 0.12f;

	[ExportGroup("Sound waves (speed)")]
	[Export] public float SoundWaveLifetime { get; set; } = 0.6f;
	/// <summary>How far a wave travels from the speaker, in body radii.</summary>
	[Export] public float SoundWaveReach { get; set; } = 3f;
	/// <summary>Half-angle of the wave arc (rad).</summary>
	[Export] public float SoundWaveSpread { get; set; } = 0.5f;
	[Export] public float SoundWaveWidth { get; set; } = 3.5f;

	[ExportGroup("Heal waves")]
	[Export] public float HealWaveLifetime { get; set; } = 1f;
	[Export] public float HealWaveReach { get; set; } = 3.8f;
	[Export] public float HealWaveSpread { get; set; } = 0.8f;
	[Export] public float HealWaveWidth { get; set; } = 5f;
	/// <summary>Alpha of the wide, faint arc drawn under each heal wave as a glow.</summary>
	[Export] public float HealGlowAlpha { get; set; } = 0.07f;

	[ExportGroup("Sound barrier (ultimate)")]
	/// <summary>Always this color, whatever the mode: the ultimate is the speed sound barrier.</summary>
	[Export] public Color BarrierColor { get; set; } = new(0.3f, 0.95f, 0.45f);
	/// <summary>How fast the ring grows (px/s); it lives until it has crossed the whole window.</summary>
	[Export] public float BarrierSpeed { get; set; } = 1500f;
	/// <summary>Ring line width, and the width of its soft glow, in body radii.</summary>
	[Export] public float BarrierWidth { get; set; } = 0.12f;
	[Export] public float BarrierGlowWidth { get; set; } = 0.9f;
	[Export] public float BarrierGlowAlpha { get; set; } = 0.22f;
	/// <summary>Faint inner echo rings, spaced this many body radii behind the front.</summary>
	[Export] public int BarrierEchoes { get; set; } = 2;
	[Export] public float BarrierEchoSpacing { get; set; } = 1.4f;

	private struct Wave
	{
		public bool Alive;
		/// <summary>Negative while waiting to start (staggers the arcs of one cast).</summary>
		public float Age;
		public float Lifetime;
		public float Reach;
		public float Spread;
		public float Width;
		public float GlowAlpha;
		public Color Color;
	}

	/// <summary>Where the waves are right now, so other effects can react to what is actually shown.</summary>
	public readonly record struct WaveFront(Vector2 Origin, Vector2 Direction, float Radius, float HalfAngle, PetMode Mode);

	private PetMode _castMode;

	/// <summary>The ultimate's ring: origin fixed where it was cast (window coordinates).</summary>
	private bool _barrierAlive;
	private Vector2 _barrierOrigin;
	private float _barrierRadius;
	private float _barrierCoverRadius;

	private readonly Wave[] _waves = new Wave[12];

	private PetController? _pet;
	private PetView? _view;

	public override void _Ready()
	{
		// Must update after the view, to use this frame's speaker position.
		ProcessPriority = 1;
		// The transparent window expects straight alpha; normal blending over the empty (black, alpha 0)
		// backbuffer darkens translucent pixels, so glows would show up brown instead of bright.
		Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.PremultAlpha };
	}

	public void Bind(PetController pet, PetView view)
	{
		_pet = pet;
		_view = view;
		pet.SkillCast += OnSkillCast;
		pet.UltCast += OnUltCast;
	}

	public override void _ExitTree()
	{
		if (_pet is not null)
		{
			_pet.SkillCast -= OnSkillCast;
			_pet.UltCast -= OnUltCast;
		}
	}

	public override void _Process(double delta)
	{
		float dt = (float)delta;
		bool any = false;
		for (int i = 0; i < _waves.Length; i++)
		{
			ref Wave w = ref _waves[i];
			w.Age += dt;
			w.Alive &= w.Age < w.Lifetime;
			any |= w.Alive;
		}
		if (_barrierAlive)
		{
			_barrierRadius += BarrierSpeed * dt;
			// Keep drawing until the echoes behind the front have left the window too.
			float tail = (_view?.BodyRadius ?? 0f) * BarrierEchoSpacing * BarrierEchoes;
			_barrierAlive = _barrierRadius - tail < _barrierCoverRadius;
			any |= _barrierAlive;
		}
		// Redraw while waves live, plus once more to clear the last one.
		if (any || _drewLast)
		{
			QueueRedraw();
		}
		_drewLast = any;
	}

	private bool _drewLast;

	public override void _Draw()
	{
		if (_view is null)
		{
			return;
		}
		float r = _view.BodyRadius;
		Vector2 origin = _view.MuzzlePosition;
		float heading = _view.MuzzleDirection.Angle();
		if (_barrierAlive)
		{
			DrawBarrier(r);
		}

		for (int i = 0; i < _waves.Length; i++)
		{
			ref Wave w = ref _waves[i];
			if (!w.Alive || w.Age < 0f)
			{
				continue;
			}
			float t = w.Age / w.Lifetime;
			float easeOut = 1f - (1f - t) * (1f - t);
			float radius = Mathf.Lerp(0.25f * r, w.Reach * r, easeOut);
			// Arcs open up a little as they travel, like sound spreading from a horn.
			float spread = w.Spread * (0.6f + 0.4f * easeOut);
			float fade = 1f - t;
			float width = w.Width * (1f - 0.4f * t);
			if (w.GlowAlpha > 0f)
			{
				DrawArc(origin, radius, heading - spread, heading + spread, 20, w.Color with { A = w.GlowAlpha * fade }, width * 3f, true);
			}
			DrawArc(origin, radius, heading - spread, heading + spread, 20, w.Color with { A = fade }, width, true);
		}
	}

	private void DrawBarrier(float r)
	{
		// Fades a little as it travels so the last part of the screen sees a softer edge.
		float fade = 1f - 0.5f * Mathf.Clamp(_barrierRadius / Mathf.Max(_barrierCoverRadius, 1f), 0f, 1f);
		const int Points = 128;
		for (int k = BarrierEchoes; k >= 0; k--)
		{
			float radius = _barrierRadius - k * BarrierEchoSpacing * r;
			if (radius <= 0f)
			{
				continue;
			}
			float alpha = fade / (1f + 1.5f * k);
			DrawArc(_barrierOrigin, radius, 0f, Mathf.Tau, Points, BarrierColor with { A = BarrierGlowAlpha * alpha }, BarrierGlowWidth * r, true);
			DrawArc(_barrierOrigin, radius, 0f, Mathf.Tau, Points, BarrierColor with { A = alpha }, BarrierWidth * r / (1f + k), true);
		}
	}

	/// <summary>
	/// The ultimate's ring in window coordinates: where it started and how far it has grown. False when
	/// no ring is showing.
	/// </summary>
	public bool TryGetBarrier(out Vector2 origin, out float radius)
	{
		origin = _barrierOrigin;
		radius = _barrierRadius;
		return _barrierAlive;
	}

	/// <summary>
	/// The farthest-reaching live wave (all waves share the speaker's origin and direction), in window
	/// coordinates. False when no wave is showing.
	/// </summary>
	public bool TryGetWaveFront(out WaveFront front)
	{
		front = default;
		if (_view is null)
		{
			return false;
		}
		float r = _view.BodyRadius;
		bool found = false;
		for (int i = 0; i < _waves.Length; i++)
		{
			ref Wave w = ref _waves[i];
			if (!w.Alive || w.Age < 0f)
			{
				continue;
			}
			float t = w.Age / w.Lifetime;
			float easeOut = 1f - (1f - t) * (1f - t);
			float radius = Mathf.Lerp(0.25f * r, w.Reach * r, easeOut);
			if (!found || radius > front.Radius)
			{
				front = new WaveFront(_view.MuzzlePosition, _view.MuzzleDirection, radius, w.Spread * (0.6f + 0.4f * easeOut), _castMode);
				found = true;
			}
		}
		return found;
	}

	/// <summary>True while any wave of the last cast is pending or showing.</summary>
	public bool HasWaves
	{
		get
		{
			for (int i = 0; i < _waves.Length; i++)
			{
				if (_waves[i].Alive)
				{
					return true;
				}
			}
			return false;
		}
	}

	private void OnSkillCast(PetMode mode)
	{
		_castMode = mode;
		bool speed = mode == PetMode.Speed;
		for (int k = 0; k < WavesPerCast; k++)
		{
			Spawn(-k * WaveStagger,
				speed ? SoundWaveLifetime : HealWaveLifetime,
				speed ? SoundWaveReach : HealWaveReach,
				speed ? SoundWaveSpread : HealWaveSpread,
				speed ? SoundWaveWidth : HealWaveWidth,
				speed ? 0f : HealGlowAlpha,
				speed ? SpeedColor : HealColor);
		}
	}

	private void OnUltCast(PetMode mode)
	{
		if (_view is null)
		{
			return;
		}
		_barrierOrigin = _view.MuzzlePosition;
		_barrierRadius = 0.5f * _view.BodyRadius;
		_barrierCoverRadius = SoundBarrier.CoverRadius(_barrierOrigin, GetViewportRect());
		_barrierAlive = true;
	}

	private void Spawn(float age, float lifetime, float reach, float spread, float width, float glowAlpha, Color color)
	{
		int slot = 0;
		for (int i = 0; i < _waves.Length; i++)
		{
			if (!_waves[i].Alive)
			{
				slot = i;
				break;
			}
			// Pool full: reuse the oldest wave rather than grow.
			if (_waves[i].Age > _waves[slot].Age)
			{
				slot = i;
			}
		}
		_waves[slot] = new Wave
		{
			Alive = true,
			Age = age,
			Lifetime = lifetime,
			Reach = reach,
			Spread = spread,
			Width = width,
			GlowAlpha = glowAlpha,
			Color = color,
		};
	}
}
