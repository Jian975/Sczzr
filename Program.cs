// Xuejian Sundvall (sprint 1), Athena Ching + Xuejian Sundvall (sprint 2), Lydia Barriga + Xuejian Sundvall (sprint 3)
// CSCI 251 - Secure Distributed Messenger
//
// Program.cs - Entry point. Sets up the server/client, wires up events,
// and runs the main input loop.
//
// Threading overview:
//   - Main thread: reads console input, parses commands, sends messages
//   - Server accept task: runs in background, accepts incoming connections
//   - Receive tasks: one per connection, reads incoming messages
//
// See HINTS.md for how events, threading, and TCP work together.

using SecureMessenger.Core;
using SecureMessenger.Network;
using SecureMessenger.UI;
using System.Collections.Concurrent;
using System.Net;
using SecureMessenger.Security;
namespace SecureMessenger;

internal class Program
{
	private static Server _server = null!;
	private static ConsoleUI _consoleUI = null!;
	private static PeerDiscovery _peerDiscovery = null!;
	private static HeartbeatMonitor _heartbeatMonitor = null!;
	private static ReconnectionPolicy _reconnectionPolicy = null!;
	private static readonly ConcurrentDictionary<string, Client> OutboundClients = new();
	private static readonly ConcurrentDictionary<Client, string> PeerIdByClient = new();
	private static readonly ConcurrentDictionary<string, string> InboundEndpointsByPeerId = new();
	private static readonly ConcurrentDictionary<string, string> PeerIdByInboundEndpoint = new();
	private static readonly ConcurrentDictionary<string, Peer> InboundPeersByEndpoint = new();
	private static readonly ConcurrentDictionary<Guid, byte> SeenMessages = new();
	private static readonly ConcurrentDictionary<string, ConcurrentDictionary<string, byte>> Rooms = new();//chatrooms this peer knows
	private static MessageHistory _messageHistory = null!;
	private static CancellationTokenSource? _heartbeatLoopCancellation;
	private static string _username = "User";
	private const string keyFile = "message_history.key";//stores AES key for encrypted chat history
	private static volatile bool _isShuttingDown;
	private static readonly ConcurrentDictionary<string, byte> ReconnectingPeers = new();


