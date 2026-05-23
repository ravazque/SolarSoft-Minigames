using Godot;

/// <summary>
/// Invisible character generator. Attach to a Marker2D placed in an open area.
/// Spawns characters of two types at an interval that shrinks over time. Each
/// type gets its own texture, assigned here in the inspector.
/// </summary>
public partial class Spawner : Node2D
{
	[Export] public PackedScene CharacterScene { get; set; }
	[Export] public Node2D CharacterContainer { get; set; }
	[Export] public Bin BinA { get; set; }
	[Export] public Bin BinB { get; set; }

	/// <summary>Texture for characters that belong in BinA.</summary>
	[Export] public Texture2D CharacterTextureA { get; set; }

	/// <summary>Texture for characters that belong in BinB.</summary>
	[Export] public Texture2D CharacterTextureB { get; set; }

	[Export] public float InitialSpawnInterval { get; set; } = 2.0f;
	[Export] public float MinSpawnInterval { get; set; } = 0.4f;
	[Export] public float IntervalDecreasePerSecond { get; set; } = 0.03f;
	[Export] public float SpawnAreaRadius { get; set; } = 24f;

	private float _elapsed;
	private float _accumulator;

	public override void _Process(double delta)
	{
		float dt = (float)delta;
		_elapsed += dt;
		_accumulator += dt;

		float interval = Mathf.Max(
			MinSpawnInterval,
			InitialSpawnInterval - _elapsed * IntervalDecreasePerSecond);

		if (_accumulator >= interval)
		{
			_accumulator = 0f;
			SpawnCharacter();
		}
	}

	private void SpawnCharacter()
	{
		if (CharacterScene == null || CharacterContainer == null || BinA == null || BinB == null)
		{
			GD.PushWarning("Spawner: missing references in the inspector, cannot spawn.");
			return;
		}

		Character character = CharacterScene.Instantiate<Character>();
		CharacterContainer.AddChild(character);

		// Pick a type at random. The image comes from this spawner's texture
		// exports; the type id is taken from the matching bin so the drop
		// check stays consistent.
		bool isTypeA = GD.Randf() < 0.5f;
		int type = isTypeA ? BinA.BinType : BinB.BinType;
		Texture2D texture = isTypeA ? CharacterTextureA : CharacterTextureB;
		character.Initialize(type, texture, BinA, BinB);

		Vector2 jitter = new Vector2(
			(GD.Randf() * 2f - 1f) * SpawnAreaRadius,
			(GD.Randf() * 2f - 1f) * SpawnAreaRadius);

		character.GlobalPosition = GlobalPosition + jitter - character.Size / 2f;
	}
}
