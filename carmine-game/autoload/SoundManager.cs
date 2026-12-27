using System;
using System.Collections.Generic;
using Godot;

namespace CarmineGame.Autoload;

public enum MusicContext
{
	Menu,
	Exploration,
	Combat,
	DeathRun,
	VerticalTower,
	BossFight,
	ReverseRun,
	Calm
}

/// <summary>
/// Centralized procedural audio &amp; adaptive music engine (SFX + multi-layer synthwave/minimal
/// electronic soundtrack) using <see cref="AudioStreamGenerator"/> and runtime audio buses
/// (<c>Master</c>, <c>Music</c>, <c>SFX</c>). Automatically prefers external <c>.ogg</c>/<c>.wav</c>
/// files in <c>res://audio/music/</c> and <c>res://audio/sfx/</c> if present.
/// </summary>
public partial class SoundManager : Node
{
	private const int SampleRate = 22050;
	private const int VoicePoolSize = 12;
	private const string BusMaster = "Master";
	private const string BusMusic = "Music";
	private const string BusSfx = "SFX";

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
	private readonly Vector2[] _musicBuffer = new Vector2[1024];
	private readonly Dictionary<string, AudioStream> _externalSfxCache = new(StringComparer.Ordinal);

	private AudioStreamPlayer? _musicPlayer;
	private AudioStreamPlayer? _externalMusicPlayer;
	private AudioStreamGeneratorPlayback? _musicPlayback;
	private AudioStreamPlayer? _externalSfxPlayer;

	private int _nextVoiceIndex;
	private bool _headless;
	private bool _busesConfigured;

	// Music synth state (zero-allocation warm minimal ambient/electronic engine)
	private const int DelayBufferLength = 7276; // ~330ms at 22050 Hz
	private MusicContext _musicContext = MusicContext.Menu;
	private float _vitalityRatio = 1.0f;
	private float _slowTimeFactor = 1.0f;
	private float _musicStepTimer;
	private int _musicStep; // 0..63 (8 bars x 8 eighth-notes: Section A + Section B)

	private float _padPhaseA1, _padPhaseA2, _padPhaseB1, _padPhaseB2, _padPhaseC1, _padPhaseC2;
	private float _padFreqA = 220f, _padFreqB = 261.63f, _padFreqC = 329.63f;
	private float _bassPhase, _bassFreq = 110f, _bassEnv;
	private float _pluckPhase, _pluckFreq = 440f, _pluckEnv, _pluckAttack;
	private float _kickEnv, _kickPhase;
	private float _snareEnv, _snarePhase;
	private float _hatEnv, _hatLp;
	private float _gtrPhase1, _gtrPhase5, _gtrPhase8, _gtrFreq = 73.42f, _gtrEnv, _gtrDecay = 0.9994f, _gtrAttack;
	private float _gtrCabLp1, _gtrCabLp2, _gtrGain;
	private float _slowPitchSmooth = 1.0f;
	private float _lp1, _lp2, _lpAlphaSmooth = 0.42f;
	private float _padGain = 0.4f, _bassGain, _pluckGain, _drumGain;
	private uint _musicNoise = 0x9E3779B9u;

	private readonly float[] _delayBuffer = new float[DelayBufferLength];
	private int _delayIndex;

	private bool _soundEnabled = true;
	private float _masterVolume = 0.75f;
	private float _musicVolume = 0.65f;
	private float _sfxVolume = 0.85f;

	public bool SoundEnabled
	{
		get => _soundEnabled;
		set { _soundEnabled = value; ApplyBusVolumes(); }
	}

	public float MasterVolume
	{
		get => _masterVolume;
		set { _masterVolume = Mathf.Clamp(value, 0f, 1f); ApplyBusVolumes(); }
	}

	public float MusicVolume
	{
		get => _musicVolume;
		set { _musicVolume = Mathf.Clamp(value, 0f, 1f); ApplyBusVolumes(); }
	}

