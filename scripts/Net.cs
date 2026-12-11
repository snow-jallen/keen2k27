using System.Collections.Generic;
using System.Linq;
using Godot;

namespace PogoPatrol;

/// <summary>
/// LAN multiplayer (autoload): ENet host/join plus UDP broadcast discovery.
/// With no session the default OfflineMultiplayerPeer is used, so solo play runs
/// through the same host-authoritative code paths.
/// </summary>
public partial class Net : Node
{
	public static Net I { get; private set; }

	[Signal] public delegate void HostsChangedEventHandler();
	[Signal] public delegate void ConnectedEventHandler();
	[Signal] public delegate void ConnectionFailedEventHandler();
	[Signal] public delegate void ServerLostEventHandler();

	public const int GamePort = 47778;
	public const int DiscoveryPort = 47777;
	public const string Magic = "POGOPATROL1";
	public const int MaxPlayers = 4;

	public record LanHost(int Port, int Players, string Name, double Seen);

	public readonly Dictionary<string, LanHost> Hosts = new();
	public string ListenError = "";

	PacketPeerUdp _beacon;
	double _beaconT;
	PacketPeerUdp _listener;
	double _clock;

	public override void _EnterTree() => I = this;

	public override void _Ready()
	{
		ProcessMode = ProcessModeEnum.Always;
		Multiplayer.ConnectedToServer += () => EmitSignal(SignalName.Connected);
		Multiplayer.ConnectionFailed += () =>
		{
			Leave();
			EmitSignal(SignalName.ConnectionFailed);
		};
		Multiplayer.ServerDisconnected += () =>
		{
			Leave();
			EmitSignal(SignalName.ServerLost);
		};
	}

	public bool IsOnline() => Multiplayer.MultiplayerPeer is not OfflineMultiplayerPeer;

	public bool IsHost() => Multiplayer.IsServer();

	public long MyId() => Multiplayer.GetUniqueId();

	public List<long> AllIds()
	{
		var ids = new List<long> { MyId() };
		if (IsOnline())
		{
			foreach (var p in Multiplayer.GetPeers())
				if (!ids.Contains(p))
					ids.Add(p);
		}
		ids.Sort();
		return ids;
	}

	public int PlayerIndex(long id) => Mathf.Max(AllIds().IndexOf(id), 0);

	public Error Host()
	{
		Leave();
		var peer = new ENetMultiplayerPeer();
		var err = peer.CreateServer(GamePort, MaxPlayers - 1);
		if (err != Error.Ok)
			return err;
		Multiplayer.MultiplayerPeer = peer;
		_beacon = new PacketPeerUdp();
		_beacon.SetBroadcastEnabled(true);
		_beacon.Bind(0);
		_beaconT = 0;
		return Error.Ok;
	}

	public Error Join(string ip, int port = GamePort)
	{
		if (IsOnline())
			Multiplayer.MultiplayerPeer.Close();
		var peer = new ENetMultiplayerPeer();
		var err = peer.CreateClient(ip, port);
		if (err != Error.Ok)
			return err;
		Multiplayer.MultiplayerPeer = peer;
		return Error.Ok;
	}

	public void Leave()
	{
		if (_beacon != null)
		{
			_beacon.Close();
			_beacon = null;
		}
		if (IsOnline())
			Multiplayer.MultiplayerPeer.Close();
		Multiplayer.MultiplayerPeer = new OfflineMultiplayerPeer();
	}

	public void StartListening()
	{
		StopListening();
		Hosts.Clear();
		ListenError = "";
		_listener = new PacketPeerUdp();
		if (_listener.Bind(DiscoveryPort) != Error.Ok)
		{
			ListenError = $"LAN search unavailable (port {DiscoveryPort} busy) - press L for localhost";
			_listener = null;
		}
		EmitSignal(SignalName.HostsChanged);
	}

	public void StopListening()
	{
		_listener?.Close();
		_listener = null;
	}

	public List<string> LanAddresses() =>
		IP.GetLocalAddresses()
			.Where(a => a.Count(ch => ch == '.') == 3 && !a.StartsWith("127.") && !a.StartsWith("169.254."))
			.ToList();

	public override void _Process(double delta)
	{
		_clock += delta;
		if (_beacon != null && IsOnline())
		{
			_beaconT -= delta;
			if (_beaconT <= 0)
			{
				_beaconT = 1.0;
				SendBeacon();
			}
		}
		if (_listener == null)
			return;
		bool dirty = false;
		while (_listener.GetAvailablePacketCount() > 0)
		{
			var pkt = _listener.GetPacket().GetStringFromUtf8();
			var ip = _listener.GetPacketIP();
			var parts = pkt.Split('|');
			if (parts.Length >= 4 && parts[0] == Magic)
			{
				Hosts[ip] = new LanHost(parts[1].ToInt(), parts[2].ToInt(), parts[3], _clock);
				dirty = true;
			}
		}
		foreach (var ip in Hosts.Keys.ToList())
		{
			if (_clock - Hosts[ip].Seen > 3.5)
			{
				Hosts.Remove(ip);
				dirty = true;
			}
		}
		if (dirty)
			EmitSignal(SignalName.HostsChanged);
	}

	void SendBeacon()
	{
		var hostName = OS.GetEnvironment("COMPUTERNAME");
		if (hostName == "")
			hostName = "Pogo Host";
		var msg = $"{Magic}|{GamePort}|{AllIds().Count}|{hostName}".ToUtf8Buffer();
		var targets = new List<string> { "255.255.255.255", "127.0.0.1" };
		foreach (var a in LanAddresses())
		{
			var bc = a[..a.LastIndexOf('.')] + ".255";
			if (!targets.Contains(bc))
				targets.Add(bc);
		}
		foreach (var t in targets)
		{
			_beacon.SetDestAddress(t, DiscoveryPort);
			_beacon.PutPacket(msg);
		}
	}
}
