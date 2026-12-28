// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Channels;

namespace Kopru.Core.UsbIp;

// A device served over USB/IP. Submit may complete at once or later (an interrupt IN waits for input); Unlink cancels a
// pending submit and returns whether it was still pending (then its completion must never be sent).
public interface IUsbIpDevice
{
	UsbIpDeviceInfo Info { get; }

	void Submit(SubmitCommand command, Action<SubmitResult> complete);

	bool Unlink(uint sequence);

	// The client let go of the device (connection closed).
	void Released();
}

// Serves one device on the loopback interface (only this computer can connect): answers the device list and the import,
// then relays URBs between the client (usbip-win2's driver) and the device.
public sealed class UsbIpServer : IAsyncDisposable
{
	private readonly IUsbIpDevice device;

	private readonly TcpListener listener;

	private readonly CancellationTokenSource stop = new();

	private Task? acceptLoop;

	public UsbIpServer(IUsbIpDevice device, int port = 0)
	{
		this.device = device;
		listener = new TcpListener(IPAddress.Loopback, port);
	}

	public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

	// Raised when a client imported the device / when that connection ended.
	public event Action? Imported;

	public event Action? Released;

	// What the host asked of the device since it imported it: anything at all, SET_CONFIGURATION, an interrupt IN transfer
	// (a HID driver polls as soon as it started the device). "usbip attach" succeeding says nothing about these (issue #31).
	public bool HostAsked => hostAsked;

	public bool HostConfigured => hostConfigured;

	public bool HostPolled => hostPolled;

	private volatile bool hostAsked, hostConfigured, hostPolled;

	private void Watch(SubmitCommand submit)
	{
		if (hostPolled)
		{
			return;
		}
		hostAsked = true;
		if (submit.Endpoint == 0)
		{
			if (submit.Setup.Length >= 2 && submit.Setup[0] == 0 && submit.Setup[1] == 9)
			{
				hostConfigured = true;
			}
		}
		else if (submit.IsIn && !submit.IsIsochronous)
		{
			hostPolled = true;
		}
	}

	// False once the listening socket died (or the server was disposed).
	public bool IsAlive => acceptLoop is { IsCompleted: false };

	public void Start()
	{
		listener.Start();
		acceptLoop = AcceptLoopAsync();
	}

	public async ValueTask DisposeAsync()
	{
		stop.Cancel();
		listener.Stop();
		if (acceptLoop != null)
		{
			try
			{
				await acceptLoop;
			}
			catch (Exception)
			{
				// Shutting down.
			}
		}
	}

	private async Task AcceptLoopAsync()
	{
		while (!stop.IsCancellationRequested)
		{
			TcpClient client;
			try
			{
				client = await listener.AcceptTcpClientAsync(stop.Token);
			}
			catch (Exception) when (stop.IsCancellationRequested)
			{
				return;
			}
			_ = ServeAsync(client);
		}
	}

	private async Task ServeAsync(TcpClient client)
	{
		using TcpClient owned = client;
		client.NoDelay = true;
		NetworkStream stream = client.GetStream();
		bool imported = false;
		Channel<byte[]>? replies = null;
		Channel<PendingUrb>? outQueue = null;
		Task? writeLoop = null;
		Task? outLoop = null;
		using CancellationTokenSource connStop = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
		try
		{
			byte[] header = await UsbIpWire.ReadExactlyAsync(stream, 8, stop.Token);
			ushort code = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(2));
			if (code == UsbIpCodes.OpReqDevlist)
			{
				byte[] count = new byte[4];
				BinaryPrimitives.WriteUInt32BigEndian(count, 1);
				await stream.WriteAsync((byte[])[.. UsbIpWire.OpHeader(UsbIpCodes.OpRepDevlist, 0), .. count, .. device.Info.Encode(withInterfaces: true)], stop.Token);
				return;
			}
			if (code != UsbIpCodes.OpReqImport)
			{
				return;
			}
			string busId = Encoding.ASCII.GetString(await UsbIpWire.ReadExactlyAsync(stream, 32, stop.Token)).TrimEnd('\0');
			if (busId != device.Info.BusId)
			{
				await stream.WriteAsync(UsbIpWire.OpHeader(UsbIpCodes.OpRepImport, 1), stop.Token);
				return;
			}
			await stream.WriteAsync((byte[])[.. UsbIpWire.OpHeader(UsbIpCodes.OpRepImport, 0), .. device.Info.Encode(withInterfaces: false)], stop.Token);
			imported = true;
			Imported?.Invoke();

			ConcurrentDictionary<uint, PendingUrb> pending = new();
			replies = Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions { SingleReader = true });
			outQueue = Channel.CreateUnbounded<PendingUrb>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
			ChannelWriter<byte[]> replyWriter = replies.Writer;
			writeLoop = WriteLoopAsync(stream, replies.Reader, connStop.Token);
			outLoop = OutLoopAsync(outQueue.Reader, pending, replyWriter, connStop.Token);