	public float SfxVolume
	{
		get => _sfxVolume;
		set { _sfxVolume = Mathf.Clamp(value, 0f, 1f); ApplyBusVolumes(); }
	}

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

		ConfigureAudioBuses();

		for (int i = 0; i < VoicePoolSize; i++)
		{
			var gen = new AudioStreamGenerator { MixRate = SampleRate, BufferLength = 0.12f };
			var player = new AudioStreamPlayer { Stream = gen, Bus = BusSfx, VolumeDb = -4.0f };
			AddChild(player);
			player.Play();

			_voices[i] = new Voice
			{
				Player = player,
				Playback = player.GetStreamPlayback() as AudioStreamGeneratorPlayback
			};
		}

		_externalSfxPlayer = new AudioStreamPlayer { Bus = BusSfx, VolumeDb = -2.0f };
		AddChild(_externalSfxPlayer);

		var musicGen = new AudioStreamGenerator { MixRate = SampleRate, BufferLength = 0.18f };
		_musicPlayer = new AudioStreamPlayer { Stream = musicGen, Bus = BusMusic, VolumeDb = -10.0f };
		AddChild(_musicPlayer);
		_musicPlayer.Play();
		_musicPlayback = _musicPlayer.GetStreamPlayback() as AudioStreamGeneratorPlayback;

		_externalMusicPlayer = new AudioStreamPlayer { Bus = BusMusic, VolumeDb = -8.0f };
		AddChild(_externalMusicPlayer);