    /// <summary>
    ///     Main method. Handles startup, commands, and shutdown.
    /// </summary>
	private static async Task Main(string[] args)
	{
		Console.WriteLine("Secure Distributed Messenger");
		Console.WriteLine("============================");

		_server = new Server();
		_consoleUI = new ConsoleUI();
		_peerDiscovery = new PeerDiscovery();
		_heartbeatMonitor = new HeartbeatMonitor();
		_reconnectionPolicy = new ReconnectionPolicy();
		_messageHistory = new MessageHistory(LoadOrCreateHistoryKey());

        //a peer connected to use
        //we will store the endpoint of this peer (we can't store a client instance of it)
		_server.OnClientConnected += endpoint =>
		{
			var peer = new Peer(new PeerInfo(), _peerDiscovery, _heartbeatMonitor)
			{
				ConnectionEndpoint = endpoint
			};
			peer.InitializeSecurity(_peerDiscovery.LocalPeerId);//keygen
			InboundPeersByEndpoint[endpoint] = peer;
            //share our public key and the peers we know
			_server.SendTo(endpoint, peer.BuildPublicKeyMessage());
			_server.SendTo(endpoint, _peerDiscovery.BuildPeerListMessage());
		};
        //a peer who initiated connection to use is disconnected
		_server.OnClientDisconnected += endpoint => HandleInboundDisconnect(endpoint);
		_server.OnMessageReceived += HandleInboundMessage;

		_peerDiscovery.OnPeerDiscovered += peer => _ = ConnectToPeerAsync(peer);
		_peerDiscovery.OnPeerLost += HandlePeerLost;
		_heartbeatMonitor.OnConnectionFailed += async (peerId) => await HandleConnectionFailed(peerId);
		_heartbeatMonitor.Start();
		StartHeartbeatLoop();

		Console.WriteLine("Type /help for available commands");
		Console.WriteLine();

		// Main input loop
		var running = true;
		while (running)
		{
			// TODO: Replace this with your full implementation.
			// Read input, parse it with ConsoleUI.ParseCommand(), then
			// handle the result:
			//   Listen  -> _server.Start(port)
			//   Connect -> await _client.ConnectAsync(host, port)
			//   Peers   -> show connection status
			//   Quit    -> set running = false
			//   Not a command -> send it as a chat message

			var input = Console.ReadLine();
			if (string.IsNullOrEmpty(input))
			{
				continue;
			}

			var inputCmd = _consoleUI.ParseCommand(input);
			if (!inputCmd.IsCommand)
			{
				try
				{
					SendBroadcast(new Message
					{
						Content = inputCmd.Message ?? input,
						Sender = _username,
						Type = MessageType.Text,
						Timestamp = DateTime.Now
					});
				}
				catch (Exception ex)
				{
					_consoleUI.DisplaySystem($"Error sending message: {ex.Message}");
				}
				
				continue;
			}

			switch (inputCmd.CommandType)
			{
				case CommandType.Listen:
					if (_server.IsListening)
					{
						_consoleUI.DisplaySystem("Already listening.");
						break;
					}

					if (!int.TryParse(inputCmd.Args![0], out var listenPort))
					{
						_consoleUI.DisplaySystem("Port must be a number.");
						break;
					}

					_peerDiscovery.Initialize(listenPort);
					_server.Start(listenPort);
					break;
				case CommandType.Connect:
					if (!_server.IsListening)
					{
						_consoleUI.DisplaySystem("Start listening before connecting so peers can reach you.");
						break;
					}

					if (!int.TryParse(inputCmd.Args![1], out var remotePort))
					{
						_consoleUI.DisplaySystem("Port must be a number.");
						break;
					}

					await ConnectToPeerAsync(new PeerInfo
					{
						Address = inputCmd.Args[0],
						Port = remotePort
					}, isBootstrap: true);
					break;
				case CommandType.Peers:
					ShowPeers();
					break;
				case CommandType.Username:
					_username = inputCmd.Args![0].Trim();
					_consoleUI.DisplaySystem($"Username set to {_username}.");
					break;
				case CommandType.MessageRoom:
					SendRoomMessage(inputCmd.Args![0], inputCmd.Args[1]);
					break;
				case CommandType.MessagePeer:
					var message = new Message
					{
						Sender = _username,
						Content = inputCmd.Args[1],
						OriginPeerId = _peerDiscovery.LocalPeerId,
						Type = MessageType.Text,
						Timestamp = DateTime.Now
					};
					SendToPeer(inputCmd.Args![0], message);
					break;
				case CommandType.Create:
					SendRoomInstruction("create", inputCmd.Args![0]);
					break;
				case CommandType.Join:
					SendRoomInstruction("join", inputCmd.Args![0]);
					break;
				case CommandType.Leave:
					SendRoomInstruction("leave", inputCmd.Args![0]);
					break;
				case CommandType.Rooms:
					ListRooms();
					break;
				case CommandType.RoomMembers:
					ListRoomMembers(inputCmd.Args![0]);
					break;
				case CommandType.History:
					_messageHistory.ShowHistory();
					break;
				case CommandType.Help:
					_consoleUI.ShowHelp();
					break;
				case CommandType.Quit:
					running = false;
					break;
				default:
					_consoleUI.DisplaySystem("Unknown command. Type /help for available commands.");
					break;
			}
		}

		_isShuttingDown = true;
		_heartbeatLoopCancellation?.Cancel();
		_heartbeatMonitor.Stop();
		foreach (var client in OutboundClients.Values.Distinct())
		{
			client.Disconnect();
		}

		if (_server.IsListening)
		{
			_server.Stop();
		}

		_consoleUI.DisplaySystem("Goodbye!");
	}

