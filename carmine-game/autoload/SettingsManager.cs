using System;
using CarmineGame.UI;
using Godot;

namespace CarmineGame.Autoload;

/// <summary>
/// Autoload managing persistent video preferences (fullscreen/windowed and 16:9 resolution presets)
/// saved to <c>user://settings.cfg</c>, plus the global ESC settings overlay.
/// </summary>
public partial class SettingsManager : Node
{
	private const string SettingsPath = "user://settings.cfg";
	private const string VideoSection = "video";
	private const string KeyFullscreen = "fullscreen";
	private const string KeyResolutionIndex = "resolution_index";
	private const string KeyResolutionWidth = "resolution_width";
	private const string KeyResolutionHeight = "resolution_height";
	private const string KeyCameraZoom = "camera_zoom";
	private const string KeyScreenShake = "screen_shake";
	private const string KeySoundEnabled = "sound_enabled";
	private const string KeyMasterVolume = "master_volume";
	private const string KeyMusicVolume = "music_volume";
	private const string KeySfxVolume = "sfx_volume";
	private const int DefaultResolutionIndex = 3; // 1920x1080
	public const float DefaultCameraZoom = 1.0f;
	public const float MinCameraZoom = 0.5f;
	public const float MaxCameraZoom = 1.8f;

	private static readonly Vector2I[] ResolutionPresets =
	{
		new(1280, 720),
		new(1366, 768),
		new(1600, 900),
		new(1920, 1080),
		new(2560, 1440)
	};

	/// <summary>Singleton instance registered by the Godot Autoload system.</summary>
	public static SettingsManager Instance { get; private set; } = null!;

	private SettingsMenuOverlay? _overlay;

	public bool IsFullscreen { get; private set; }
	public int ResolutionIndex { get; private set; } = DefaultResolutionIndex;
	public float CameraZoom { get; private set; } = DefaultCameraZoom;
	public float ScreenShakeIntensity { get; private set; } = 1.0f;
	public bool SoundEnabled { get; private set; } = true;
	public float MasterVolume { get; private set; } = 0.75f;
	public float MusicVolume { get; private set; } = 0.65f;
	public float SfxVolume { get; private set; } = 0.85f;
	public Vector2I CurrentResolution => ResolutionPresets[ResolutionIndex];
	public int PresetCount => ResolutionPresets.Length;
	public bool CanDecreaseResolution => ResolutionIndex > 0;
	public bool CanIncreaseResolution => ResolutionIndex < ResolutionPresets.Length - 1;
	public bool IsMenuOpen => _overlay is not null && IsInstanceValid(_overlay) && _overlay.Visible;

	public event Action? OnSettingsChanged;

	public override void _EnterTree()
	{
		if (Instance is not null && Instance != this)
		{
			GD.PushWarning("SettingsManager: duplicate instance detected, freeing extra node.");
			QueueFree();
			return;
		}

		Instance = this;
	}

	public override void _Ready()
	{
		if (Instance != this)
		{
			return;
		}

		ProcessMode = ProcessModeEnum.Always;
		LoadSettings();

		_overlay = new SettingsMenuOverlay { Name = "SettingsMenuOverlay" };
		AddChild(_overlay);
	}

	public override void _ExitTree()
	{
		if (Instance == this)
		{
			OnSettingsChanged = null;
			Instance = null!;
		}
	}

	public void ToggleFullscreen()
	{
		SetFullscreen(!IsFullscreen);
	}

	public void SetFullscreen(bool fullscreen)
	{
		if (IsFullscreen == fullscreen)
		{
			return;
		}

		IsFullscreen = fullscreen;
		ApplyVideoSettings();
		SaveSettings();
		OnSettingsChanged?.Invoke();
	}

	public void IncreaseResolution()
	{
		SetResolutionIndex(ResolutionIndex + 1);
	}

	public void DecreaseResolution()
	{
		SetResolutionIndex(ResolutionIndex - 1);
	}

	public void SetResolutionIndex(int index)
	{
		int clamped = Mathf.Clamp(index, 0, ResolutionPresets.Length - 1);
		if (ResolutionIndex == clamped)
		{
			return;
		}

		ResolutionIndex = clamped;
		ApplyVideoSettings();
		SaveSettings();
		OnSettingsChanged?.Invoke();
	}

