using System.Collections.Generic;
using Godot;

namespace PogoPatrol;

/// <summary>Synthesized square-wave sound effects (autoload), so the game ships without audio files.</summary>
public partial class Sfx : Node
{
	public static Sfx I { get; private set; }

	const int Rate = 22050;

	readonly Dictionary<string, AudioStreamWav> _sounds = new();
	readonly List<AudioStreamPlayer> _players = new();
	int _next;

	public override void _EnterTree() => I = this;

	public override void _Ready()
	{
		ProcessMode = ProcessModeEnum.Always;
		for (int i = 0; i < 14; i++)
		{
			var p = new AudioStreamPlayer();
			AddChild(p);
			_players.Add(p);
		}
		_sounds["jump"] = Synth(new[] { (320f, 720f, 0.12f) });
		_sounds["pogo"] = Synth(new[] { (220f, 520f, 0.08f) }, 0.15f);
		_sounds["superpogo"] = Synth(new[] { (200f, 950f, 0.22f) });
		_sounds["toggle"] = Synth(new[] { (600f, 600f, 0.04f), (900f, 900f, 0.05f) }, 0.15f);
		_sounds["shoot"] = Synth(new[] { (1400f, 300f, 0.14f) }, 0.2f, 0.15f);
		_sounds["enemyshoot"] = Synth(new[] { (700f, 150f, 0.18f) }, 0.16f, 0.3f);
		_sounds["empty"] = Synth(new[] { (120f, 110f, 0.08f) }, 0.2f);
		_sounds["candy"] = Synth(new[] { (880f, 880f, 0.05f), (1320f, 1320f, 0.07f) }, 0.15f);
		_sounds["ammo"] = Synth(new[] { (500f, 1000f, 0.1f), (1000f, 1000f, 0.06f) }, 0.18f);
		_sounds["key"] = Synth(new[] { (660f, 660f, 0.07f), (880f, 880f, 0.07f), (1320f, 1320f, 0.12f) }, 0.18f);
		_sounds["part"] = Synth(new[] { (523f, 523f, 0.1f), (659f, 659f, 0.1f), (784f, 784f, 0.1f), (1047f, 1047f, 0.25f) }, 0.2f);
		_sounds["boing"] = Synth(new[] { (180f, 420f, 0.1f), (420f, 200f, 0.1f) }, 0.2f);
		_sounds["stun"] = Synth(new[] { (900f, 300f, 0.25f) }, 0.18f, 0.05f);
		_sounds["zap"] = Synth(new[] { (1200f, 80f, 0.3f) }, 0.2f, 0.4f);
		_sounds["clank"] = Synth(new[] { (300f, 200f, 0.08f) }, 0.22f, 0.6f);
		_sounds["explode"] = Synth(new[] { (200f, 30f, 0.7f) }, 0.3f, 0.85f);
		_sounds["death"] = Synth(new[] { (880f, 660f, 0.15f), (660f, 440f, 0.15f), (440f, 220f, 0.15f), (220f, 60f, 0.5f) }, 0.22f);
		_sounds["door"] = Synth(new[] { (90f, 140f, 0.5f) }, 0.22f, 0.3f);
		_sounds["denied"] = Synth(new[] { (160f, 160f, 0.12f), (120f, 120f, 0.2f) }, 0.2f);
		_sounds["checkpoint"] = Synth(new[] { (784f, 784f, 0.08f), (988f, 988f, 0.08f), (1175f, 1175f, 0.16f) }, 0.16f);
		_sounds["life"] = Synth(new[] { (523f, 523f, 0.08f), (659f, 659f, 0.08f), (784f, 784f, 0.08f), (1047f, 1047f, 0.08f), (1319f, 1319f, 0.2f) }, 0.2f);
		_sounds["launch"] = Synth(new[] { (60f, 420f, 2.8f) }, 0.28f, 0.6f);
		_sounds["win"] = Synth(new[] { (523f, 523f, 0.15f), (659f, 659f, 0.15f), (784f, 784f, 0.15f), (1047f, 1047f, 0.3f), (784f, 784f, 0.15f), (1047f, 1047f, 0.5f) }, 0.2f);
		_sounds["start"] = Synth(new[] { (392f, 392f, 0.1f), (523f, 523f, 0.1f), (659f, 659f, 0.1f), (784f, 784f, 0.2f) }, 0.18f);
		_sounds["menu"] = Synth(new[] { (700f, 900f, 0.05f) }, 0.14f);
		_sounds["join"] = Synth(new[] { (440f, 440f, 0.08f), (660f, 660f, 0.12f) }, 0.16f);
	}

	public void Play(string sound, float volumeDb = 0f)
	{
		if (!_sounds.TryGetValue(sound, out var s))
			return;
		var p = _players[_next];
		_next = (_next + 1) % _players.Count;
		p.Stream = s;
		p.VolumeDb = volumeDb;
		p.PitchScale = (float)GD.RandRange(0.96, 1.04);
		p.Play();
	}

	/// <summary>Each segment is (startHz, endHz, seconds); noise mixes in white noise.</summary>
	static AudioStreamWav Synth((float from, float to, float secs)[] segments, float volume = 0.22f, float noise = 0f)
	{
		int total = 0;
		foreach (var seg in segments)
			total += (int)(seg.secs * Rate);
		var data = new byte[total * 2];
		double phase = 0;
		int idx = 0;
		float noiseVal = 0f;
		foreach (var seg in segments)
		{
			int n = (int)(seg.secs * Rate);
			for (int i = 0; i < n; i++)
			{
				float k = (float)i / n;
				float f = Mathf.Lerp(seg.from, seg.to, k);
				phase += f / Rate;
				float s = (phase % 1.0) < 0.5 ? 1f : -1f;
				if (noise > 0f)
				{
					if (i % 3 == 0)
						noiseVal = (float)GD.RandRange(-1.0, 1.0);
					s = Mathf.Lerp(s, noiseVal, noise);
				}
				float env = Mathf.Min(1f, (1f - k) * 8f) * Mathf.Min(1f, i / 40f) * (1f - k * 0.4f);
				short v = (short)(Mathf.Clamp(s * volume * env, -1f, 1f) * 32767f);
				data[idx * 2] = (byte)(v & 0xFF);
				data[idx * 2 + 1] = (byte)((v >> 8) & 0xFF);
				idx++;
			}
		}
		return new AudioStreamWav
		{
			Format = AudioStreamWav.FormatEnum.Format16Bits,
			MixRate = Rate,
			Stereo = false,
			Data = data,
		};
	}
}