	private static async Task ConnectToPeerAsync(PeerInfo peerInfo, bool isBootstrap = false)
	{
		if (!_server.IsListening || peerInfo.Port is <= 0 or > 65535 || string.IsNullOrWhiteSpace(peerInfo.Address))
		{
			return;
		}

		if (!isBootstrap && peerInfo.Id == _peerDiscovery.LocalPeerId)
		{
			return;
		}

		if (!isBootstrap)
		{
            //Avoid duplicate outbound connections using peerID
			if (InboundEndpointsByPeerId.ContainsKey(peerInfo.Id) &&
			    string.CompareOrdinal(_peerDiscovery.LocalPeerId, peerInfo.Id) > 0)
			{
				return;
			}

            //We already have outbound connection for this peer
			if (OutboundClients.TryGetValue(peerInfo.Id, out var existing) && existing.IsConnected)
			{
				return;
			}
		}

        //Create a new client representing this peer. We are making a client
        //Since we are reaching out to them
		var client = new Client { _username = _peerDiscovery.LocalPeerId };
		if (!string.IsNullOrEmpty(peerInfo.Id) && !OutboundClients.TryAdd(peerInfo.Id, client))
		{
			return;
		}
		// if (!isBootstrap && !OutboundClients.TryAdd(peerInfo.Id, client))
		// {
		// 	return;
		// }

		client.OnDisconnected += endpoint => HandleOutboundDisconnect(client, endpoint);
		client.OnMessageReceived += message => HandleOutboundMessage(client, message);

		var connected = await client.ConnectAsync(peerInfo.Address, peerInfo.Port);
		if (!connected)
		{
			if (!string.IsNullOrEmpty(peerInfo.Id))
			{
				OutboundClients.TryRemove(new KeyValuePair<string, Client>(peerInfo.Id, client));
			}
			client.Disconnect();
			return;
		}

        //Send the new peer the peers we know about
		client.Send(_peerDiscovery.BuildPeerListMessage());
	}

	private static void HandleOutboundMessage(Client client, Message message)
	{
        //If this is a peer list, add it to our list of known peers
		if (message.Type == MessageType.PeerList)
		{
			var peerId = message.Sender;
			if (string.IsNullOrWhiteSpace(peerId) || peerId == _peerDiscovery.LocalPeerId)
			{
				return;
			}

			var endpoint = client.getAddress();
			if (IPEndPoint.TryParse(endpoint, out var remoteEndpoint) && remoteEndpoint != null)
			{
				PeerIdByClient[client] = peerId;
				OutboundClients.TryAdd(peerId, client);
				_heartbeatMonitor.StartMonitoring(peerId);
				ResolveDuplicateConnection(peerId, client, null);
				_peerDiscovery.ProcessPeerListMessage(message, remoteEndpoint.Address);
				_ = Task.Run(() => SendRoomStateToPeer(peerId));
			}
			return;
		}

		if (PeerIdByClient.TryGetValue(client, out var sourcePeerId))
		{
            //Record heartbeat from this peer
			if (message.Type == MessageType.Heartbeat)
			{
				_heartbeatMonitor.RecordHeartbeat(sourcePeerId);
				return;
			}

			HandlePeerMessage(message);
		}
	}

