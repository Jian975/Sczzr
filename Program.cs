// Xuejian Sundvall (sprint 1), Athena Ching + Xuejian Sundvall (sprint 2), Jackson Welde (sprint 3)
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

namespace SecureMessenger;

internal class Program
{
	private static Client? _client;
	// private static ConsoleUI? _ui;

	private static ConsoleUI? _consoleUI;

	// this wasn't in the original code, but I added it to make the peer discovery work:
	private static PeerDiscovery? _peerDiscovery;

	/// <summary>
	///     Main method. Handles startup, commands, and shutdown.
	/// </summary>
	private static async Task Main(string[] args)
	{
		Console.WriteLine("Secure Distributed Messenger");
		Console.WriteLine("============================");

		// TODO: Create your Server, Client, and ConsoleUI instances

		_client = new Client();
		_consoleUI = new ConsoleUI();
		_peerDiscovery = new PeerDiscovery();

		_client._username = "User";

		// Display connection events
		_client.OnConnected += peer =>
			_consoleUI.DisplaySystem($"Connected to peer: {peer}");

		_client.OnDisconnected += peer =>
			_consoleUI.DisplaySystem($"Disconnected from peer: {peer}");

		// Display incoming messages
		_client.OnMessageReceived += message =>
			_consoleUI.DisplayMessage(message);

		Console.WriteLine("Type /help for available commands");
		Console.WriteLine();
		// In Sprint 1, the server is a pure relay: when it receives a message,
		// broadcast it to every connected client with Broadcast(message). Starting
		// in Sprint 2 (chat rooms) and Sprint 3 (direct peer messages), you won't
		// always want everyone to get it - use SendTo(endpoint, message) to send
		// to just one client instead. That's why OnMessageReceived hands you the
		// sending endpoint: you'll need it to decide who else should receive it.
		//
		// Nothing stops one process from handling both /listen and /connect - _server
		// and _client are independent objects. For Sprint 1 and 2, don't: submit one
		// relay process (/listen only) plus separate client processes (/connect only),
		// per the spec. Sprint 3 flips this - a peer runs both at once on purpose.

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
			if (inputCmd.IsCommand)
			{
				switch (inputCmd.CommandType)
				{
					case CommandType.Connect:
						await HandleConnect(inputCmd.Args!);
						break;

					case CommandType.Listen:
						HandleListen(inputCmd.Args!);
						break;

					case CommandType.Peers:
						HandlePeers();
						break;

					case CommandType.Username:
						if (inputCmd.Args![0] == "Server")
						{
							Console.WriteLine("Username cannot be 'Server'.");
						}
						else
						{
							_client!._username = inputCmd.Args[0].Trim();
						}

						break;

					case CommandType.Quit:
						running = false;
						break;

					case CommandType.Help:
						_consoleUI!.ShowHelp();
						break;

					case CommandType.Create:
						CreateRoom(inputCmd.Args![0]);
						break;

					case CommandType.Join:
						JoinRoom(inputCmd.Args![0]);
						break;

					case CommandType.Leave:
						LeaveRoom(inputCmd.Args![0]);
						break;

					case CommandType.Rooms:
						ListRooms();
						break;

					case CommandType.RoomMembers:
						ListMembers(inputCmd.Args![0]);
						break;

					case CommandType.MessageRoom:
						SendToRoom(inputCmd.Args![0], inputCmd.Args![1]);
						break;

					case CommandType.Unknown:
					default:
						Console.WriteLine(
							"Unknown command. Type /help for available commands.");
						break;
				}
			}
			else
			{
				Broadcast(new Message
				{
					Content = input,
					Sender = _client!._username,
					Type = MessageType.Text,
					Timestamp = DateTime.Now
				});
			}
			// Placeholder - replace with your ParseCommand logic
		}

		// Clean shutdown - disconnect the client
		_client!.Disconnect();

		_consoleUI.DisplaySystem("Goodbye!");
	}

	/// <summary>
	///     Connects a new client.
	/// </summary>
	private static async Task HandleConnect(string[] args)
	{
		await _client!.ConnectToPeerAsync(
			_client._username,
			args[0],
			int.Parse(args[1])
		);
	}

	/// <summary>
	///     Connects a new server.
	/// </summary>
	private static void HandleListen(string[] args)
	{
		int port = int.Parse(args[0]);

		_client!.StartListening(port);

		_consoleUI!.DisplaySystem(
			$"Listening for peers on port {port}");
	}

	/// <summary>
	///     Gets and prints peers list.
	/// </summary>
	private static void HandlePeers()
	{
		Console.WriteLine(
			$"Connected peers: {_client!.PeerCount}");

		Console.WriteLine(
			$"Listening: {_client.IsPeerListening}");
	}

	/// <summary>
	///     Sends a message with the specified text.
	/// </summary>
	private static void SendMessage(string text)
	{
		_client!.Send(new Message
			{Content = text, Sender = _client!._username, Type = MessageType.Text, Timestamp = DateTime.Now});
	}

	//added in sprint 2:

	/// <summary>
	///     Creates a new chat room with a specific name.
	/// </summary>
	private static void CreateRoom(string roomName)
	{
		_client!.CreateRoom(roomName);
	}

	private static void JoinRoom(string roomName)
	{
		_client!.JoinRoom(roomName);
	}

	private static void LeaveRoom(string roomName)
	{
		_client!.LeaveRoom(roomName);
	}

	private static void ListRooms()
	{
		foreach (var room in _client!.GetRooms())
		{
			Console.WriteLine(room);
		}
	}

	private static void ListMembers(string roomName)
	{
		foreach (var member in _client!.GetRoomMembers(roomName))
		{
			Console.WriteLine(member);
		}
	}

	/// <summary>
	///     Sends a message to the specified room.
	/// </summary>
	private static void SendToRoom(string roomName, string text)
	{
		_client!.SendToRoom(roomName,
			new Message
			{
				Content = text, Sender = _client!._username, Type = MessageType.Text, Timestamp = DateTime.Now,
				RoomName = roomName
			});
	}

	/// <summary>
	///     Broadcasts a message to all clients.
	/// </summary>
	private static void Broadcast(Message message)
	{
		_client!.Broadcast(message);
	}
}