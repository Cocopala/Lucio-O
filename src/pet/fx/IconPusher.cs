using System;
using System.Collections.Generic;
using Godot;
using LucioO.Pet.Logic;
using LucioO.Platform;

namespace LucioO.Pet.Fx;

/// <summary>
/// The skill's effect on the real desktop: while a cast's waves are showing, every desktop icon the
/// waves sweep over (and that is not hidden behind a window) is carried along the waves' direction and
/// stays where it ends up. Hits are tested each frame against <see cref="FxLayer.TryGetWaveFront"/>,
/// so what gets pushed is exactly what the waves visibly reach, even though they follow the moving
/// speaker. The desktop itself is behind <see cref="DesktopIcons"/>. Does nothing when
/// "Auto arrange icons" is on (explorer would undo it).
/// </summary>
public partial class IconPusher : Node
{
	[Export] public bool Enabled { get; set; } = true;
	/// <summary>How far an icon hit near the speaker is pushed (px); icons hit at the wave's edge move half as far.</summary>
	[Export] public float PushDistance { get; set; } = 120f;
	/// <summary>Speed (green) waves push this many times farther than heal (yellow) waves.</summary>
	[Export] public float SpeedPushMultiplier { get; set; } = 2f;
	[Export] public float SlideDuration { get; set; } = 0.3f;
	/// <summary>Wave reach in body radii at which pushes are weakest; matches FxLayer's largest reach.</summary>
	[Export] public float FalloffReach { get; set; } = 3.8f;

	private struct Push
	{
		public int Index;
		public Vector2 From;
		public Vector2 To;
		public float Time;
	}

	private readonly List<DesktopIcon> _icons = new();
	private readonly List<bool> _hit = new();
	private readonly List<Push> _pushes = new();
	private PetController? _pet;
	private FxLayer? _fx;
	private DesktopIcons? _desktop;
	private Rect2 _screen;
	private float _bodyRadius;
	/// <summary>A cast's icons were read and its waves may still hit some.</summary>
	private bool _sweeping;
	private bool _log;

	public void Bind(PetController pet, FxLayer fx, float bodyRadius, Rect2I screenRect, Vector2I nativeOffset)
	{
		if (!OperatingSystem.IsWindows())
		{
			return;
		}
		_pet = pet;
		_fx = fx;
		_bodyRadius = bodyRadius;
		_screen = new Rect2(screenRect.Position, screenRect.Size);
		_desktop = new DesktopIcons((IntPtr)DisplayServer.WindowGetNativeHandle(DisplayServer.HandleType.WindowHandle), nativeOffset);
		_log = Array.IndexOf(OS.GetCmdlineUserArgs(), "--debug-icons") >= 0;
		pet.SkillCast += OnSkillCast;
		if (_log)
		{
			bool read = _desktop.CollectVisible(_icons);
			int all = _icons.Count;
			_icons.RemoveAll(icon => !_screen.HasPoint(icon.Bounds.GetCenter()));
			GD.Print($"[icons] desktop read={read} visible={all} onPrimary={_icons.Count} canMove={_desktop.CanMove} screen={_screen} nativeOffset={nativeOffset}");
			foreach (DesktopIcon icon in _icons)
			{
				GD.Print($"[icons]   #{icon.Index} bounds={icon.Bounds}");
			}
		}
	}

	public override void _ExitTree()
	{
		if (_pet is not null)
		{
			_pet.SkillCast -= OnSkillCast;
		}
	}

	public override void _Process(double delta)
	{
		if (_desktop is null)
		{
			return;
		}
		if (_sweeping)
		{
			Sweep();
		}
		Slide((float)delta);
	}

	private void OnSkillCast(PetMode mode)
	{
		if (!Enabled || _desktop is null || !_desktop.CanMove || !_desktop.CollectVisible(_icons))
		{
			_sweeping = false;
			return;
		}
		// Phase 1 is primary-monitor only: icons on other monitors are never pushed (the clamp below
		// would otherwise pull them onto the primary one).
		_icons.RemoveAll(icon => !_screen.HasPoint(icon.Bounds.GetCenter()));
		_hit.Clear();
		for (int i = 0; i < _icons.Count; i++)
		{
			_hit.Add(false);
		}
		_sweeping = _icons.Count > 0;
	}

	/// <summary>Starts a push for every icon the waves cover this frame.</summary>
	private void Sweep()
	{
		if (_fx is null || !_fx.TryGetWaveFront(out FxLayer.WaveFront front))
		{
			// Waves still waiting for their stagger count as live; only stop when all are gone.
			_sweeping = _fx is not null && _fx.HasWaves;
			return;
		}

		Vector2 origin = front.Origin + _screen.Position;
		float reach = FalloffReach * _bodyRadius;
		float multiplier = front.Mode == PetMode.Speed ? SpeedPushMultiplier : 1f;
		for (int i = 0; i < _icons.Count; i++)
		{
			if (_hit[i])
			{
				continue;
			}
			DesktopIcon icon = _icons[i];
			Vector2 away = icon.Bounds.GetCenter() - origin;
			float distance = away.Length();
			float halfSize = 0.5f * Mathf.Max(icon.Bounds.Size.X, icon.Bounds.Size.Y);
			if (distance > front.Radius + halfSize)
			{
				continue;
			}
			// An icon counts as inside the cone if any part of it is: widen the cone by the icon's angular size.
			float angularHalfSize = distance > halfSize ? Mathf.Asin(halfSize / distance) : Mathf.Pi;
			if (Mathf.Abs(front.Direction.AngleTo(away)) > front.HalfAngle + angularHalfSize)
			{
				continue;
			}

			_hit[i] = true;
			float strength = 1f - 0.5f * Mathf.Min(distance / reach, 1f);
			// The wave carries icons along its travel direction, not radially.
			Vector2 shift = front.Direction * PushDistance * strength * multiplier;
			// Keep the whole icon on screen.
			Vector2 bounds = (icon.Bounds.Position + shift).Clamp(_screen.Position, _screen.End - icon.Bounds.Size);
			shift = bounds - icon.Bounds.Position;
			if (shift.LengthSquared() < 1f || IsSliding(icon.Index))
			{
				continue;
			}
			_pushes.Add(new Push { Index = icon.Index, From = icon.Position, To = icon.Position + shift });
			if (_log)
			{
				GD.Print($"[icons] push #{icon.Index} at {icon.Bounds.GetCenter()} by {shift}");
			}
		}
	}

	private void Slide(float dt)
	{
		for (int i = _pushes.Count - 1; i >= 0; i--)
		{
			Push push = _pushes[i];
			push.Time += dt;
			float t = Mathf.Min(push.Time / SlideDuration, 1f);
			float eased = 1f - (1f - t) * (1f - t);
			if (t >= 1f)
			{
				// The last step goes through explorer's own view so the new spot sticks.
				_desktop!.Place(push.Index, push.To);
				if (_log)
				{
					GD.Print($"[icons] placed #{push.Index} at {push.To}, explorer says {_desktop.ShellPosition(push.Index)}");
				}
				_pushes.RemoveAt(i);
			}
			else
			{
				_desktop!.Move(push.Index, push.From.Lerp(push.To, eased));
				_pushes[i] = push;
			}
		}
	}

	private bool IsSliding(int index)
	{
		foreach (Push push in _pushes)
		{
			if (push.Index == index)
			{
				return true;
			}
		}
		return false;
	}
}