	private static void HandleInboundMessage(string endpoint, Message message)
	{
        //Keep track of peer's public key and send session key to that peer
		if (message.Type == MessageType.KeyExchange && InboundPeersByEndpoint.TryGetValue(endpoint, out var peer))
		{
			peer.Id = message.Sender;
			peer.SetPeerPublicKey(message.PublicKey!);
			if (string.CompareOrdinal(_peerDiscovery.LocalPeerId, message.Sender) < 0)
			{
				_server.SendTo(endpoint, peer.CreateSessionKeyMessage());
			}
			return;
		}

        //Receive the session key
		if (message.Type == MessageType.SessionKey && InboundPeersByEndpoint.TryGetValue(endpoint, out peer))
		{
			peer.ReceiveSessionKey(message.EncryptedContent!);
			return;
		}

        //Receive a list of peers, add this to our list of known peers
		if (message.Type == MessageType.PeerList)
		{
			if (!IPEndPoint.TryParse(endpoint, out var remoteEndpoint) || remoteEndpoint == null ||
			    string.IsNullOrWhiteSpace(message.Sender) || message.Sender == _peerDiscovery.LocalPeerId)
			{
				return;
			}

			PeerIdByInboundEndpoint[endpoint] = message.Sender;
			InboundEndpointsByPeerId[message.Sender] = endpoint;
			_peerDiscovery.ProcessPeerListMessage(message, remoteEndpoint.Address);

			var discoveredPeer = _peerDiscovery.GetKnownPeers().FirstOrDefault(p => p.Id == message.Sender);
			int actualListenPort = discoveredPeer?.Port > 0 ? discoveredPeer.Port : remoteEndpoint.Port;

			
			if (InboundPeersByEndpoint.TryGetValue(endpoint, out peer))
			{
				peer.Id = message.Sender;
				peer.Address = remoteEndpoint.Address;
				//peer.Port = remoteEndpoint.Port;
				peer.Port = actualListenPort;
				//_consoleUI.DisplaySystem($"{remoteEndpoint.Port}:{actualListenPort}");
			}
			_heartbeatMonitor.StartMonitoring(message.Sender);
			ResolveDuplicateConnection(message.Sender, null, endpoint);
			///_peerDiscovery.ProcessPeerListMessage(message, remoteEndpoint.Address);
			_ = Task.Run(() => SendRoomStateToPeer(message.Sender));
			return;
		}

        //Received a heartbeat from a peer
		if (message.Type == MessageType.Heartbeat)
		{
			if (PeerIdByInboundEndpoint.TryGetValue(endpoint, out var peerId))
			{
				_heartbeatMonitor.RecordHeartbeat(peerId);
			}
			return;
		}

        //If this is a normal text message from a known peer, decrypt it and handle it
		if (message.Type == MessageType.Text && PeerIdByInboundEndpoint.TryGetValue(endpoint, out var _) &&
		    InboundPeersByEndpoint.TryGetValue(endpoint, out peer))
		{
			var decryptedMessage = peer.DecryptMessage(message);
			if (decryptedMessage != null)
			{
				HandlePeerMessage(decryptedMessage);
			}
		}
	}

    // If two clients discover each other at the same time, use peer ID to decide who
    // initiates the connection
	private static void ResolveDuplicateConnection(string peerId, Client? client, string? inboundEndpoint)
	{
		if (client == null)
		{
			OutboundClients.TryGetValue(peerId, out client);
		}

		if (inboundEndpoint == null)
		{
			InboundEndpointsByPeerId.TryGetValue(peerId, out inboundEndpoint);
		}

		if (client == null || !client.IsConnected || inboundEndpoint == null)
		{
			return;
		}
		var preferOutbound = string.CompareOrdinal(_peerDiscovery.LocalPeerId, peerId) < 0;
		if (preferOutbound && inboundEndpoint != null)
		{
			InboundEndpointsByPeerId.TryRemove(peerId, out _);
			PeerIdByInboundEndpoint.TryRemove(inboundEndpoint, out _);
			InboundPeersByEndpoint.TryRemove(inboundEndpoint, out _);
			_server.Disconnect(inboundEndpoint);
		}
		else if (!preferOutbound && client != null)
		{
			OutboundClients.TryRemove(peerId, out _);
			PeerIdByClient.TryRemove(client, out _);
			client.Disconnect();
		}
	}