	public void SetCameraZoom(float zoom)
	{
		float clamped = MathF.Round(Mathf.Clamp(zoom, MinCameraZoom, MaxCameraZoom), 2);
		if (Mathf.IsEqualApprox(CameraZoom, clamped))
		{
			return;
		}

		CameraZoom = clamped;
		ApplyCameraZoom();
		SaveSettings();
		OnSettingsChanged?.Invoke();
	}

	public void ToggleSound()
	{
		SoundEnabled = !SoundEnabled;
		SyncAudioVolumes();
		SaveSettings();
		OnSettingsChanged?.Invoke();
	}

	public void SetScreenShake(float intensity)
	{
		float clamped = MathF.Round(Mathf.Clamp(intensity, 0f, 1.5f), 2);
		if (Mathf.IsEqualApprox(ScreenShakeIntensity, clamped)) return;
		ScreenShakeIntensity = clamped;
		SaveSettings();
		OnSettingsChanged?.Invoke();
	}

	public void SetMasterVolume(float volume)
	{
		float clamped = MathF.Round(Mathf.Clamp(volume, 0f, 1f), 2);
		if (Mathf.IsEqualApprox(MasterVolume, clamped)) return;
		MasterVolume = clamped;
		SyncAudioVolumes();
		SaveSettings();
		OnSettingsChanged?.Invoke();
	}

	public void SetMusicVolume(float volume)
	{
		float clamped = MathF.Round(Mathf.Clamp(volume, 0f, 1f), 2);
		if (Mathf.IsEqualApprox(MusicVolume, clamped)) return;
		MusicVolume = clamped;
		SyncAudioVolumes();
		SaveSettings();
		OnSettingsChanged?.Invoke();
	}

	public void SetSfxVolume(float volume)
	{
		float clamped = MathF.Round(Mathf.Clamp(volume, 0f, 1f), 2);
		if (Mathf.IsEqualApprox(SfxVolume, clamped)) return;
		SfxVolume = clamped;
		SyncAudioVolumes();
		SaveSettings();
		OnSettingsChanged?.Invoke();
	}

	private void SyncAudioVolumes()
	{
		if (SoundManager.Instance is not null)
		{
			SoundManager.Instance.SoundEnabled = SoundEnabled;
			SoundManager.Instance.MasterVolume = MasterVolume;
			SoundManager.Instance.MusicVolume = MusicVolume;
			SoundManager.Instance.SfxVolume = SfxVolume;
		}
	}

	public void OpenSettingsMenu()
	{
		if (_overlay is not null && IsInstanceValid(_overlay))
		{
			_overlay.OpenMenu();
		}
	}

	public void ApplyCameraZoom()
	{
		if (!IsInsideTree())
		{
			return;
		}

		Camera2D? cam = GetViewport()?.GetCamera2D();
		if (cam is not null && IsInstanceValid(cam))
		{
			cam.Zoom = new Vector2(CameraZoom, CameraZoom);
		}
	}

