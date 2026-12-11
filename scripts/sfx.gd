extends Node
## Synthesized square-wave sound effects, so the game ships without audio files.

const RATE := 22050

var _sounds := {}
var _players: Array[AudioStreamPlayer] = []
var _next := 0


func _ready() -> void:
	process_mode = Node.PROCESS_MODE_ALWAYS
	for i in 14:
		var p := AudioStreamPlayer.new()
		add_child(p)
		_players.append(p)
	_sounds["jump"] = _synth([[320.0, 720.0, 0.12]])
	_sounds["pogo"] = _synth([[220.0, 520.0, 0.08]], 0.15)
	_sounds["superpogo"] = _synth([[200.0, 950.0, 0.22]])
	_sounds["toggle"] = _synth([[600.0, 600.0, 0.04], [900.0, 900.0, 0.05]], 0.15)
	_sounds["shoot"] = _synth([[1400.0, 300.0, 0.14]], 0.2, 0.15)
	_sounds["enemyshoot"] = _synth([[700.0, 150.0, 0.18]], 0.16, 0.3)
	_sounds["empty"] = _synth([[120.0, 110.0, 0.08]], 0.2)
	_sounds["candy"] = _synth([[880.0, 880.0, 0.05], [1320.0, 1320.0, 0.07]], 0.15)
	_sounds["ammo"] = _synth([[500.0, 1000.0, 0.1], [1000.0, 1000.0, 0.06]], 0.18)
	_sounds["key"] = _synth([[660.0, 660.0, 0.07], [880.0, 880.0, 0.07], [1320.0, 1320.0, 0.12]], 0.18)
	_sounds["part"] = _synth([[523.0, 523.0, 0.1], [659.0, 659.0, 0.1], [784.0, 784.0, 0.1], [1047.0, 1047.0, 0.25]], 0.2)
	_sounds["boing"] = _synth([[180.0, 420.0, 0.1], [420.0, 200.0, 0.1]], 0.2)
	_sounds["stun"] = _synth([[900.0, 300.0, 0.25]], 0.18, 0.05)
	_sounds["zap"] = _synth([[1200.0, 80.0, 0.3]], 0.2, 0.4)
	_sounds["clank"] = _synth([[300.0, 200.0, 0.08]], 0.22, 0.6)
	_sounds["explode"] = _synth([[200.0, 30.0, 0.7]], 0.3, 0.85)
	_sounds["death"] = _synth([[880.0, 660.0, 0.15], [660.0, 440.0, 0.15], [440.0, 220.0, 0.15], [220.0, 60.0, 0.5]], 0.22)
	_sounds["door"] = _synth([[90.0, 140.0, 0.5]], 0.22, 0.3)
	_sounds["denied"] = _synth([[160.0, 160.0, 0.12], [120.0, 120.0, 0.2]], 0.2)
	_sounds["checkpoint"] = _synth([[784.0, 784.0, 0.08], [988.0, 988.0, 0.08], [1175.0, 1175.0, 0.16]], 0.16)
	_sounds["life"] = _synth([[523.0, 523.0, 0.08], [659.0, 659.0, 0.08], [784.0, 784.0, 0.08], [1047.0, 1047.0, 0.08], [1319.0, 1319.0, 0.2]], 0.2)
	_sounds["launch"] = _synth([[60.0, 420.0, 2.8]], 0.28, 0.6)
	_sounds["win"] = _synth([[523.0, 523.0, 0.15], [659.0, 659.0, 0.15], [784.0, 784.0, 0.15], [1047.0, 1047.0, 0.3], [784.0, 784.0, 0.15], [1047.0, 1047.0, 0.5]], 0.2)
	_sounds["start"] = _synth([[392.0, 392.0, 0.1], [523.0, 523.0, 0.1], [659.0, 659.0, 0.1], [784.0, 784.0, 0.2]], 0.18)
	_sounds["menu"] = _synth([[700.0, 900.0, 0.05]], 0.14)
	_sounds["join"] = _synth([[440.0, 440.0, 0.08], [660.0, 660.0, 0.12]], 0.16)


func play(sound: String, volume_db := 0.0) -> void:
	var s = _sounds.get(sound)
	if s == null:
		return
	var p := _players[_next]
	_next = (_next + 1) % _players.size()
	p.stream = s
	p.volume_db = volume_db
	p.pitch_scale = randf_range(0.96, 1.04)
	p.play()


## Each segment is [start_hz, end_hz, seconds]; noise mixes in white noise.
func _synth(segments: Array, volume := 0.22, noise := 0.0) -> AudioStreamWAV:
	var total := 0
	for seg in segments:
		total += int(seg[2] * RATE)
	var data := PackedByteArray()
	data.resize(total * 2)
	var phase := 0.0
	var idx := 0
	var noise_val := 0.0
	for seg in segments:
		var n := int(seg[2] * RATE)
		for i in n:
			var k := float(i) / n
			var f: float = lerpf(seg[0], seg[1], k)
			phase += f / RATE
			var s := 1.0 if fmod(phase, 1.0) < 0.5 else -1.0
			if noise > 0.0:
				if i % 3 == 0:
					noise_val = randf_range(-1.0, 1.0)
				s = lerpf(s, noise_val, noise)
			var env := minf(1.0, (1.0 - k) * 8.0) * minf(1.0, i / 40.0) * (1.0 - k * 0.4)
			data.encode_s16(idx * 2, int(clampf(s * volume * env, -1.0, 1.0) * 32767.0))
			idx += 1
	var w := AudioStreamWAV.new()
	w.format = AudioStreamWAV.FORMAT_16_BITS
	w.mix_rate = RATE
	w.stereo = false
	w.data = data
	return w
