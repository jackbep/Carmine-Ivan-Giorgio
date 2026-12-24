using System;
using Godot;

namespace CarmineGame.Autoload;

/// <summary>
/// Procedural retro-cyberpunk audio synthesizer using <see cref="AudioStreamGenerator"/>.
/// Generates crisp sound effects with zero external audio assets and zero runtime allocations per play.
/// </summary>
public partial class SoundManager : Node
{
	private const int SampleRate = 22050;
	private const int VoicePoolSize = 10;

	public static SoundManager Instance { get; private set; } = null!;

	private enum WaveShape
	{
		Square,
		Saw,
		Triangle,
		Sine,
		Noise
	}

	private sealed class Voice
	{
		public AudioStreamPlayer Player = null!;
		public AudioStreamGeneratorPlayback? Playback;
		public bool Active;
		public float Elapsed;
		public float Duration;
		public float StartFreq;
		public float EndFreq;
		public float Volume;
		public WaveShape Shape;
		public float Phase;
		public uint NoiseState = 0x12345678u;
	}

	private readonly Voice[] _voices = new Voice[VoicePoolSize];
	private readonly Vector2[] _frameBuffer = new Vector2[1024];
	private int _nextVoiceIndex;
	private bool _headless;

	public bool SoundEnabled { get; set; } = true;
	public float MasterVolume { get; set; } = 0.75f;

	public override void _EnterTree()
	{
		if (Instance is not null && Instance != this)
		{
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
		_headless = DisplayServer.GetName() == "headless";
		if (_headless)
		{
			return;
		}

		for (int i = 0; i < VoicePoolSize; i++)
		{
			var gen = new AudioStreamGenerator
			{
				MixRate = SampleRate,
				BufferLength = 0.12f
			};

			var player = new AudioStreamPlayer
			{
				Stream = gen,
				VolumeDb = -6.0f
			};
			AddChild(player);
			player.Play();

			_voices[i] = new Voice
			{
				Player = player,
				Playback = player.GetStreamPlayback() as AudioStreamGeneratorPlayback
			};
		}
	}

	public override void _ExitTree()
	{
		if (Instance == this)
		{
			Instance = null!;
		}
	}

	public override void _Process(double delta)
	{
		if (_headless || !SoundEnabled)
		{
			return;
		}

		for (int i = 0; i < VoicePoolSize; i++)
		{
			Voice v = _voices[i];
			if (!v.Active || v.Playback is null)
			{
				continue;
			}

			int available = Math.Min(v.Playback.GetFramesAvailable(), _frameBuffer.Length);
			if (available <= 0)
			{
				continue;
			}

			float dtPerSample = 1.0f / SampleRate;
			int written = 0;
			for (int s = 0; s < available; s++)
			{
				if (v.Elapsed >= v.Duration)
				{
					v.Active = false;
					break;
				}

				float t = v.Elapsed / v.Duration;
				float freq = Mathf.Lerp(v.StartFreq, v.EndFreq, t);
				float env = (1.0f - t) * (1.0f - t);

				v.Phase = (v.Phase + freq * dtPerSample) % 1.0f;
				float sample = SampleWave(v) * env * v.Volume * MasterVolume;
				_frameBuffer[s] = new Vector2(sample, sample);
				v.Elapsed += dtPerSample;
				written++;
			}

			if (written > 0)
			{
				if (written == _frameBuffer.Length)
				{
					v.Playback.PushBuffer(_frameBuffer);
				}
				else
				{
					for (int s = 0; s < written; s++)
					{
						v.Playback.PushFrame(_frameBuffer[s]);
					}
				}
			}
		}
	}

	public void PlayJump(bool isDouble = false) =>
		PlayTone(isDouble ? 360f : 260f, isDouble ? 680f : 520f, 0.11f, 0.22f, WaveShape.Triangle);

	public void PlayDash(bool overdrive = false) =>
		PlayTone(overdrive ? 760f : 540f, 160f, 0.14f, 0.25f, WaveShape.Noise);

	public void PlayShoot() =>
		PlayTone(820f, 240f, 0.075f, 0.16f, WaveShape.Square);

	public void PlayHit(bool isCrit) =>
		PlayTone(isCrit ? 1050f : 520f, isCrit ? 480f : 220f, 0.07f, isCrit ? 0.24f : 0.15f, WaveShape.Saw);

	public void PlayEnemyKill() =>
		PlayTone(440f, 110f, 0.16f, 0.28f, WaveShape.Noise);

	public void PlayOrbPickup() =>
		PlayTone(580f, 1080f, 0.12f, 0.22f, WaveShape.Sine);

	public void PlayShardPickup() =>
		PlayTone(880f, 1320f, 0.09f, 0.18f, WaveShape.Triangle);

	public void PlayPerfectDodge() =>
		PlayTone(660f, 1480f, 0.19f, 0.28f, WaveShape.Sine);

	public void PlayDamage() =>
		PlayTone(190f, 65f, 0.20f, 0.34f, WaveShape.Saw);

	public void PlayRelicPickup() =>
		PlayTone(520f, 1240f, 0.26f, 0.28f, WaveShape.Triangle);

	public void PlayPortal() =>
		PlayTone(330f, 990f, 0.28f, 0.26f, WaveShape.Sine);

	public void PlayBossWarning() =>
		PlayTone(140f, 95f, 0.42f, 0.35f, WaveShape.Saw);

	public void PlayExplosion() =>
		PlayTone(220f, 45f, 0.22f, 0.32f, WaveShape.Noise);

	public void PlayCheckpoint() =>
		PlayTone(520f, 1040f, 0.16f, 0.22f, WaveShape.Triangle);

	public void PlayChronoBurst() =>
		PlayTone(920f, 140f, 0.28f, 0.30f, WaveShape.Sine);

	private void PlayTone(float startFreq, float endFreq, float duration, float volume, WaveShape shape)
	{
		if (_headless || !SoundEnabled)
		{
			return;
		}

		Voice v = _voices[_nextVoiceIndex];
		_nextVoiceIndex = (_nextVoiceIndex + 1) % VoicePoolSize;
		v.Active = true;
		v.Elapsed = 0f;
		v.Duration = MathF.Max(0.02f, duration);
		v.StartFreq = startFreq;
		v.EndFreq = endFreq;
		v.Volume = volume;
		v.Shape = shape;
		v.Phase = 0f;
	}

	private static float SampleWave(Voice v)
	{
		switch (v.Shape)
		{
			case WaveShape.Square:
				return v.Phase < 0.5f ? 1.0f : -1.0f;
			case WaveShape.Saw:
				return 2.0f * v.Phase - 1.0f;
			case WaveShape.Triangle:
				return 1.0f - 4.0f * MathF.Abs(v.Phase - 0.5f);
			case WaveShape.Sine:
				return MathF.Sin(v.Phase * MathF.Tau);
			case WaveShape.Noise:
				v.NoiseState ^= v.NoiseState << 13;
				v.NoiseState ^= v.NoiseState >> 17;
				v.NoiseState ^= v.NoiseState << 5;
				return ((v.NoiseState & 0xFFFFu) / 32767.5f) - 1.0f;
			default:
				return 0f;
		}
	}
}