	private static void HandlePeerMessage(Message message)
	{
        //If this is a room instruction like /create /join or /leave, apply it appropriately
		if (message.Type == MessageType.Instruction)
		{
			ApplyRoomInstruction(message.Sender, message);
			return;
		}

		if (message.Type != MessageType.Text)
		{
			return;
		}

		if (!string.IsNullOrWhiteSpace(message.TargetPeerId))
		{
            //If the message is meant for us, display it
			if (message.TargetPeerId == _peerDiscovery.LocalPeerId)
			{
				_messageHistory.SaveMessage(message);
				_consoleUI.DisplayMessage(message);
			}
			else
			{
				return;
			}
			return;
		}

		if (!string.IsNullOrEmpty(message.RoomName))
		{
            //If this message is meant for a room that we are in, display it
			if (message.OriginPeerId != null && Rooms.TryGetValue(message.RoomName, out var members) &&
			    members.ContainsKey(_peerDiscovery.LocalPeerId) && members.ContainsKey(message.OriginPeerId))
			{
				_messageHistory.SaveMessage(message);
				_consoleUI.DisplayMessage(message);
			}
		}
		else
		{
            //This is just a normal text message, display it
			_messageHistory.SaveMessage(message);
			_consoleUI.DisplayMessage(message);
		}

	}

    //Broadcast message to all peers
	private static void SendBroadcast(Message message)
	{
		message.Sender = _username;
		_messageHistory.SaveMessage(message);
		SendToAllPeers(message);
	}

    //Send text to specific peer
	private static void SendDirect(string peerId, string text)
	{
		var message = new Message
		{
			Sender = _username,
			Content = text,
			Type = MessageType.Text,
			TargetPeerId = peerId,
			Timestamp = DateTime.Now
		};
		_messageHistory.SaveMessage(message);
		SendToPeer(peerId, message);
	}

    //Loads the AES key for chat history in keyFile if it exists
    //Otherwise create a new random AES key and store it in that file
	private static byte[] LoadOrCreateHistoryKey()
	{
		if (File.Exists(keyFile))
		{
			return File.ReadAllBytes(keyFile);
		}

		var key = AesEncryption.GenerateKey();
		File.WriteAllBytes(keyFile, key);

		return key;
	}

    //Update room status locally and send the update to all peers
	private static void SendRoomInstruction(string action, string roomName)
	{
		if (action != "create" && !Rooms.ContainsKey(roomName))
		{
			_consoleUI.DisplaySystem($"Room '{roomName}' does not exist.");
			return;
		}
		if (action == "leave" && (!Rooms.TryGetValue(roomName, out var members) || !members.ContainsKey(_peerDiscovery.LocalPeerId)))
		{
			_consoleUI.DisplaySystem($"You are not in room '{roomName}'.");
			return;
		}

		var message = new Message
		{
			Sender = _peerDiscovery.LocalPeerId,
			Content = action,
			RoomName = roomName,
			Type = MessageType.Instruction,
			Timestamp = DateTime.Now
		};
		ApplyRoomInstruction(_peerDiscovery.LocalPeerId, message);
		SendToAllPeers(message);
	}

    //Handles applying the room updates received
	private static void ApplyRoomInstruction(string peerId, Message message)
	{
		if (string.IsNullOrWhiteSpace(message.RoomName))
		{
			return;
		}

		switch (message.Content)
		{
			case "create":
				var createdRoom = Rooms.GetOrAdd(message.RoomName, _ => new ConcurrentDictionary<string, byte>());
				createdRoom.TryAdd(peerId, 0);
				break;
			case "join":
				if (Rooms.TryGetValue(message.RoomName, out var roomMembers))
				{
					roomMembers.TryAdd(peerId, 0);
				}
				break;
			case "leave":
				if (Rooms.TryGetValue(message.RoomName, out roomMembers))
				{
					roomMembers.TryRemove(peerId, out _);
				}
				break;
		}
	}

