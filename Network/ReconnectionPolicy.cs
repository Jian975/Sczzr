// [Athnena Ching]
// CSCI 251 - Secure Distributed Messenger
//
// SPRINT 3: P2P & Advanced Features
// Due: Week 14
//
// NOTE: This file is NOT used in Sprint 1 or Sprint 2!
//
// In Sprint 1-2, if a connection drops, it's gone - the user must
// manually /connect again.
//
// In Sprint 3, this class enables automatic reconnection:
// - When HeartbeatMonitor detects a failed connection, this kicks in
// - Uses exponential backoff to avoid overwhelming a recovering server
// - Gives up after max attempts and notifies the user
//

using System.Collections.Concurrent;
using SecureMessenger.Core;

namespace SecureMessenger.Network;

/// <summary>
///     Sprint 3: Automatic reconnection with exponential backoff.
///     Exponential Backoff Strategy:
///     - Initial delay: 1 second
///     - Each retry doubles the delay: 1s -> 2s -> 4s -> 8s -> 16s
///     - Maximum delay capped at 30 seconds
///     - Maximum 5 attempts before giving up
///     Example retry sequence:
///     Attempt 1: immediate, then wait 1s
///     Attempt 2: retry, then wait 2s
///     Attempt 3: retry, then wait 4s
///     Attempt 4: retry, then wait 8s
///     Attempt 5: retry, then give up
/// </summary>
public class ReconnectionPolicy
{
	private const int MaxAttempts = 5;
	private const int InitialDelayMs = 1000;
	private const int MaxDelayMs = 30000;
	private readonly ConcurrentDictionary<string, int> _attemptCount = new();
	public event Action<string, int>? OnReconnectAttempt; // peerId, attemptNumber
	public event Action<string>? OnReconnectSuccess;
	public event Action<string>? OnReconnectFailed;

	/// <summary>
	///     Attempt to reconnect to a peer with exponential backoff.
	///     TODO: Implement the following:
	///     1. Get current attempt count for this peer (default 0)
	///     2. Loop while attempt
	///     < MaxAttempts:
	///         a. Increment attempt count and store in _attemptCount
	///         b. Log reconnection attempt
	///         c. Invoke OnReconnectAttempt event with peerId and attempt number
	///         d. Calculate delay using exponential backoff:
	///         delay= min( InitialDelayMs * 2^( attempt-1), MaxDelayMs)
	///         Hint: Use Math.Min and bit shifting (1 << (attempt-1)) or Math.Pow
	///                                                     e. Try to connect using _client.ConnectAsync( peer.Address?.
	///                                                     ToString() ?? "", peer.Port)
	///                                                     ( Client.ConnectAsync takes a string host — peer.Address is an
	///                                                     IPAddress, so it
	///                                                     needs . ToString() first)
	///                                                     f. If successful:
	///                                                     - Log success
	///                                                     - Call ResetAttempts( peer.Id)
	///                                                     - Invoke OnReconnectSuccess
	///                                                     - Return true
	///                                                     g. If failed, log error and await Task.Delay for calculated delay
	///                                                     3. After max attempts:
	///                                                     - Log failure
	///                                                     - Invoke OnReconnectFailed
	///                                                     - Return false
	/// </summary>
	public async Task<bool> TryReconnect(Peer peer)
	{
		int currentAttempt = GetAttemptCount(peer.Id);
		while(currentAttempt < MaxAttempts)
		{
			currentAttempt++;
			_attemptCount[peer.Id] = currentAttempt;
			
			Console.WriteLine($"Attempting to reconnect to {peer.Id} (Attempt {currentAttempt}/{MaxAttempts})");
			
			OnReconnectAttempt?.Invoke(peer.Id, currentAttempt);
			
			int delay = (int)Math.Min(InitialDelayMs * Math.Pow(2, currentAttempt-1), MaxDelayMs);
			
			try
			{
				await peer.ConnectAsync();
				
				Console.WriteLine($"Successfully reconnected to {peer.Id}");
				
				ResetAttempts(peer.Id);
				
				OnReconnectSuccess?.Invoke(peer.Id);
				
				return true;
			}
			catch (Exception ex)
			{
				Console.WriteLine($"Reconnect attempt {currentAttempt + 1} failed for {peer.Id}: {ex.Message}. Retrying in {delay}ms...");
				
				await Task.Delay(delay);
			}			
		}
		
		Console.WriteLine($"Failed to reconnect to {peer.Id} after {MaxAttempts} attempts.");
		
		OnReconnectFailed?.Invoke(peer.Id);
		
		return false;
	}

	public async Task<bool> TryReconnect(string peerId, Func<Task<bool>> connectAction)
	{
		int currentAttempt = GetAttemptCount(peerId);
		while (currentAttempt < MaxAttempts)
		{
			currentAttempt++;
			_attemptCount[peerId] = currentAttempt;

			Console.WriteLine($"Attempting to reconnect to {peerId} (Attempt {currentAttempt}/{MaxAttempts})");
			
			OnReconnectAttempt?.Invoke(peerId, currentAttempt);

			int delay = (int)Math.Min(InitialDelayMs * Math.Pow(2, currentAttempt - 1), MaxDelayMs);

			try
			{
				if (await connectAction())
				{
					Console.WriteLine($"Successfully reconnected to {peerId}");
					ResetAttempts(peerId);
					OnReconnectSuccess?.Invoke(peerId);
					return true;
				}
			}
			catch (Exception ex)
			{
				Console.WriteLine($"Reconnect attempt {currentAttempt} failed for {peerId}: {ex.Message}");
			}

			if (currentAttempt < MaxAttempts)
			{
				Console.WriteLine($"Retrying in {delay}ms...");
				await Task.Delay(delay);
			}
		}

		Console.WriteLine($"Failed to reconnect to {peerId} after {MaxAttempts} attempts.");
		OnReconnectFailed?.Invoke(peerId);
		return false;
	}

	/// <summary>
	///     Reset attempt count for a peer.
	///     Call this after a successful connection.
	///     TODO: Implement the following:
	///     1. Remove the peer's entry from _attemptCount using TryRemove
	/// </summary>
	public void ResetAttempts(string peerId)
	{
		_attemptCount.TryRemove(peerId, out _);
	}

	/// <summary>
	///     Get current attempt count for a peer.
	///     TODO: Implement the following:
	///     1. Try to get value from _attemptCount using TryGetValue
	///     2. Return the count, or 0 if not found
	/// </summary>
	public int GetAttemptCount(string peerId)
	{
		return _attemptCount.TryGetValue(peerId, out int count) ? count : 0;
	}
}