	public void LoadSettings()
	{
		var config = new ConfigFile();
		Error err = config.Load(SettingsPath);
		if (err == Error.Ok)
		{
			IsFullscreen = (bool)config.GetValue(VideoSection, KeyFullscreen, false);

			int width = (int)config.GetValue(VideoSection, KeyResolutionWidth, 0);
			int height = (int)config.GetValue(VideoSection, KeyResolutionHeight, 0);
			int savedIndex = (int)config.GetValue(VideoSection, KeyResolutionIndex, DefaultResolutionIndex);

			int matchedIndex = FindMatchingPresetIndex(width, height);
			ResolutionIndex = matchedIndex >= 0
				? matchedIndex
				: Mathf.Clamp(savedIndex, 0, ResolutionPresets.Length - 1);

			float savedZoom = (float)config.GetValue(VideoSection, KeyCameraZoom, DefaultCameraZoom);
			CameraZoom = MathF.Round(Mathf.Clamp(savedZoom, MinCameraZoom, MaxCameraZoom), 2);
			ScreenShakeIntensity = MathF.Round(Mathf.Clamp((float)config.GetValue(VideoSection, KeyScreenShake, 1.0f), 0f, 1.5f), 2);
			SoundEnabled = (bool)config.GetValue(VideoSection, KeySoundEnabled, true);
			MasterVolume = MathF.Round(Mathf.Clamp((float)config.GetValue(VideoSection, KeyMasterVolume, 0.75f), 0f, 1f), 2);
			MusicVolume = MathF.Round(Mathf.Clamp((float)config.GetValue(VideoSection, KeyMusicVolume, 0.65f), 0f, 1f), 2);
			SfxVolume = MathF.Round(Mathf.Clamp((float)config.GetValue(VideoSection, KeySfxVolume, 0.85f), 0f, 1f), 2);
		}
		else
		{
			IsFullscreen = false;
			ResolutionIndex = DefaultResolutionIndex;
			CameraZoom = DefaultCameraZoom;
			ScreenShakeIntensity = 1.0f;
			SoundEnabled = true;
			MasterVolume = 0.75f;
			MusicVolume = 0.65f;
			SfxVolume = 0.85f;
		}

		SyncAudioVolumes();

		ApplyVideoSettings();
		ApplyCameraZoom();
		OnSettingsChanged?.Invoke();
	}

	public void SaveSettings()
	{
		var config = new ConfigFile();
		config.SetValue(VideoSection, KeyFullscreen, IsFullscreen);
		config.SetValue(VideoSection, KeyResolutionIndex, ResolutionIndex);
		config.SetValue(VideoSection, KeyResolutionWidth, CurrentResolution.X);
		config.SetValue(VideoSection, KeyResolutionHeight, CurrentResolution.Y);
		config.SetValue(VideoSection, KeyCameraZoom, CameraZoom);
		config.SetValue(VideoSection, KeyScreenShake, ScreenShakeIntensity);
		config.SetValue(VideoSection, KeySoundEnabled, SoundEnabled);
		config.SetValue(VideoSection, KeyMasterVolume, MasterVolume);
		config.SetValue(VideoSection, KeyMusicVolume, MusicVolume);
		config.SetValue(VideoSection, KeySfxVolume, SfxVolume);

		Error err = config.Save(SettingsPath);
		if (err != Error.Ok)
		{
			GD.PushWarning($"SettingsManager: failed to save settings to '{SettingsPath}' ({err}).");
		}
	}

	public void ApplyVideoSettings()
	{
		if (DisplayServer.GetName() == "headless")
		{
			return;
		}

		if (IsFullscreen)
		{
			DisplayServer.WindowSetMode(DisplayServer.WindowMode.Fullscreen);
			return;
		}

		DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);
		ApplyWindowedSizeAndCenter();
		CallDeferred(MethodName.ApplyWindowedSizeAndCenter);
	}

	private void ApplyWindowedSizeAndCenter()
	{
		if (IsFullscreen || DisplayServer.GetName() == "headless")
		{
			return;
		}

		Vector2I targetSize = CurrentResolution;
		DisplayServer.WindowSetSize(targetSize);

		int screen = DisplayServer.WindowGetCurrentScreen();
		Rect2I usable = DisplayServer.ScreenGetUsableRect(screen);
		if (usable.Size == Vector2I.Zero)
		{
			Vector2I screenPos = DisplayServer.ScreenGetPosition(screen);
			Vector2I screenSize = DisplayServer.ScreenGetSize(screen);
			usable = new Rect2I(screenPos, screenSize);
		}

		int posX = usable.Position.X + (usable.Size.X - targetSize.X) / 2;
		int posY = Mathf.Max(usable.Position.Y, usable.Position.Y + (usable.Size.Y - targetSize.Y) / 2);
		DisplayServer.WindowSetPosition(new Vector2I(posX, posY));
	}

	private static int FindMatchingPresetIndex(int width, int height)
	{
		if (width <= 0 || height <= 0)
		{
			return -1;
		}

		for (int i = 0; i < ResolutionPresets.Length; i++)
		{
			if (ResolutionPresets[i].X == width && ResolutionPresets[i].Y == height)
			{
				return i;
			}
		}

		return -1;
	}
}
