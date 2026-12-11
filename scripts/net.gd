extends Node
## LAN multiplayer: ENet host/join plus UDP broadcast discovery.
## With no session the default OfflineMultiplayerPeer is used, so solo play runs
## through the same host-authoritative code paths.

signal hosts_changed
signal connected
signal connection_failed
signal server_lost

const GAME_PORT := 47778
const DISCOVERY_PORT := 47777
const MAGIC := "POGOPATROL1"
const MAX_PLAYERS := 4

## ip -> {"port": int, "players": int, "name": String, "seen": float}
var hosts := {}
var listen_error := ""

var _beacon: PacketPeerUDP
var _beacon_t := 0.0
var _listener: PacketPeerUDP
var _clock := 0.0


func _ready() -> void:
	process_mode = Node.PROCESS_MODE_ALWAYS
	multiplayer.connected_to_server.connect(func(): connected.emit())
	multiplayer.connection_failed.connect(_on_connection_failed)
	multiplayer.server_disconnected.connect(_on_server_lost)


func is_online() -> bool:
	return not (multiplayer.multiplayer_peer is OfflineMultiplayerPeer)


func is_host() -> bool:
	return multiplayer.is_server()


func my_id() -> int:
	return multiplayer.get_unique_id()


func all_ids() -> Array:
	var ids := [my_id()]
	if is_online():
		for p in multiplayer.get_peers():
			if not ids.has(p):
				ids.append(p)
	ids.sort()
	return ids


func player_index(id: int) -> int:
	return maxi(all_ids().find(id), 0)


func host() -> Error:
	leave()
	var peer := ENetMultiplayerPeer.new()
	var err := peer.create_server(GAME_PORT, MAX_PLAYERS - 1)
	if err != OK:
		return err
	multiplayer.multiplayer_peer = peer
	_beacon = PacketPeerUDP.new()
	_beacon.set_broadcast_enabled(true)
	_beacon.bind(0)
	_beacon_t = 0.0
	return OK


func join(ip: String, port := GAME_PORT) -> Error:
	if is_online():
		multiplayer.multiplayer_peer.close()
	var peer := ENetMultiplayerPeer.new()
	var err := peer.create_client(ip, port)
	if err != OK:
		return err
	multiplayer.multiplayer_peer = peer
	return OK


func leave() -> void:
	if _beacon:
		_beacon.close()
		_beacon = null
	if is_online():
		multiplayer.multiplayer_peer.close()
	multiplayer.multiplayer_peer = OfflineMultiplayerPeer.new()


func start_listening() -> void:
	stop_listening()
	hosts.clear()
	listen_error = ""
	_listener = PacketPeerUDP.new()
	var err := _listener.bind(DISCOVERY_PORT)
	if err != OK:
		listen_error = "LAN search unavailable (port %d busy) - press L for localhost" % DISCOVERY_PORT
		_listener = null
	hosts_changed.emit()


func stop_listening() -> void:
	if _listener:
		_listener.close()
		_listener = null


func lan_addresses() -> Array:
	var out := []
	for a in IP.get_local_addresses():
		if a.count(".") == 3 and not a.begins_with("127.") and not a.begins_with("169.254."):
			out.append(a)
	return out


func _process(delta: float) -> void:
	_clock += delta
	if _beacon and is_online():
		_beacon_t -= delta
		if _beacon_t <= 0.0:
			_beacon_t = 1.0
			_send_beacon()
	if _listener:
		var dirty := false
		while _listener.get_available_packet_count() > 0:
			var pkt := _listener.get_packet().get_string_from_utf8()
			var ip := _listener.get_packet_ip()
			var parts := pkt.split("|")
			if parts.size() >= 4 and parts[0] == MAGIC:
				hosts[ip] = {"port": int(parts[1]), "players": int(parts[2]), "name": parts[3], "seen": _clock}
				dirty = true
		for ip in hosts.keys():
			if _clock - hosts[ip]["seen"] > 3.5:
				hosts.erase(ip)
				dirty = true
		if dirty:
			hosts_changed.emit()


func _send_beacon() -> void:
	var host_name := OS.get_environment("COMPUTERNAME")
	if host_name == "":
		host_name = "Pogo Host"
	var msg := ("%s|%d|%d|%s" % [MAGIC, GAME_PORT, all_ids().size(), host_name]).to_utf8_buffer()
	var targets := ["255.255.255.255", "127.0.0.1"]
	for a in lan_addresses():
		var bc: String = a.rsplit(".", true, 1)[0] + ".255"
		if not targets.has(bc):
			targets.append(bc)
	for t in targets:
		_beacon.set_dest_address(t, DISCOVERY_PORT)
		_beacon.put_packet(msg)


func _on_connection_failed() -> void:
	leave()
	connection_failed.emit()


func _on_server_lost() -> void:
	leave()
	server_lost.emit()
