// Lydia Barriga (sprint 1), Xuejian Sundvall (sprint 2), Lydia Barriga (sprint 3)
// CSCI 251 - Secure Distributed Messenger
//
// ConsoleUI.cs - Handles command parsing and message display.

using SecureMessenger.Core;

namespace SecureMessenger.UI;

/// <summary>
///     Console user interface. Parses input and displays messages.
///     Commands: /connect, /listen, /peers, /quit, /help
///     Anything else is treated as a chat message.
/// </summary>
public class ConsoleUI
{
	/// <summary>
	///     Display a message in the console.
	///     TODO: Format it nicely with a timestamp and sender name.
	///     Something like: [14:30:25] Alice: Hello!
	///     (message.Timestamp.ToString("HH:mm:ss") for the time)
	/// </summary>
	public void DisplayMessage(Message message)
	{
		var name = message.Sender;
		var date = message.Timestamp.ToString("HH:mm:ss");
		var content = message.Content;
		var msg = $"[{date}] {name}: {content}";
		Console.WriteLine(msg);
		// throw new NotImplementedException("Implement DisplayMessage()");
	}

	/// <summary>
	///     Display a system notification (not a chat message).
	///     TODO: Print with some prefix like [System] so it's visually distinct.
	/// </summary>
	public void DisplaySystem(string message)
	{
		var date = DateTime.Now.ToString("HH:mm:ss");
		var msg = $"\n[{date}] **SYSTEM**\n{message}\n";
		Console.WriteLine(msg);
		//throw new NotImplementedException("Implement DisplaySystem()");
	}

	/// <summary>
	///     Print available commands.
	/// </summary>
	public void ShowHelp()
	{
		DisplaySystem(
			"Hello! Here is a handy list of our commands:\n  /listen <port>        - Start listening for connections\n  /connect <ip> <port>  - Connect to a server\n  /username <name>      - Change your username\n  /create <room>        - Creates a room\n  /join <room>          - Joins a room\n  /leave <room>         - Leaves a room\n  /rooms                - List available rooms\n  /msg #<room> <msg>	  - Send a message to a room\n  /msg @<peer> <msg>\t  - Send a direct message to a peer (outside any room)\n  /peers                - List known peers\n  /history              - View message history\n  /quit                 - Exit\n  /exit                 - Exit\n  /help                 - Show available commands");
		// throw new NotImplementedException("Implement ShowHelp()");
	}

	/// <summary>
	///     Parse a line of user input into either a command or a chat message.
	///     TODO:
	///     If input doesn't start with "/", it's a message - return a CommandResult
	///     with IsCommand = false and Message = the input text.
	///     If it does start with "/", split on spaces and figure out which command:
	///     /connect host port  -> CommandType.Connect, Args = [host, port]
	///     /listen port        -> CommandType.Listen, Args = [port]
	///     /peers              -> CommandType.Peers
	///     /quit or /exit      -> CommandType.Quit
	///     /help               -> CommandType.Help
	///     anything else       -> CommandType.Unknown with an error message
	///     Check that /connect has 2 args and /listen has 1. If not, return
	///     Unknown with a usage hint.
	///     Tip: input.Split(' ', StringSplitOptions.RemoveEmptyEntries) and
	///     a switch on parts[0].ToLower() works well here.
	/// </summary>
	public CommandResult ParseCommand(string input)
	{
		var res = new CommandResult();
		if (input.StartsWith("/"))
		{
			res.IsCommand = true;
			var parts = input.Split(' ', StringSplitOptions.RemoveEmptyEntries);
			switch (parts[0].ToLower())
			{
				case "/connect":
					if (parts.Length == 3)
					{
						res.CommandType = CommandType.Connect;
						res.Args = [parts[1], parts[2]];
					}
					else
					{
						res.CommandType = CommandType.Unknown;
						DisplaySystem("The /connect command takes 2 arguments: host and port");
					}

					break;
				case "/listen":
					if (parts.Length == 2)
					{
						res.CommandType = CommandType.Listen;
						res.Args = [parts[1]];
						Console.WriteLine(parts[1]);
					}
					else
					{
						res.CommandType = CommandType.Unknown;
						DisplaySystem("The /listen command takes 1 argument: port");
					}

					break;
				case "/peers":
					res.CommandType = CommandType.Peers;
					break;
				case "/history":
					res.CommandType = CommandType.History;
					break;
				case "/username":
					if (parts.Length == 2)
					{
						res.CommandType = CommandType.Username;
						res.Args = [parts[1]];
					}
					else
					{
						res.CommandType = CommandType.Unknown;
						DisplaySystem("The /username command takes 1 argument: name");
					}

					break;
				case "/quit":
				case "/exit":
					res.CommandType = CommandType.Quit;
					break;
				case "/help":
					res.CommandType = CommandType.Help;
					break;
				case "/create":
					if (parts.Length == 2)
					{
						res.CommandType = CommandType.Create;
						res.Args = [parts[1]];
					}
					else
					{
						res.CommandType = CommandType.Unknown;
						DisplaySystem("The /create command takes 1 argument: room name");
					}

					break;
				case "/join":
					if (parts.Length == 2)
					{
						res.CommandType = CommandType.Join;
						res.Args = [parts[1]];
					}
					else
					{
						res.CommandType = CommandType.Unknown;
						DisplaySystem("The /join command takes 1 argument: room name");
					}

					break;
				case "/leave":
					if (parts.Length == 2)
					{
						res.CommandType = CommandType.Leave;
						res.Args = [parts[1]];
					}
					else
					{
						res.CommandType = CommandType.Unknown;
						DisplaySystem("The /leave command takes 1 argument: room name");
					}

					break;
				case "/rooms":
					res.CommandType = CommandType.Rooms;
					break;
				case "/msg":
					if (parts.Length >= 3)
					{
						if(parts[1][0] == '@')
						{
							res.CommandType = CommandType.MessagePeer;
							res.Args = [parts[1].Substring(1), string.Join(" ", parts.Skip(2))];
						}
						else if(parts[1][0] == '#')
						{
							res.CommandType = CommandType.MessageRoom;
							res.Args = [parts[1].Substring(1), string.Join(" ", parts.Skip(2))];
						}
					}
					else
					{
						res.CommandType = CommandType.Unknown;
						DisplaySystem("The /msg command takes at least 2 arguments: peer/room name and message");
					}

					break;
				default:
					res.CommandType = CommandType.Unknown;
					DisplaySystem("Unknown command, use the /help command to see a list of available commands!");
					break;
			}
		}
		else
		{
			res.IsCommand = false;
			res.Message = input;
		}

		return res;
		//throw new NotImplementedException("Implement ParseCommand()");
	}
}

public enum CommandType
{
	Unknown,
	Connect,
	Listen,
	Peers,
	Username,
	History,
	Help,
	Quit,
	Create,
	Join,
	Leave,
	Rooms,
	MessageRoom,
	MessagePeer,
	CheckEndpoint,
	RoomMembers
}

/// <summary>
///     What ParseCommand returns. Either a command (IsCommand = true) with
///     a CommandType and optional Args, or a chat message (IsCommand = false)
///     with the text in Message.
/// </summary>
public class CommandResult
{
	public bool IsCommand { get; set; }
	public CommandType CommandType { get; set; }
	public string[]? Args { get; set; }
	public string? Message { get; set; }
}