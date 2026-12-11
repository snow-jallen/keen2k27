using Godot;

namespace PogoPatrol;

/// <summary>
/// Blaster bolt. Every peer simulates every bolt for visuals; only the shooter's
/// copy of a player bolt damages enemies, and enemy bolts only hurt the local player.
/// </summary>
public partial class Projectile : Node3D
{
	public Vector3 Velocity;
	public bool FromPlayer = true;
	public bool Authoritative;

	float _life = 2.5f;
	Color _color = Colors.White;

	public override void _Ready()
	{
		_color = FromPlayer ? new Color(0.35f, 0.95f, 1f) : new Color(1f, 0.25f, 0.12f);
		var core = Kit.Mi(this, Kit.Sphere(0.13f, -1f, 12), Kit.Glow(_color, 6f));
		core.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
		var trail = Kit.Mi(this, Kit.Cap(0.07f, 0.9f), Kit.Glow(_color, 2.5f), new Vector3(0, 0, 0.4f), new Vector3(Mathf.Pi / 2, 0, 0));
		trail.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
		Kit.Light(this, _color, 4f, 2f);
		Orient();
	}

	public override void _PhysicsProcess(double deltaD)
	{
		float delta = (float)deltaD;
		_life -= delta;
		if (_life <= 0f)
		{
			QueueFree();
			return;
		}
		var from = GlobalPosition;
		var to = from + Velocity * delta;
		uint mask = FromPlayer ? 1u | 4u : 1u | 2u;
		var q = PhysicsRayQueryParameters3D.Create(from, to, mask);
		var hit = GetWorld3D().DirectSpaceState.IntersectRay(q);
		if (hit.Count > 0)
		{
			Impact(hit["collider"].AsGodotObject(), hit["position"].AsVector3());
			return;
		}
		if (FromPlayer && NearEnemy(to) is GodotObject e)
		{
			Impact(e, to);
			return;
		}
		GlobalPosition = to;
		Orient();
	}

	void Orient()
	{
		if (Velocity.LengthSquared() < 0.01f || !IsInsideTree())
			return;
		var up = Mathf.Abs(Velocity.Normalized().Y) < 0.98f ? Vector3.Up : Vector3.Right;
		LookAt(GlobalPosition + Velocity, up);
	}

	IEnemy NearEnemy(Vector3 p)
	{
		foreach (var n in GetTree().GetNodesInGroup("enemy"))
		{
			if (n is IEnemy e && e.Alive() && e.AimPoint().DistanceTo(p) < 0.8f)
				return e;
		}
		return null;
	}

	void Impact(GodotObject c, Vector3 pos)
	{
		if (c != null && IsInstanceValid(c))
		{
			if (FromPlayer && Authoritative && c is IEnemy e && e.Alive())
				e.Level.Request("hit", e.Idx);
			else if (!FromPlayer && c is Player p)
				p.HitByShot();
		}
		Kit.Burst(GetParent(), pos, _color, 12, 4f);
		QueueFree();
	}
}
