using Godot;

/// <summary>
/// A draggable character. While free it moves around the play area and bounces
/// off the screen edges and the two bins using swept-AABB collision. Once the
/// player drops it into its correct bin it becomes "contained": it stays alive
/// and keeps moving, but bounces only inside that bin and is no longer
/// draggable.
/// </summary>
public partial class Character : TextureRect
{
	[Export] public float BaseSpeed { get; set; } = 120f;
	[Export] public float SpeedRandomness { get; set; } = 0.25f;

	public int CharacterType { get; private set; }
	public bool IsDragging { get; set; }
	public bool IsContained { get; private set; }
	public float SpeedMultiplier { get; set; } = 1f;

	private const int MaxSweepIterations = 4;
	private const float SeparationEpsilon = 0.5f; // extra push so ejection clears the surface

	private Vector2 _direction = Vector2.Right;
	private float _individualSpeed;
	private Bin _binA;
	private Bin _binB;
	private Bin _containerBin;

	public override void _Ready()
	{
		MouseFilter = MouseFilterEnum.Ignore;
		ExpandMode = ExpandModeEnum.IgnoreSize; // texture scales to the control Size
		StretchMode = StretchModeEnum.Scale;
	}

	public void Initialize(int type, Texture2D texture, Bin binA, Bin binB)
	{
		CharacterType = type;
		Texture = texture;
		_binA = binA;
		_binB = binB;

		float angle = GD.Randf() * Mathf.Tau;
		_direction = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));

		float variation = 1f + (GD.Randf() * 2f - 1f) * SpeedRandomness;
		_individualSpeed = BaseSpeed * variation;
	}

	/// <summary>
	/// Locks the character inside the given bin. It stays alive and keeps
	/// moving, but from now on bounces only against the bin's interior and is
	/// no longer draggable. Called by the GameManager on a correct drop.
	/// </summary>
	public void ContainInBin(Bin bin)
	{
		_containerBin = bin;
		IsContained = true;
		IsDragging = false;

		// Snap fully inside the bin so it never starts partially outside.
		Rect2 bounds = bin.GetGlobalRect();
		Vector2 pos = GlobalPosition;
		pos.X = Mathf.Clamp(pos.X, bounds.Position.X, bounds.End.X - Size.X);
		pos.Y = Mathf.Clamp(pos.Y, bounds.Position.Y, bounds.End.Y - Size.Y);
		GlobalPosition = pos;
	}

	public override void _PhysicsProcess(double delta)
	{
		if (IsDragging)
			return;

		float dt = (float)delta;

		if (IsContained)
		{
			MoveInsideBin(dt);
			return;
		}

		Vector2 displacement = _direction * _individualSpeed * SpeedMultiplier * dt;
		MoveWithSweptCollision(displacement);
		BounceOnScreenEdges();
		DepenetrateFrom(_binA);
		DepenetrateFrom(_binB);
	}

	/// <summary>Reflects the direction. Called by the GameManager on character-vs-character bounces.</summary>
	public void ReflectDirection(bool onXAxis)
	{
		if (onXAxis)
			_direction.X = -_direction.X;
		else
			_direction.Y = -_direction.Y;
	}

	/// <summary>
	/// Movement for a sorted character: bounces inside its bin at a constant
	/// speed. The global difficulty multiplier is intentionally NOT applied so
	/// sorted characters stay calm. The clamp keeps it inside the bin at any
	/// speed, so it can never tunnel out.
	/// </summary>
	private void MoveInsideBin(float delta)
	{
		Rect2 bounds = _containerBin.GetGlobalRect();
		Vector2 pos = GlobalPosition + _direction * _individualSpeed * delta;

		float minX = bounds.Position.X;
		float maxX = bounds.End.X - Size.X;
		float minY = bounds.Position.Y;
		float maxY = bounds.End.Y - Size.Y;

		if (pos.X < minX)
		{
			pos.X = minX;
			_direction.X = Mathf.Abs(_direction.X);
		}
		else if (pos.X > maxX)
		{
			pos.X = maxX;
			_direction.X = -Mathf.Abs(_direction.X);
		}

		if (pos.Y < minY)
		{
			pos.Y = minY;
			_direction.Y = Mathf.Abs(_direction.Y);
		}
		else if (pos.Y > maxY)
		{
			pos.Y = maxY;
			_direction.Y = -Mathf.Abs(_direction.Y);
		}

		GlobalPosition = pos;
	}

	/// <summary>
	/// Moves along the displacement, stopping at the first bin it would cross
	/// and reflecting off it. Iterated so a single fast frame still bounces
	/// correctly instead of tunneling through a bin.
	/// </summary>
	private void MoveWithSweptCollision(Vector2 displacement)
	{
		Vector2 remaining = displacement;

		for (int iteration = 0; iteration < MaxSweepIterations; iteration++)
		{
			if (remaining == Vector2.Zero)
				return;

			Rect2 self = GetGlobalRect();
			float earliestTime = 1f;
			int hitAxis = -1;

			CheckBinSweep(_binA, self, remaining, ref earliestTime, ref hitAxis);
			CheckBinSweep(_binB, self, remaining, ref earliestTime, ref hitAxis);

			if (hitAxis == -1)
			{
				GlobalPosition += remaining;
				return;
			}

			GlobalPosition += remaining * earliestTime;

			Vector2 leftover = remaining * (1f - earliestTime);
			if (hitAxis == 0)
			{
				_direction.X = -_direction.X;
				leftover.X = -leftover.X;
			}
			else
			{
				_direction.Y = -_direction.Y;
				leftover.Y = -leftover.Y;
			}
			remaining = leftover;
		}
	}

	private void CheckBinSweep(Bin bin, Rect2 self, Vector2 displacement,
							   ref float earliestTime, ref int hitAxis)
	{
		if (bin == null)
			return;

		if (SweptAabb(self, displacement, bin.GetGlobalRect(), out float entryTime, out int axis)
			&& entryTime < earliestTime)
		{
			earliestTime = entryTime;
			hitAxis = axis;
		}
	}

	/// <summary>
	/// Swept AABB test. The obstacle is expanded by the mover's size (Minkowski
	/// sum) and the mover's top-left corner is cast along the displacement.
	/// Returns the entry time in [0,1] and the collision axis (0 = X, 1 = Y).
	/// </summary>
	private static bool SweptAabb(Rect2 mover, Vector2 displacement, Rect2 obstacle,
								  out float entryTime, out int axis)
	{
		entryTime = 1f;
		axis = -1;

		Rect2 expanded = new Rect2(obstacle.Position - mover.Size, obstacle.Size + mover.Size);
		Vector2 origin = mover.Position;

		if (!GetAxisTimes(origin.X, displacement.X, expanded.Position.X, expanded.End.X,
						  out float xEntry, out float xExit))
			return false;
		if (!GetAxisTimes(origin.Y, displacement.Y, expanded.Position.Y, expanded.End.Y,
						  out float yEntry, out float yExit))
			return false;

		float entry = Mathf.Max(xEntry, yEntry);
		float exit = Mathf.Min(xExit, yExit);

		// exit <= 0 means the whole swept overlap is in the past (e.g. the
		// mover is touching the obstacle and moving away): not a collision.
		if (entry > exit || entry > 1f || exit <= 0f)
			return false;

		entryTime = Mathf.Max(entry, 0f);
		axis = xEntry > yEntry ? 0 : 1;
		return true;
	}

	private static bool GetAxisTimes(float origin, float displacement, float min, float max,
									 out float entry, out float exit)
	{
		if (displacement != 0f)
		{
			float t1 = (min - origin) / displacement;
			float t2 = (max - origin) / displacement;
			entry = Mathf.Min(t1, t2);
			exit = Mathf.Max(t1, t2);
			return true;
		}

		// Not moving on this axis: collision is only possible if the mover is
		// already within the obstacle's span here.
		if (origin <= min || origin >= max)
		{
			entry = 0f;
			exit = 0f;
			return false;
		}
		entry = float.NegativeInfinity;
		exit = float.PositiveInfinity;
		return true;
	}

	private void BounceOnScreenEdges()
	{
		Vector2 screen = GetViewportRect().Size;
		Vector2 pos = GlobalPosition;

		if (pos.X < 0f)
		{
			pos.X = 0f;
			_direction.X = Mathf.Abs(_direction.X);
		}
		else if (pos.X + Size.X > screen.X)
		{
			pos.X = screen.X - Size.X;
			_direction.X = -Mathf.Abs(_direction.X);
		}

		if (pos.Y < 0f)
		{
			pos.Y = 0f;
			_direction.Y = Mathf.Abs(_direction.Y);
		}
		else if (pos.Y + Size.Y > screen.Y)
		{
			pos.Y = screen.Y - Size.Y;
			_direction.Y = -Mathf.Abs(_direction.Y);
		}

		GlobalPosition = pos;
	}

	/// <summary>
	/// Safety net: ejects the character along the shallowest axis if it ends up
	/// overlapping a bin (e.g. spawned inside one, or pushed in by another
	/// character). Position-only correction, no bounce.
	/// </summary>
	private void DepenetrateFrom(Bin bin)
	{
		if (bin == null)
			return;

		Rect2 self = GetGlobalRect();
		Rect2 obstacle = bin.GetGlobalRect();
		if (!self.Intersects(obstacle))
			return;

		float overlapLeft = self.End.X - obstacle.Position.X;
		float overlapRight = obstacle.End.X - self.Position.X;
		float overlapTop = self.End.Y - obstacle.Position.Y;
		float overlapBottom = obstacle.End.Y - self.Position.Y;

		float minX = Mathf.Min(overlapLeft, overlapRight);
		float minY = Mathf.Min(overlapTop, overlapBottom);

		Vector2 pos = GlobalPosition;
		if (minX < minY)
			pos.X += overlapLeft < overlapRight
				? -(overlapLeft + SeparationEpsilon)
				: overlapRight + SeparationEpsilon;
		else
			pos.Y += overlapTop < overlapBottom
				? -(overlapTop + SeparationEpsilon)
				: overlapBottom + SeparationEpsilon;
		GlobalPosition = pos;
	}
}
