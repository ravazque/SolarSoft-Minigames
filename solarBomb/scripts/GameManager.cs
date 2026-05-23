using Godot;

/// <summary>
/// Central game controller. Handles drag-and-drop, scoring, the global speed
/// ramp, character-vs-character collisions, audio, and the game-over
/// conditions. Attach to the Main (Node2D) node.
/// </summary>
public partial class GameManager : Node2D
{
	[Export] public Node2D CharacterContainer { get; set; }
	[Export] public Bin BinA { get; set; }
	[Export] public Bin BinB { get; set; }

	[Export] public Label ScoreLabel { get; set; }
	[Export] public Control GameOverPanel { get; set; }
	[Export] public Label FinalScoreLabel { get; set; }
	[Export] public Button RestartButton { get; set; }

	// Audio. Assign one AudioStreamPlayer per slot in the inspector.
	[Export] public AudioStreamPlayer MusicPlayer { get; set; }
	[Export] public AudioStreamPlayer GrabSound { get; set; }
	[Export] public AudioStreamPlayer DropSound { get; set; }
	[Export] public AudioStreamPlayer GameOverSound { get; set; }
	[Export] public AudioStreamPlayer ResetSound { get; set; }

	/// <summary>
	/// When true, the drop sound also plays on a wrong-bin drop (the one that
	/// triggers game over). When false, a wrong drop plays only the game-over
	/// sound. Toggle from the inspector.
	/// </summary>
	[Export] public bool PlayDropSoundOnWrongDrop { get; set; } = false;

	/// <summary>
	/// Whether the background music loops. Applied to the music stream at
	/// startup, so it works regardless of the file's import settings.
	/// </summary>
	[Export] public bool LoopMusic { get; set; } = true;

	[Export] public int MaxActiveCharacters { get; set; } = 12;
	[Export] public float SpeedIncreasePerSecond { get; set; } = 0.05f;
	[Export] public float MaxSpeedMultiplier { get; set; } = 3.0f;

	private int _score;
	private float _elapsed;
	private bool _isGameOver;
	private bool _restarting;
	private Character _dragged;

	public override void _Ready()
	{
		if (GameOverPanel != null)
			GameOverPanel.Visible = false;
		if (RestartButton != null)
			RestartButton.Pressed += OnRestartPressed;

		ResolveAudioFallbacks();
		UpdateScoreLabel();

		ApplyMusicLoop();
		MusicPlayer?.Play();
	}

	/// <summary>
	/// If an audio player was left unassigned in the inspector, finds it by
	/// node path. Assumes the default layout: a node named "Audio" directly
	/// under Main with the five players named exactly as below. Inspector
	/// assignments, if any, still take priority.
	/// </summary>
	private void ResolveAudioFallbacks()
	{
		MusicPlayer   ??= GetNodeOrNull<AudioStreamPlayer>("Audio/MusicPlayer");
		GrabSound     ??= GetNodeOrNull<AudioStreamPlayer>("Audio/GrabSound");
		DropSound     ??= GetNodeOrNull<AudioStreamPlayer>("Audio/DropSound");
		GameOverSound ??= GetNodeOrNull<AudioStreamPlayer>("Audio/GameOverSound");
		ResetSound    ??= GetNodeOrNull<AudioStreamPlayer>("Audio/ResetSound");
	}

	/// <summary>
	/// Applies the LoopMusic toggle to the music stream. Looping is a property
	/// of the AudioStream resource, not the player. This handles OGG music; for
	/// WAV or MP3, set the loop in the file's Import settings instead.
	/// </summary>
	private void ApplyMusicLoop()
	{
		if (MusicPlayer?.Stream is AudioStreamOggVorbis ogg)
			ogg.Loop = LoopMusic;
	}

	public override void _Process(double delta)
	{
		if (_isGameOver)
			return;

		if (_dragged != null)
		{
			// Follow the mouse every frame, clamped to the play area.
			UpdateDraggedPosition();

			// Recover from a release we may have missed (e.g. the app lost
			// focus): poll the real button state.
			if (!Input.IsMouseButtonPressed(MouseButton.Left))
				EndDrag();
		}

		_elapsed += (float)delta;
		float multiplier = Mathf.Min(MaxSpeedMultiplier, 1f + _elapsed * SpeedIncreasePerSecond);

		// Push the speed multiplier and count only the unsorted characters:
		// sorted (contained) ones no longer threaten a game over.
		int unsorted = 0;
		foreach (Node child in CharacterContainer.GetChildren())
		{
			if (child is Character c)
			{
				c.SpeedMultiplier = multiplier;
				if (!c.IsContained)
					unsorted++;
			}
		}

		if (unsorted >= MaxActiveCharacters)
			GameOver();
	}

	public override void _PhysicsProcess(double delta)
	{
		if (_isGameOver)
			return;

		ResolveCharacterCollisions();
	}