			while (!stop.IsCancellationRequested)
			{
				object command = await UsbIpWire.ReadCommandAsync(stream, stop.Token);
				if (command is SubmitCommand submit)
				{
					Watch(submit);
					if (IsAsyncInterruptOut(submit))
					{
						// Dispatch interrupt OUT off the TCP read loop so blocking HID writes to Bluetooth never stall
						// incoming HID IN polls or isochronous audio URBs.
						PendingUrb entry = new(submit, PendingUrb.Queued);
						pending[submit.Sequence] = entry;
						outQueue.Writer.TryWrite(entry);
					}
					else
					{
						PendingUrb entry = new(submit, PendingUrb.Dispatched);
						pending[submit.Sequence] = entry;
						device.Submit(submit, result =>
						{
							if (entry.TryComplete())
							{
								pending.TryRemove(submit.Sequence, out _);
								replyWriter.TryWrite(UsbIpWire.RetSubmit(submit, result));
							}
						});
					}
				}
				else if (command is UnlinkCommand unlink)
				{
					bool cancelled = false;
					if (pending.TryGetValue(unlink.TargetSequence, out PendingUrb? entry))
					{
						if (entry.TryCancelQueued())
						{
							pending.TryRemove(unlink.TargetSequence, out _);
							cancelled = true;
						}
						else if (device.Unlink(unlink.TargetSequence) && entry.TryCancelDispatched())
						{
							pending.TryRemove(unlink.TargetSequence, out _);
							cancelled = true;
						}
					}
					replyWriter.TryWrite(UsbIpWire.RetUnlink(unlink, cancelled ? UsbIpCodes.ConnectionReset : 0));
				}
			}
		}
		catch (Exception)
		{
			// The client went away (detach, shutdown) or sent something unreadable: the connection ends.
		}
		finally
		{
			connStop.Cancel();
			outQueue?.Writer.TryComplete();
			replies?.Writer.TryComplete();
			if (outLoop != null)
			{
				try { await outLoop; } catch (Exception) { }
			}
			if (writeLoop != null)
			{
				try { await writeLoop; } catch (Exception) { }
			}
			if (imported)
			{
				device.Released();
				Released?.Invoke();
			}
		}
	}

	private static bool IsAsyncInterruptOut(SubmitCommand submit) => !submit.IsIn && !submit.IsIsochronous && submit.Endpoint != 0;

	private sealed class PendingUrb(SubmitCommand command, int initialState)
	{
		public const int Queued = 0;
		public const int Dispatched = 1;
		public const int Completed = 2;
		public const int Cancelled = 3;

		private int state = initialState;

		public SubmitCommand Command => command;

		public bool TryDispatch() => Interlocked.CompareExchange(ref state, Dispatched, Queued) == Queued;

		public bool TryCancelQueued() => Interlocked.CompareExchange(ref state, Cancelled, Queued) == Queued;

		public bool TryCancelDispatched() => Interlocked.CompareExchange(ref state, Cancelled, Dispatched) == Dispatched;

		public bool TryComplete() => Interlocked.CompareExchange(ref state, Completed, Dispatched) == Dispatched;
	}

	private async Task OutLoopAsync(ChannelReader<PendingUrb> reader, ConcurrentDictionary<uint, PendingUrb> pending,
		ChannelWriter<byte[]> replyWriter, CancellationToken cancel)
	{
		try
		{
			while (await reader.WaitToReadAsync(cancel))
			{
				while (reader.TryRead(out PendingUrb? entry))
				{
					if (!entry.TryDispatch())
					{
						continue;
					}
					SubmitCommand submit = entry.Command;
					device.Submit(submit, result =>
					{
						if (entry.TryComplete())
						{
							pending.TryRemove(submit.Sequence, out _);
							replyWriter.TryWrite(UsbIpWire.RetSubmit(submit, result));
						}
					});
				}
			}
		}
		catch (Exception)
		{
			// The connection is ending.
		}
	}

	private static async Task WriteLoopAsync(NetworkStream stream, ChannelReader<byte[]> reader, CancellationToken cancel)
	{
		try
		{
			while (await reader.WaitToReadAsync(cancel))
			{
				while (reader.TryRead(out byte[]? message))
				{
					await stream.WriteAsync(message, cancel);
				}
			}
		}
		catch (Exception)
		{
			// The read loop notices the closed connection.
		}
	}
}
