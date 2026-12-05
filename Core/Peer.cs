// Xuejian Sundvall
// CSCI 251 - Secure Distributed Messenger
//
// SPRINT 3: P2P & Advanced Features
// Due: Week 14
//
// NOTE: This file is NOT used in Sprint 1 or Sprint 2!
//
// THE TRANSPORT LAYER DOESN'T CHANGE FOR SPRINT 3 - READ THIS FIRST
//
// In Sprint 1-2, Server.cs and Client.cs track raw connections by endpoint
// string ("192.168.1.5:54321") or TcpClient. That's the client/server model:
// one Server relaying between many clients, one Client talking to it.
//
// Sprint 3 does NOT require you to change Server.cs or Client.cs at all.
// They're already exactly what P2P needs at the transport level: Server
// accepts many incoming connections (now from other peers instead of chat
// clients), and Client makes an outgoing connection (now to a peer instead
// of a server). The only change is usage - instead of one Client instance
// talking to one server, your node creates ONE Client PER outgoing peer
// connection, and keeps them in a dictionary keyed by peer id, right next
// to the Server that's still accepting incoming ones. Both together make
// your node "both a server and a client at once," which is what P2P means.
//
// Peer is where the NEW state Sprint 3 needs actually lives - AES session
// key, reconnection attempts, last-seen timestamp, whether a connection
// came in or went out. This class wraps a Server-tracked endpoint or a
// Client instance with that metadata; it does not replace either of them.
// You'll maintain a Dictionary<string, Peer> in Program.cs (keyed by peer
// id from PeerDiscovery), and look up the right endpoint or Client instance
// through it whenever you need to actually send something.
//

using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SecureMessenger.Network;
using SecureMessenger.Security;

namespace SecureMessenger.Core;

/// <summary>
///     Represents a connected peer in the network.
///     Sprint 3 introduces the "peer" concept for true P2P networking:
///     - Each peer can both send and receive messages
///     - Peers are discovered automatically via UDP broadcast
///     - Connections are monitored with heartbeats
///     - Disconnected peers trigger automatic reconnection attempts
///     This replaces the simple client/server model from Sprint 1-2
///     with a more sophisticated peer-to-peer architecture.
/// </summary>
public class Peer
{
	private CancellationTokenSource? _connectionCancellation;
	private PeerDiscovery? _peerDiscovery;
	private HeartbeatMonitor? _heartbeatMonitor;
	private KeyExchange? _keyExchange;
	private RSA? _rsa;
	private MessageSigner? _messageSigner;
	private byte[]? _peerPublicKey;
	private byte[]? _sessionKey;
	private string _localPeerId = string.Empty;
	private readonly TaskCompletionSource<bool> _sessionKeyReady = new(TaskCreationOptions.RunContinuationsAsynchronously);

	public Peer(PeerInfo peerInfo, PeerDiscovery? peerDiscovery = null, HeartbeatMonitor? heartbeatMonitor = null)
	{
		Id = peerInfo.Id;
		Port = peerInfo.Port;
		Address = IPAddress.TryParse(peerInfo.Address, out IPAddress? address) ? address : null;
		_peerDiscovery = peerDiscovery;
		_heartbeatMonitor = heartbeatMonitor;
	}

	public event Action<Peer, Message>? OnMessageReceived;
	public event Action<Peer>? OnDisconnected;

	/// <summary>Unique identifier for this peer (first 8 chars of GUID)</summary>
	public string Id { get; set; } = Guid.NewGuid().ToString()[..8];

	/// <summary>Display name of the peer</summary>
	public string Name { get; set; } = string.Empty;

	/// <summary>IP address of the peer</summary>
	public IPAddress? Address { get; set; }

	/// <summary>TCP port the peer is listening on</summary>
	public int Port { get; set; }
	public string? ConnectionEndpoint { get; set; }

	/// <summary>Last time we received data from this peer (for heartbeat timeout)</summary>
	public DateTime LastSeen { get; set; } = DateTime.Now;

	/// <summary>Whether we currently have an active connection to this peer</summary>
	public bool IsConnected { get; set; }

	// Network connection handles
	public TcpClient? Client { get; set; }
	public NetworkStream? Stream { get; set; }

	// Convenience wrappers for text-based messaging
	// These simplify reading/writing JSON lines over the network
	public StreamReader? Reader { get; set; }
	public StreamWriter? Writer { get; set; }

	// Sprint 2 security: Per-peer encryption keys
	// These are negotiated during the key exchange handshake
	public byte[]? AesKey { get; set; }
	public byte[]? PublicKey { get; set; }

	// Sprint 3: Reconnection tracking
	public int ReconnectAttempts { get; set; }
	public DateTime? LastReconnectAttempt { get; set; }

	public void InitializeSecurity(string localPeerId)
	{
		_localPeerId = localPeerId;
		_keyExchange = new KeyExchange();
		_rsa = RSA.Create(2048);
		_rsa.ImportRSAPublicKey(_keyExchange.GetPublicKey(), out _);
		_rsa.ImportRSAPrivateKey(_keyExchange.GetPrivateKey(), out _);
		_messageSigner = new MessageSigner(_rsa);
	}

	public Message BuildPublicKeyMessage()
	{
		return new Message
		{
			Sender = _localPeerId,
			PublicKey = _keyExchange!.GetPublicKey(),
			Type = MessageType.KeyExchange,
			Timestamp = DateTime.Now
		};
	}

	public void SetPeerPublicKey(byte[] publicKey)
	{
		_peerPublicKey = publicKey;
		_keyExchange!.ReceivePublicKey(publicKey);
	}