    //Send a message to a room
	private static void SendRoomMessage(string roomName, string text)
	{
		if (!Rooms.TryGetValue(roomName, out var members))
		{
			if (OutboundClients.ContainsKey(roomName) || InboundEndpointsByPeerId.ContainsKey(roomName))
			{
				SendDirect(roomName, text);
				return;
			}

			_consoleUI.DisplaySystem($"Room '{roomName}' does not exist.");
			return;
		}

		if (!members.ContainsKey(_peerDiscovery.LocalPeerId))
		{
			_consoleUI.DisplaySystem($"Join room '{roomName}' before sending a room message.");
			return;
		}

		var message = new Message
		{
			Sender = _username,
			Content = text,
			RoomName = roomName,
			OriginPeerId = _peerDiscovery.LocalPeerId,
			Type = MessageType.Text,
			Timestamp = DateTime.Now
		};
		SendBroadcast(message);
	}

	private static void ListRooms()
	{
		var rooms = Rooms.Keys.OrderBy(roomName => roomName).ToList();
		Console.WriteLine(rooms.Count == 0 ? "No rooms." : string.Join(", ", rooms));
	}

	private static void ListRoomMembers(string roomName)
	{
		if (!Rooms.TryGetValue(roomName, out var members))
		{
			_consoleUI.DisplaySystem($"Room '{roomName}' does not exist.");
			return;
		}

		Console.WriteLine($"{roomName}: {string.Join(", ", members.Keys.OrderBy(peerId => peerId))}");
	}

    //For propaganding room information
    //Tells each peer we know to create this room and add the right people to it
	private static void SendRoomStateToPeer(string peerId)
	{
		foreach (var room in Rooms)
		{
			SendToPeer(peerId, new Message
			{
				Sender = _peerDiscovery.LocalPeerId,
				Content = "create",
				RoomName = room.Key,
				Type = MessageType.Instruction,
				Timestamp = DateTime.Now
			});

			foreach (var memberId in room.Value.Keys)
			{
				SendToPeer(peerId, new Message
				{
					Sender = memberId,
					Content = "join",
					RoomName = room.Key,
					Type = MessageType.Instruction,
					Timestamp = DateTime.Now
				});
			}
		}
	}

	private static void SendToAllPeers(Message message)
	{
		var peerIds = OutboundClients.Keys.Concat(InboundEndpointsByPeerId.Keys).Distinct().ToList();
		foreach (var peerId in peerIds)
		{
			SendToPeer(peerId, message);
		}
	}

    //Send a message to a single peer
	private static void SendToPeer(string peerId, Message message)
	{
		if (OutboundClients.TryGetValue(peerId, out var client) && client.IsConnected)
		{
			if (message.Type == MessageType.Text)
			{
				client.SendTo(peerId, message);
			}
			else
			{
				client.Send(message);
			}
			return;
		}

		if (InboundEndpointsByPeerId.TryGetValue(peerId, out var endpoint) &&
			InboundPeersByEndpoint.TryGetValue(endpoint, out var peer))
		{
			var payload = message.Type == MessageType.Text ? peer.EncryptMessage(message) : message;
			_server.SendTo(endpoint, payload);
			return;
		}

		_consoleUI.DisplaySystem($"Peer {peerId} is not connected.");
	}

    // For peers that connected to us
    // Removes the disconnected peer from our records
    // tell heartbeat monitor to stop monitoring them as well
	private static void HandleInboundDisconnect(string endpoint)
	{
		InboundPeersByEndpoint.TryRemove(endpoint, out _);
		if (!PeerIdByInboundEndpoint.TryRemove(endpoint, out var peerId))
		{
			return;
		}

		InboundEndpointsByPeerId.TryRemove(peerId, out _);
		_heartbeatMonitor.StopMonitoring(peerId);
		_consoleUI.DisplaySystem($"Peer {peerId} disconnected.");
		if (!_isShuttingDown)
		{
			_ = HandleConnectionFailed(peerId);
		}
	}