		ApplyBusVolumes();
	}

	public override void _ExitTree()
	{
		if (Instance == this)
		{
			Instance = null!;
		}
	}

	public void SetMusicContext(MusicContext ctx, float vitalityRatio = 1.0f)
	{
		if (_musicContext != ctx)
		{
			_musicContext = ctx;
			TryLoadExternalMusic(ctx);
		}
		_vitalityRatio = Mathf.Clamp(vitalityRatio, 0f, 1f);
	}

	public void UpdateVitalityRatio(float vitalityRatio)
	{
		_vitalityRatio = Mathf.Clamp(vitalityRatio, 0f, 1f);
	}

	public void SetSlowTimeFactor(float factor)
	{
		_slowTimeFactor = Mathf.Clamp(factor, 0.25f, 1.0f);
	}

	private void ConfigureAudioBuses()
	{
		if (_busesConfigured)
		{
			return;
		}
		_busesConfigured = true;

		if (AudioServer.GetBusIndex(BusMusic) < 0)
		{
			int idx = AudioServer.BusCount;
			AudioServer.AddBus(idx);
			AudioServer.SetBusName(idx, BusMusic);
			AudioServer.SetBusSend(idx, BusMaster);
		}

		if (AudioServer.GetBusIndex(BusSfx) < 0)
		{
			int idx = AudioServer.BusCount;
			AudioServer.AddBus(idx);
			AudioServer.SetBusName(idx, BusSfx);
			AudioServer.SetBusSend(idx, BusMaster);
		}
	}

	private void ApplyBusVolumes()
	{
		if (_headless)
		{
			return;
		}

		int masterIdx = AudioServer.GetBusIndex(BusMaster);
		if (masterIdx >= 0)
		{
			AudioServer.SetBusMute(masterIdx, !_soundEnabled);
			AudioServer.SetBusVolumeDb(masterIdx, LinearToDb(_masterVolume));
		}

		int musicIdx = AudioServer.GetBusIndex(BusMusic);
		if (musicIdx >= 0)
		{
			AudioServer.SetBusMute(musicIdx, !_soundEnabled);
			AudioServer.SetBusVolumeDb(musicIdx, LinearToDb(_musicVolume));
		}

		int sfxIdx = AudioServer.GetBusIndex(BusSfx);
		if (sfxIdx >= 0)
		{
			AudioServer.SetBusMute(sfxIdx, !_soundEnabled);
			AudioServer.SetBusVolumeDb(sfxIdx, LinearToDb(_sfxVolume));
		}
	}

	private static float LinearToDb(float linear) =>
		linear <= 0.001f ? -80f : Mathf.LinearToDb(linear);

	private void TryLoadExternalMusic(MusicContext ctx)
	{
		if (_externalMusicPlayer is null || _musicPlayer is null)
		{
			return;
		}

		string trackName = ctx switch
		{
			MusicContext.Menu => "menu",
			MusicContext.Combat => "combat",
			MusicContext.DeathRun => "deathrun",
			MusicContext.VerticalTower => "tower",
			MusicContext.BossFight => "boss",
			MusicContext.ReverseRun => "reverse",
			MusicContext.Calm => "calm",
			_ => "exploration"
		};

		string oggPath = $"res://audio/music/{trackName}.ogg";
		if (ResourceLoader.Exists(oggPath))
		{
			AudioStream? stream = GD.Load<AudioStream>(oggPath);
			if (stream is not null)
			{
				_musicPlayer.StreamPaused = true;
				_externalMusicPlayer.Stream = stream;
				_externalMusicPlayer.Play();
				return;
			}
		}

		_externalMusicPlayer.Stop();
		_musicPlayer.StreamPaused = false;
	}

	public override void _Process(double delta)
	{
		if (_headless || !SoundEnabled)
		{
			return;
		}

		ProcessSfxVoices();
		if (_externalMusicPlayer is null || !_externalMusicPlayer.Playing)
		{
			ProcessAdaptiveMusic();
		}
	}

	private void ProcessSfxVoices()
	{
		const float dtPerSample = 1.0f / SampleRate;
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
				float env = t < 0.08f ? (t / 0.08f) : (1.0f - t) * (1.0f - t);

				v.Phase = (v.Phase + freq * dtPerSample) % 1.0f;
				float sample = SampleWave(v) * env * v.Volume;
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

	// 16-bar progression (Section A + Section B + Variation)
	private static readonly float[] ChordRoots =
	{
		110.00f, 87.31f, 130.81f, 98.00f,  110.00f, 146.83f, 87.31f, 98.00f,
		110.00f, 130.81f, 146.83f, 98.00f, 87.31f, 98.00f, 110.00f, 82.41f
	};
	private static readonly float[] ChordThirds =
	{
		261.63f, 220.00f, 329.63f, 246.94f, 261.63f, 261.63f, 220.00f, 246.94f,
		261.63f, 329.63f, 261.63f, 246.94f, 220.00f, 246.94f, 261.63f, 246.94f
	};
	private static readonly float[] ChordSevenths =
	{
		392.00f, 329.63f, 493.88f, 329.63f, 392.00f, 349.23f, 329.63f, 329.63f,
		392.00f, 493.88f, 349.23f, 392.00f, 329.63f, 329.63f, 392.00f, 329.63f
	};

	// A-minor / Aeolian warm scale for melodic plucks (Hz)
	private static readonly float[] ScaleHz = { 220.00f, 246.94f, 261.63f, 293.66f, 329.63f, 349.23f, 392.00f, 440.00f, 493.88f, 523.25f };
	// 8-bar melodic cell (64 eighth-notes), varied on bars 8..15
	private static readonly int[] PluckPattern =
	{
		0, -1, 4, -1, 3, 2, -1, -1,   1, -1, 4, -1, 5, -1, 4, -1,
		2, -1, 6, -1, 4, -1, 2, -1,   3, -1, 5, -1, 4, 2, -1, -1,
		0, -1, 4, 7, -1, 4, 2, -1,    3, -1, 5, -1, 7, -1, 5, -1,
		1, -1, 5, -1, 4, -1, 2, 4,    3, -1, 6, -1, 4, -1, 2, -1
	};

	// Boss D-Phrygian / Aeolian Electric Guitar Riff (16 bars root notes in Hz)
	private static readonly float[] BossRiffRoots =
	{
		73.42f, 73.42f, 77.78f, 87.31f,  73.42f, 98.00f, 87.31f, 77.78f,
		73.42f, 77.78f, 98.00f, 116.54f, 130.81f, 116.54f, 98.00f, 87.31f
	};
	// 8th-note riff articulation: 0=rest, 1=palm-mute chug, 2=open sustain power chord
	private static readonly int[] BossRiffArticulation =
	{
		2, 1, 1, 2, 1, 0, 2, 1,
		2, 1, 1, 1, 2, 1, 2, 0
	};

	private void ProcessAdaptiveMusic()
	{
		if (_musicPlayback is null)
		{
			return;
		}

		int available = Math.Min(_musicPlayback.GetFramesAvailable(), _musicBuffer.Length);
		if (available <= 0)
		{
			return;
		}

		const float dtPerSample = 1.0f / SampleRate;
		float baseBpm = _musicContext switch
		{
			MusicContext.Menu => 76f,
			MusicContext.Calm => 72f,
			MusicContext.ReverseRun => 98f,
			MusicContext.DeathRun => 124f,
			MusicContext.BossFight => 126f,
			MusicContext.Combat => 112f,
			MusicContext.VerticalTower => 106f,
			_ => 92f
		};

		// Target layer gains for smooth crossfading
		float targetPad = _musicContext switch
		{
			MusicContext.BossFight => 0.16f,
			MusicContext.Calm => 0.48f,
			_ => 0.40f
		};
		float targetBass = _musicContext switch
		{
			MusicContext.Menu => 0.10f,
			MusicContext.Calm => 0.16f,
			MusicContext.BossFight => 0.48f,
			MusicContext.DeathRun => 0.40f,
			_ => 0.34f
		};
		float targetPluck = _musicContext switch
		{
			MusicContext.Menu => 0.18f,
			MusicContext.Calm => 0.24f,
			MusicContext.BossFight => 0.22f,
			_ => 0.32f
		};
		float targetDrum = _musicContext switch
		{
			MusicContext.Menu or MusicContext.Calm => 0.0f,
			MusicContext.Exploration or MusicContext.ReverseRun => 0.20f,
			MusicContext.BossFight => 0.46f,
			_ => 0.36f
		};
		float targetGtr = _musicContext == MusicContext.BossFight ? 0.44f : 0.0f;

		bool criticalVitality = _vitalityRatio > 0f && _vitalityRatio < 0.20f;
		float slowT = Mathf.Clamp((_slowTimeFactor - 0.30f) / 0.70f, 0f, 1f);
		float targetSlowPitch = Mathf.Lerp(0.76f, 1.0f, slowT);
		float baseLpAlpha = criticalVitality ? 0.18f : (_musicContext is MusicContext.Menu or MusicContext.Calm ? 0.34f : 0.52f);
		float targetLpAlpha = baseLpAlpha * Mathf.Lerp(0.45f, 1.0f, slowT);

		for (int s = 0; s < available; s++)
		{
			_padGain = Mathf.MoveToward(_padGain, targetPad, dtPerSample * 0.55f);
			_bassGain = Mathf.MoveToward(_bassGain, targetBass, dtPerSample * 0.55f);
			_pluckGain = Mathf.MoveToward(_pluckGain, targetPluck, dtPerSample * 0.55f);
			_drumGain = Mathf.MoveToward(_drumGain, targetDrum, dtPerSample * 0.55f);
			_gtrGain = Mathf.MoveToward(_gtrGain, targetGtr, dtPerSample * 0.75f);
			_slowPitchSmooth = Mathf.MoveToward(_slowPitchSmooth, targetSlowPitch, dtPerSample * 1.4f);
			_lpAlphaSmooth = Mathf.MoveToward(_lpAlphaSmooth, targetLpAlpha, dtPerSample * 1.4f);

			float stepDur = 60f / (baseBpm * _slowPitchSmooth) / 2f; // 8th notes
			_musicStepTimer += dtPerSample;
			if (_musicStepTimer >= stepDur)
			{
				_musicStepTimer -= stepDur;
				_musicStep = (_musicStep + 1) % 128; // 16 bars

				int bar = _musicStep / 8;
				int stepInBar = _musicStep % 8;

				if (_musicContext == MusicContext.BossFight)
				{
					float riffHz = BossRiffRoots[bar];
					int art = BossRiffArticulation[_musicStep % 16];
					if (art > 0)
					{
						_gtrFreq = riffHz;
						_gtrEnv = art == 2 ? 1.0f : 0.78f;
						_gtrDecay = art == 2 ? 0.99978f : 0.99865f; // Sustain vs palm-mute chug
						_gtrAttack = 0f;
						_bassFreq = riffHz;
						_bassEnv = art == 2 ? 1.0f : 0.75f;
					}

					// Harmonized high lead in Section B (bars 8..15)
					int leadIdx = PluckPattern[_musicStep % 64];
					if (bar >= 8 && leadIdx >= 0)
					{
						_pluckFreq = ScaleHz[leadIdx] * 1.498f; // D-minor harmonic lead
						_pluckEnv = 0.85f;
						_pluckAttack = 0f;
					}

					if (stepInBar == 0 || stepInBar == 3 || stepInBar == 4)
					{
						_kickEnv = 1.0f;
						_kickPhase = 0f;
					}
					if (stepInBar == 2 || stepInBar == 6)
					{
						_snareEnv = 1.0f;
						_snarePhase = 0f;
					}
					_hatEnv = (stepInBar & 1) == 1 ? 0.55f : 0.30f;
				}
				else
				{
					// Bass note on downbeats & syncopated pickup in Section B
					if (stepInBar == 0 || (bar >= 4 && stepInBar == 5) || (_musicContext is MusicContext.Combat or MusicContext.DeathRun && stepInBar == 3))
					{
						_bassFreq = ChordRoots[bar];
						_bassEnv = 1.0f;
					}

					// Melodic pluck with real rests & scenario-specific contour
					int patIdx = _musicContext == MusicContext.ReverseRun
						? 63 - (_musicStep % 64)
						: (_musicStep % 64);
					int noteIdx = PluckPattern[patIdx];
					bool playPluck = noteIdx >= 0 && (_musicContext is not (MusicContext.Menu or MusicContext.Calm) || stepInBar == 0 || stepInBar == 4);
					if (playPluck)
					{
						float oct = _musicContext == MusicContext.VerticalTower && bar >= 8 ? 1.5f : (bar >= 12 ? 1.25f : 1.0f);
						_pluckFreq = ScaleHz[noteIdx] * oct;
						_pluckEnv = 1.0f;
						_pluckAttack = 0.0f;
					}

					if (_drumGain > 0.01f)
					{
						if (stepInBar == 0 || stepInBar == 4 || (_musicContext == MusicContext.DeathRun && stepInBar == 6))
						{
							_kickEnv = 1.0f;
							_kickPhase = 0.0f;
						}
						if (_musicContext is MusicContext.Combat or MusicContext.DeathRun && (stepInBar == 2 || stepInBar == 6))
						{
							_snareEnv = 0.55f;
							_snarePhase = 0f;
						}
						if ((stepInBar & 1) == 1)
						{
							_hatEnv = (bar >= 4 || _musicContext != MusicContext.Exploration) ? 0.52f : 0.28f;
						}
					}
				}
			}

			int curBar = _musicStep / 8;
			float padScale = (_musicContext == MusicContext.BossFight ? 0.8909f : 1.0f) * _slowPitchSmooth;
			_padFreqA = Mathf.Lerp(_padFreqA, ChordRoots[curBar] * 2f * padScale, dtPerSample * 3.5f);
			_padFreqB = Mathf.Lerp(_padFreqB, ChordThirds[curBar] * padScale, dtPerSample * 3.5f);
			_padFreqC = Mathf.Lerp(_padFreqC, ChordSevenths[curBar] * padScale, dtPerSample * 3.5f);

			// 1) Warm detuned sine+triangle pad
			_padPhaseA1 = (_padPhaseA1 + _padFreqA * 0.9965f * dtPerSample) % 1.0f;
			_padPhaseA2 = (_padPhaseA2 + _padFreqA * 1.0035f * dtPerSample) % 1.0f;
			_padPhaseB1 = (_padPhaseB1 + _padFreqB * 0.997f * dtPerSample) % 1.0f;
			_padPhaseB2 = (_padPhaseB2 + _padFreqB * 1.003f * dtPerSample) % 1.0f;
			_padPhaseC1 = (_padPhaseC1 + _padFreqC * 0.998f * dtPerSample) % 1.0f;
			_padPhaseC2 = (_padPhaseC2 + _padFreqC * 1.002f * dtPerSample) % 1.0f;

			float pad = (MathF.Sin(_padPhaseA1 * MathF.Tau) + MathF.Sin(_padPhaseA2 * MathF.Tau)
				+ MathF.Sin(_padPhaseB1 * MathF.Tau) + MathF.Sin(_padPhaseB2 * MathF.Tau)
				+ (1f - 4f * MathF.Abs(_padPhaseC1 - 0.5f)) * 0.5f + MathF.Sin(_padPhaseC2 * MathF.Tau) * 0.6f) * 0.08f * _padGain;

			// 2) Warm rounded bass
			_bassPhase = (_bassPhase + _bassFreq * _slowPitchSmooth * dtPerSample) % 1.0f;
			float bassEnvShape = _bassEnv * (1.0f - MathF.Pow(_bassEnv, 8f));
			float bass = (MathF.Sin(_bassPhase * MathF.Tau) + 0.18f * MathF.Sin(_bassPhase * MathF.Tau * 2f)) * bassEnvShape * 0.55f * _bassGain;
			_bassEnv *= 0.99982f;

			// 3) Soft electric-piano pluck / boss harmony lead
			float pluck = 0f;
			if (_pluckEnv > 0.001f)
			{
				_pluckPhase = (_pluckPhase + _pluckFreq * _slowPitchSmooth * dtPerSample) % 1.0f;
				_pluckAttack = MathF.Min(1.0f, _pluckAttack + dtPerSample * 100f);
				float tri = 1.0f - 4.0f * MathF.Abs(_pluckPhase - 0.5f);
				pluck = (MathF.Sin(_pluckPhase * MathF.Tau) * 0.78f + tri * 0.22f) * _pluckAttack * _pluckEnv * 0.28f * _pluckGain;
				_pluckEnv *= 0.99972f;
			}

			// 4) Procedural Electric Guitar (Power Chord Root + 5th + Octave + Asymmetric Overdrive + Cabinet Filter)
			float gtr = 0f;
			if (_gtrGain > 0.001f && _gtrEnv > 0.001f)
			{
				float gf = _gtrFreq * _slowPitchSmooth;
				_gtrPhase1 = (_gtrPhase1 + gf * dtPerSample) % 1.0f;
				_gtrPhase5 = (_gtrPhase5 + gf * 1.4983f * dtPerSample) % 1.0f;
				_gtrPhase8 = (_gtrPhase8 + gf * 2.0f * dtPerSample) % 1.0f;
				_gtrAttack = MathF.Min(1.0f, _gtrAttack + dtPerSample * 180f); // 5.5ms pick transient

				float str1 = (2f * _gtrPhase1 - 1f) * 0.55f + MathF.Sin(_gtrPhase1 * MathF.Tau) * 0.45f;
				float str5 = (2f * _gtrPhase5 - 1f) * 0.40f + MathF.Sin(_gtrPhase5 * MathF.Tau) * 0.35f;
				float str8 = MathF.Sin(_gtrPhase8 * MathF.Tau) * 0.30f;
				float rawGtr = (str1 + str5 + str8) * _gtrAttack * _gtrEnv;

				// Asymmetric warm tube overdrive -> 2-pole ~2.9kHz cabinet low-pass (zero harsh fizz)
				float driven = MathF.Tanh(rawGtr * 2.65f + 0.16f) - 0.158f;
				_gtrCabLp1 += 0.46f * (driven - _gtrCabLp1);
				_gtrCabLp2 += 0.46f * (_gtrCabLp1 - _gtrCabLp2);
				gtr = _gtrCabLp2 * 0.34f * _gtrGain;
				_gtrEnv *= _gtrDecay;
			}

			// 5) Deep sine kick, punchy snare & soft filtered shaker
			float drum = 0f;
			if (_kickEnv > 0.001f)
			{
				float kickFreq = 44f + 72f * (_kickEnv * _kickEnv);
				_kickPhase = (_kickPhase + kickFreq * dtPerSample) % 1.0f;
				drum += MathF.Sin(_kickPhase * MathF.Tau) * _kickEnv * 0.34f * _drumGain;
				_kickEnv *= 0.9991f;
			}
			if (_snareEnv > 0.001f)
			{
				_musicNoise ^= _musicNoise << 13;
				_musicNoise ^= _musicNoise >> 17;
				_musicNoise ^= _musicNoise << 5;
				float sn = ((_musicNoise & 0xFFFFu) / 32767.5f) - 1.0f;
				_snarePhase = (_snarePhase + 175f * dtPerSample) % 1.0f;
				drum += (MathF.Sin(_snarePhase * MathF.Tau) * 0.45f + sn * 0.40f) * _snareEnv * 0.22f * _drumGain;
				_snareEnv *= 0.9982f;
			}
			if (_hatEnv > 0.001f)
			{
				_musicNoise ^= _musicNoise << 13;
				_musicNoise ^= _musicNoise >> 17;
				_musicNoise ^= _musicNoise << 5;
				float n = ((_musicNoise & 0xFFFFu) / 32767.5f) - 1.0f;
				_hatLp += 0.22f * (n - _hatLp);
				drum += (n - _hatLp) * _hatEnv * 0.055f * _drumGain;
				_hatEnv *= 0.9955f;
			}

			// 6) Circular delay (air & depth) + 2-pole soft low-pass + clean Tanh headroom
			float dry = pad + bass + pluck + gtr + drum;
			float delayed = _delayBuffer[_delayIndex];
			_delayBuffer[_delayIndex] = dry * 0.45f + delayed * 0.28f;
			_delayIndex = (_delayIndex + 1) % DelayBufferLength;

			float wetMix = dry + delayed * 0.17f;
			_lp1 += _lpAlphaSmooth * (wetMix - _lp1);
			_lp2 += _lpAlphaSmooth * (_lp1 - _lp2);

			float outSample = MathF.Tanh(_lp2 * 0.92f) * 0.62f;
			_musicBuffer[s] = new Vector2(outSample, outSample);
		}

		if (available == _musicBuffer.Length)
		{
			_musicPlayback.PushBuffer(_musicBuffer);
		}
		else
		{
			for (int s = 0; s < available; s++)
			{
				_musicPlayback.PushFrame(_musicBuffer[s]);
			}
		}
	}

	// ---- Public SFX API (prefers res://audio/sfx/<key>.wav/.ogg if present) ----

	public void PlayJump(bool isDouble = false) =>
		PlaySfx("jump", isDouble ? 360f : 260f, isDouble ? 680f : 520f, 0.11f, 0.22f, WaveShape.Triangle);

	public void PlayLand(bool heavy = false) =>
		PlaySfx("land", heavy ? 140f : 180f, 55f, heavy ? 0.12f : 0.07f, heavy ? 0.24f : 0.14f, WaveShape.Noise);

	public void PlayDash(bool overdrive = false) =>
		PlaySfx("dash", overdrive ? 760f : 540f, 160f, 0.14f, 0.25f, WaveShape.Noise);

	public void PlaySlide() =>
		PlaySfx("slide", 420f, 190f, 0.11f, 0.16f, WaveShape.Noise);

	public void PlaySpring() =>
		PlaySfx("spring", 280f, 920f, 0.16f, 0.24f, WaveShape.Sine);

	public void PlayShoot() =>
		PlaySfx("shoot", 820f, 240f, 0.075f, 0.16f, WaveShape.Square);

	public void PlayHit(bool isCrit) =>
		PlaySfx("hit", isCrit ? 1050f : 520f, isCrit ? 480f : 220f, 0.07f, isCrit ? 0.24f : 0.15f, WaveShape.Saw);

	public void PlayEnemyKill() =>
		PlaySfx("kill", 440f, 110f, 0.16f, 0.28f, WaveShape.Noise);

	public void PlayOrbPickup() =>
		PlaySfx("orb", 580f, 1080f, 0.12f, 0.22f, WaveShape.Sine);

	public void PlayShardPickup() =>
		PlaySfx("shard", 880f, 1320f, 0.09f, 0.18f, WaveShape.Triangle);

	public void PlayPerfectDodge() =>
		PlaySfx("perfect_dodge", 660f, 1480f, 0.19f, 0.28f, WaveShape.Sine);

	public void PlayDamage() =>
		PlaySfx("damage", 190f, 65f, 0.20f, 0.34f, WaveShape.Saw);

	public void PlayRelicPickup() =>
		PlaySfx("relic", 520f, 1240f, 0.26f, 0.28f, WaveShape.Triangle);

	public void PlayPortal() =>
		PlaySfx("portal", 330f, 990f, 0.28f, 0.26f, WaveShape.Sine);

	public void PlayBossWarning() =>
		PlaySfx("boss_warn", 140f, 95f, 0.42f, 0.35f, WaveShape.Saw);

	public void PlayExplosion() =>
		PlaySfx("explosion", 220f, 45f, 0.22f, 0.32f, WaveShape.Noise);

	public void PlayCheckpoint() =>
		PlaySfx("checkpoint", 520f, 1040f, 0.16f, 0.22f, WaveShape.Triangle);

	public void PlayChronoBurst() =>
		PlaySfx("chrono_burst", 920f, 140f, 0.28f, 0.30f, WaveShape.Sine);

	public void PlayUiClick() =>
		PlaySfx("ui_click", 640f, 880f, 0.05f, 0.14f, WaveShape.Triangle);

	private void PlaySfx(string key, float startFreq, float endFreq, float duration, float volume, WaveShape shape)
	{
		if (_headless || !SoundEnabled)
		{
			return;
		}

		if (TryPlayExternalSfx(key))
		{
			return;
		}

		// Slight pitch/volume randomization so repetitive sounds stay organic
		float pitchJitter = 0.94f + GD.Randf() * 0.12f;
		float volJitter = 0.92f + GD.Randf() * 0.16f;
		PlayTone(startFreq * pitchJitter, endFreq * pitchJitter, duration, volume * volJitter, shape);
	}

	private bool TryPlayExternalSfx(string key)
	{
		if (_externalSfxPlayer is null)
		{
			return false;
		}

		if (_externalSfxCache.TryGetValue(key, out AudioStream? cached))
		{
			if (cached is not null)
			{
				_externalSfxPlayer.Stream = cached;
				_externalSfxPlayer.PitchScale = 0.95f + GD.Randf() * 0.10f;
				_externalSfxPlayer.Play();
				return true;
			}
			return false;
		}

		string wavPath = $"res://audio/sfx/{key}.wav";
		string oggPath = $"res://audio/sfx/{key}.ogg";
		string? found = ResourceLoader.Exists(wavPath) ? wavPath : (ResourceLoader.Exists(oggPath) ? oggPath : null);
		if (found is not null)
		{
			AudioStream? stream = GD.Load<AudioStream>(found);
			if (stream is not null)
			{
				_externalSfxCache[key] = stream;
				_externalSfxPlayer.Stream = stream;
				_externalSfxPlayer.Play();
				return true;
			}
		}

		return false;
	}

	private void PlayTone(float startFreq, float endFreq, float duration, float volume, WaveShape shape)
	{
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