	/// <summary>
	/// Makes free characters bounce off each other. Overlapping pairs are
	/// pushed apart along the shallowest axis and both reflect their direction
	/// on that axis. Dragged and sorted (contained) characters are excluded:
	/// sorted ones pass through each other inside their bin.
	/// </summary>
	private void ResolveCharacterCollisions()
	{
		var children = CharacterContainer.GetChildren();
		int count = children.Count;

		for (int i = 0; i < count; i++)
		{
			if (children[i] is not Character a || a.IsDragging || a.IsContained)
				continue;

			for (int j = i + 1; j < count; j++)
			{
				if (children[j] is not Character b || b.IsDragging || b.IsContained)
					continue;

				Rect2 ra = a.GetGlobalRect();
				Rect2 rb = b.GetGlobalRect();
				if (!ra.Intersects(rb))
					continue;

				float overlapX = Mathf.Min(ra.End.X - rb.Position.X, rb.End.X - ra.Position.X);
				float overlapY = Mathf.Min(ra.End.Y - rb.Position.Y, rb.End.Y - ra.Position.Y);

				if (overlapX < overlapY)
				{
					float push = overlapX * 0.5f;
					bool aIsLeft = ra.GetCenter().X < rb.GetCenter().X;
					a.GlobalPosition += new Vector2(aIsLeft ? -push : push, 0f);
					b.GlobalPosition += new Vector2(aIsLeft ? push : -push, 0f);
					a.ReflectDirection(true);
					b.ReflectDirection(true);
				}
				else
				{
					float push = overlapY * 0.5f;
					bool aIsAbove = ra.GetCenter().Y < rb.GetCenter().Y;
					a.GlobalPosition += new Vector2(0f, aIsAbove ? -push : push);
					b.GlobalPosition += new Vector2(0f, aIsAbove ? push : -push);
					a.ReflectDirection(false);
					b.ReflectDirection(false);
				}
			}
		}
	}

	public override void _UnhandledInput(InputEvent @event)
	{
		if (_isGameOver)
			return;

		// Only the press/release transitions matter here; the dragged
		// character is moved every frame in _Process. A character is grabbed
		// only on a fresh press over it, so moving the mouse out of the window
		// and back in with the button still held never grabs anything: you
		// must release and press again to grab the same or another character.
		if (@event is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left)
		{
			if (mb.Pressed)
				TryStartDrag();
			else
				EndDrag();
		}
	}

	/// <summary>
	/// Moves the dragged character to follow the mouse, clamped so it always
	/// stays fully inside the play area. When the mouse leaves the window the
	/// character slides along the nearest edge, staying visible and showing
	/// where it would land if released.
	/// </summary>
	private void UpdateDraggedPosition()
	{
		Vector2 target = GetGlobalMousePosition() - _dragged.Size / 2f;
		Vector2 screen = GetViewportRect().Size;
		target.X = Mathf.Clamp(target.X, 0f, screen.X - _dragged.Size.X);
		target.Y = Mathf.Clamp(target.Y, 0f, screen.Y - _dragged.Size.Y);
		_dragged.GlobalPosition = target;
	}

	private void TryStartDrag()
	{
		Vector2 mouse = GetGlobalMousePosition();
		var children = CharacterContainer.GetChildren();

		// Topmost first. Sorted characters are not pickable.
		for (int i = children.Count - 1; i >= 0; i--)
		{
			if (children[i] is Character c && !c.IsContained && c.GetGlobalRect().HasPoint(mouse))
			{
				_dragged = c;
				c.IsDragging = true;
				c.MoveToFront();
				GrabSound?.Play();
				return;
			}
		}
	}

	private void EndDrag()
	{
		if (_dragged == null)
			return;

		Character c = _dragged;
		_dragged = null;

		// The character is clamped inside the play area, so its center is
		// always a valid on-screen point even if the mouse was released
		// outside the window.
		Vector2 center = c.GetGlobalRect().GetCenter();

		if (BinA.GetGlobalRect().HasPoint(center))
			ResolveDrop(c, BinA);
		else if (BinB.GetGlobalRect().HasPoint(center))
			ResolveDrop(c, BinB);
		else
		{
			// Released on empty space: not a game over, so the drop sound
			// plays and the character resumes its autonomous movement.
			c.IsDragging = false;
			DropSound?.Play();
		}
	}

	private void ResolveDrop(Character c, Bin bin)
	{
		if (bin.BinType == c.CharacterType)
		{
			DropSound?.Play();
			_score++;
			UpdateScoreLabel();
			c.ContainInBin(bin); // stays alive, now bounces inside the bin
		}
		else
		{
			if (PlayDropSoundOnWrongDrop)
				DropSound?.Play();
			GameOver();
		}
	}

	private void GameOver()
	{
		if (_isGameOver)
			return;

		_isGameOver = true;
		GetTree().Paused = true;

		MusicPlayer?.Stop();
		GameOverSound?.Play();

		if (FinalScoreLabel != null)
			FinalScoreLabel.Text = $"Score: {_score}";
		if (GameOverPanel != null)
			GameOverPanel.Visible = true;
	}

	/// <summary>
	/// Plays the reset sound to completion before reloading, so the click is
	/// not cut off when the scene (and its audio nodes) is destroyed.
	/// </summary>
	private async void OnRestartPressed()
	{
		if (_restarting)
			return;
		_restarting = true;

		if (ResetSound != null && ResetSound.Stream != null)
		{
			ResetSound.Play();
			await ToSignal(ResetSound, AudioStreamPlayer.SignalName.Finished);
		}

		GetTree().Paused = false;
		GetTree().ReloadCurrentScene();
	}

	private void UpdateScoreLabel()
	{
		if (ScoreLabel != null)
			ScoreLabel.Text = $"Score: {_score}";
	}
}