    // For peers that we connected to
    // Removes it from our records
	private static void HandleOutboundDisconnect(Client client, string endpoint)
	{
		if (!PeerIdByClient.TryRemove(client, out var peerId))
		{
			return;
		}

		OutboundClients.TryRemove(new KeyValuePair<string, Client>(peerId, client));
		_heartbeatMonitor.StopMonitoring(peerId);
		_consoleUI.DisplaySystem($"Peer {peerId} disconnected.");
		if (!_isShuttingDown)
		{
			_ = HandleConnectionFailed(peerId);
		}
	}

    // For either inbound or outbound peers
    // Disconnect from the lost peer gracefully by calling Disconnect and removing them
    // from our records
	private static void HandlePeerLost(PeerInfo peerInfo)
	{
		if (OutboundClients.TryRemove(peerInfo.Id, out var client))
		{
			PeerIdByClient.TryRemove(client, out _);
			client.Disconnect();
		}

		if (InboundEndpointsByPeerId.TryRemove(peerInfo.Id, out var endpoint))
		{
			PeerIdByInboundEndpoint.TryRemove(endpoint, out _);
			_server.Disconnect(endpoint);
		}
	}

	private static async Task HandleConnectionFailed(string peerId)
	{
		if (_isShuttingDown || !ReconnectingPeers.TryAdd(peerId, 0))
		{
			return;
		}

		try
		{
			_consoleUI.DisplaySystem($"Peer {peerId} missed heartbeats.");
			var peerInfo = _peerDiscovery.GetKnownPeers().FirstOrDefault(p => p.Id == peerId);
			HandlePeerLost(peerInfo ?? new PeerInfo { Id = peerId });

			if (peerInfo == null ||
			    string.IsNullOrWhiteSpace(peerInfo.Address) ||
			    peerInfo.Port is <= 0 or > 65535)
			{
				_peerDiscovery.RemovePeer(peerId);
				return;
			}

			bool reconnected = await _reconnectionPolicy.TryReconnect(peerId, async () =>
			{
				await ConnectToPeerAsync(peerInfo, isBootstrap: true);
				await Task.Delay(150);
				return (OutboundClients.TryGetValue(peerId, out var c) && c.IsConnected) ||
				       InboundEndpointsByPeerId.ContainsKey(peerId);
			});

			if (!reconnected)
			{
				_peerDiscovery.RemovePeer(peerId);
			}
		}
		finally
		{
			ReconnectingPeers.TryRemove(peerId, out _);
		}
	}

    //send heartbeats periodically
	private static void StartHeartbeatLoop()
	{
		_heartbeatLoopCancellation = new CancellationTokenSource();
		var token = _heartbeatLoopCancellation.Token;
		_ = Task.Run(async () =>
		{
			while (!token.IsCancellationRequested)
			{
				await Task.Delay(_heartbeatMonitor.HeartbeatInterval, token);
				var heartbeat = new Message
				{
					Sender = _peerDiscovery.LocalPeerId,
					Type = MessageType.Heartbeat,
					Timestamp = DateTime.Now
				};
				foreach (var peerId in OutboundClients.Keys.Concat(InboundEndpointsByPeerId.Keys).Distinct())
				{
					SendToPeer(peerId, heartbeat);
				}
			}
		}, token);
	}

    //List every peer we know, both inbound and outbound
	private static void ShowPeers()
	{
		var peers = _peerDiscovery.GetKnownPeers().ToList();
		if (peers.Count == 0)
		{
			Console.WriteLine("No known peers.");
			return;
		}

		foreach (var peer in peers)
		{
			var connected = OutboundClients.TryGetValue(peer.Id, out var client) && client.IsConnected ||
			                InboundEndpointsByPeerId.ContainsKey(peer.Id);
			Console.WriteLine($"{peer.Id} {peer.Address}:{peer.Port} ({(connected ? "connected" : "known")})");
		}
	}

}