	public Message CreateSessionKeyMessage()
	{
		var encryptedSessionKey = _keyExchange!.CreateEncryptedSessionKey();
		_sessionKey = _keyExchange.SessionKey;
		return new Message
		{
			Sender = _localPeerId,
			TargetPeerId = Id,
			EncryptedContent = encryptedSessionKey,
			Type = MessageType.SessionKey,
			Timestamp = DateTime.Now
		};
	}

	public void CompleteSessionKeyExchange()
	{
		_sessionKeyReady.TrySetResult(true);
	}

	public void ReceiveSessionKey(byte[] encryptedSessionKey)
	{
		_keyExchange!.ReceivePublicKey(_peerPublicKey!);
		_keyExchange.ReceiveEncryptedSessionKey(encryptedSessionKey);
		_sessionKey = _keyExchange.SessionKey;
		_sessionKeyReady.TrySetResult(true);
	}

	public Message EncryptMessage(Message message)
	{
		_sessionKeyReady.Task.GetAwaiter().GetResult();
		var aesEncryption = new AesEncryption(_sessionKey!);
		var encryptedContent = aesEncryption.Encrypt(JsonSerializer.Serialize(message));
		return new Message
		{
			Id = message.Id,
			Sender = _localPeerId,
			TargetPeerId = message.TargetPeerId,
			Timestamp = message.Timestamp,
			Type = MessageType.Text,
			EncryptedContent = encryptedContent,
			Signature = _messageSigner!.SignData(encryptedContent)
		};
	}

	public Message? DecryptMessage(Message message)
	{
		if (_peerPublicKey == null || _sessionKey == null || message.EncryptedContent == null || message.Signature == null ||
		    !_messageSigner!.VerifyData(message.EncryptedContent, message.Signature, _peerPublicKey))
		{
			return null;
		}

		var aesEncryption = new AesEncryption(_sessionKey);
		var plaintext = aesEncryption.Decrypt(message.EncryptedContent);
		return JsonSerializer.Deserialize<Message>(plaintext);
	}

    //Connect to this peer (creates tcpclient)
	public async Task ConnectAsync() {
		if (IsConnected) {
			return;
		}

		//_connectionCancellation?.Dispose();
		_connectionCancellation = new CancellationTokenSource();
		var client = new TcpClient();

		try {
			await client.ConnectAsync(Address!, Port, _connectionCancellation.Token);
			Client = client;
			Stream = client.GetStream();
			IsConnected = true;
			_heartbeatMonitor?.StartMonitoring(Id);
			_peerDiscovery!.RegisterPeer(PeerInfo.FromPeer(this));
			Send(_peerDiscovery.BuildPeerListMessage());
			_ = ReceiveLoopAsync(_connectionCancellation.Token);
		}
		catch {
			client.Dispose();
			_connectionCancellation.Dispose();
			_connectionCancellation = null;
			throw;
		}
	}

    //Send message to this peer
	public void Send(Message message)
	{
		if (IsConnected)
		{
			try
			{
				// Convert message to bytes, and build the 4-byte length prefix
				var (prefix, payload) = MessageUtils.MessageToBytes(message);

				// Write the length prefix and payload to the stream
				Stream!.Write(prefix.Concat(payload).ToArray(), 0, prefix.Length + payload.Length);
			}
			catch (IOException)
			{
				Console.WriteLine("Connection to server lost");
			}
			catch (NullReferenceException)
			{
				Console.WriteLine("Null reference occurred while sending message");
			}
			catch (Exception ex)
			{
				Console.WriteLine(ex.Message);
			}
		}
    }

    //Recieve loop that runs in the background
    //Receives messages from this peer
	private async Task ReceiveLoopAsync(CancellationToken token)
	{

		try
		{
			while (IsConnected && !token.IsCancellationRequested)
			{
				byte[] prefix = await MessageUtils.ReadBytesAsync(Stream!, 4, token);
				var length = MessageUtils.LengthBytesToLength(prefix);

                if (!MessageUtils.IsValidMessageLength(length))
				{
					break;
				}
				var payload = await MessageUtils.ReadBytesAsync(Stream!, length, token);


				Message message = MessageUtils.PayloadToMessage(payload);
				LastSeen = DateTime.Now;

				if (message.Type == MessageType.PeerList && Address is not null)
				{
					_peerDiscovery?.ProcessPeerListMessage(message, Address);
				} else if (message.Type == MessageType.Heartbeat)
				{
					_heartbeatMonitor?.RecordHeartbeat(Id);
				}

				OnMessageReceived?.Invoke(this, message);
			}
		}
		catch (OperationCanceledException) { 
            //Normal shutdown
        }
		catch (IOException)
		{
			Console.WriteLine("Connection to server lost");
		}
		catch (SocketException ex)
		{
			Console.WriteLine(ex.Message);
		}
		finally
		{
			bool wasConnected = IsConnected;
			Dispose();
			_heartbeatMonitor?.StopMonitoring(Id);
			if (wasConnected)
			{
				OnDisconnected?.Invoke(this);
			}
		}
	}

	public override string ToString()
	{
		var status = IsConnected ? "Connected" : "Disconnected";
		return $"{Name} ({Address}:{Port}) - {status}";
	}

	/// <summary>
	///     Clean up all resources associated with this peer connection.
	///     Call this when disconnecting a peer.
	/// </summary>
	public void Dispose()
	{
		IsConnected = false;
		_connectionCancellation?.Cancel();
		Reader?.Dispose();
		Writer?.Dispose();
		Stream?.Dispose();
		Client?.Dispose();
		Stream = null;
		Client = null;
	}
}