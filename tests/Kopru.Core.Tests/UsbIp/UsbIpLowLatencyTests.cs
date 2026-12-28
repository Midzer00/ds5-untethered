// SPDX-License-Identifier: GPL-3.0-or-later
using System.Net.Sockets;
using System.Text;
using Kopru.Core.UsbIp;
using Kopru.Core.Virtual;
using Xunit;

namespace Kopru.Core.Tests;

public class UsbIpLowLatencyTests
{
	[Fact]
	public void VirtualDualSense_FreshInput_DeliveredImmediatelyToNextPollWithoutDuplicates()
	{
		byte[] device = [18, 1, 0x00, 0x02, 0, 0, 0, 64, 0x4C, 0x05, 0xE6, 0x0C, 0x00, 0x01, 1, 2, 0, 1];
		byte[] config =
		[
			9, 2, 34, 0, 1, 1, 0, 0xC0, 0xFA,
			9, 4, 3, 0, 2, 3, 0, 0, 0,
			9, 0x21, 0x11, 0x01, 0, 1, 0x22, 0x08, 0x00,
			7, 5, 0x84, 3, 64, 0, 6,
		];
		using VirtualDualSense pad = new(DeviceIdentity.Create(device, config, [0x05, 0x01, 0x09, 0x05, 0xA1, 0x01, 0xC0, 0x00],
			new Dictionary<int, string>(), new Dictionary<byte, byte[]>()));

		byte[] report = new byte[64];
		report[0] = 0x01;
		report[5] = 177;
		pad.PushInput(report);

		SubmitResult? first = null;
		pad.Submit(new SubmitCommand(1, 0, UsbIpCodes.DirIn, VirtualDualSense.HidInEndpoint, 0, 64, 0, -1, 1, new byte[8], [], []),
			r => first = r);
		Assert.NotNull(first);
		Assert.Equal(177, first!.Data[5]);

		SubmitResult? second = null;
		pad.Submit(new SubmitCommand(2, 0, UsbIpCodes.DirIn, VirtualDualSense.HidInEndpoint, 0, 64, 0, -1, 1, new byte[8], [], []),
			r => second = r);
		Assert.Null(second);

		pad.PushInput(report);
		pad.Released();
		SubmitResult? afterRelease = null;
		pad.Submit(new SubmitCommand(3, 0, UsbIpCodes.DirIn, VirtualDualSense.HidInEndpoint, 0, 64, 0, -1, 1, new byte[8], [], []),
			r => afterRelease = r);
		Assert.Null(afterRelease);
	}

	[Fact]
	public async Task UsbIpServer_BlockingInterruptOut_DoesNotStallControlOrInterruptIn()
	{
		using ManualResetEventSlim releaseOut = new(false);
		using ManualResetEventSlim outEntered = new(false);
		BlockingOutDevice device = new(outEntered, releaseOut);
		await using UsbIpServer server = new(device);
		server.Start();

		using TcpClient client = new();
		await client.ConnectAsync("127.0.0.1", server.Port);
		NetworkStream stream = client.GetStream();
		byte[] busid = new byte[32];
		Encoding.ASCII.GetBytes("1-1", busid);
		await stream.WriteAsync((byte[])[.. UsbIpWire.OpHeader(UsbIpCodes.OpReqImport, 0), .. busid]);
		await UsbIpWire.ReadExactlyAsync(stream, 8 + 312, default);

		byte[] intOut = MakeSubmit(10, UsbIpCodes.DirOut, 3, 4, data: [1, 2, 3, 4]);
		byte[] ctrlIn = MakeSubmit(11, UsbIpCodes.DirIn, 0, 4, setup: [0x80, 6, 0, 1, 0, 0, 4, 0]);
		await stream.WriteAsync(intOut);
		Assert.True(outEntered.Wait(2000));
		await stream.WriteAsync(ctrlIn);

		using CancellationTokenSource timeout = new(1500);
		byte[] reply = await UsbIpWire.ReadExactlyAsync(stream, 48 + 4, timeout.Token);
		Assert.Equal(11u, UsbIpWire.U32(reply, 4));

		releaseOut.Set();
		byte[] outReply = await UsbIpWire.ReadExactlyAsync(stream, 48, timeout.Token);
		Assert.Equal(10u, UsbIpWire.U32(outReply, 4));
	}

	[Fact]
	public async Task UsbIpServer_UnlinkInterruptOut_CancelsQueuedWithoutDispatch_AndPreservesExecuting()
	{
		using ManualResetEventSlim releaseOut = new(false);
		using ManualResetEventSlim outEntered = new(false);
		BlockingOutDevice device = new(outEntered, releaseOut);
		await using UsbIpServer server = new(device);
		server.Start();

		using TcpClient client = new();
		await client.ConnectAsync("127.0.0.1", server.Port);
		NetworkStream stream = client.GetStream();
		byte[] busid = new byte[32];
		Encoding.ASCII.GetBytes("1-1", busid);
		await stream.WriteAsync((byte[])[.. UsbIpWire.OpHeader(UsbIpCodes.OpReqImport, 0), .. busid]);
		await UsbIpWire.ReadExactlyAsync(stream, 8 + 312, default);

		static byte[] MakeUnlink(uint seq, uint target)
		{
			byte[] u = new byte[48];
			UsbIpWire.W32(u, 0, UsbIpCodes.CmdUnlink);
			UsbIpWire.W32(u, 4, seq);
			UsbIpWire.W32(u, 20, target);
			return u;
		}

		// Seq 10 blocks inside device.Submit; seq 11 waits queued in outQueue behind it.
		await stream.WriteAsync(MakeSubmit(10, UsbIpCodes.DirOut, 3, 4, data: [1, 2, 3, 4]));
		Assert.True(outEntered.Wait(2000));
		await stream.WriteAsync(MakeSubmit(11, UsbIpCodes.DirOut, 3, 4, data: [5, 6, 7, 8]));

		using CancellationTokenSource timeout = new(2000);
		await stream.WriteAsync(MakeUnlink(12, 11));
		byte[] retQueued = await UsbIpWire.ReadExactlyAsync(stream, 48, timeout.Token);
		Assert.Equal((UsbIpCodes.RetUnlink, 12u, unchecked((uint)UsbIpCodes.ConnectionReset)),
			(UsbIpWire.U32(retQueued, 0), UsbIpWire.U32(retQueued, 4), UsbIpWire.U32(retQueued, 20)));

		await stream.WriteAsync(MakeUnlink(13, 10));
		byte[] retRunning = await UsbIpWire.ReadExactlyAsync(stream, 48, timeout.Token);
		Assert.Equal((UsbIpCodes.RetUnlink, 13u, 0u),
			(UsbIpWire.U32(retRunning, 0), UsbIpWire.U32(retRunning, 4), UsbIpWire.U32(retRunning, 20)));

		releaseOut.Set();
		byte[] retSubmit10 = await UsbIpWire.ReadExactlyAsync(stream, 48, timeout.Token);
		Assert.Equal((UsbIpCodes.RetSubmit, 10u), (UsbIpWire.U32(retSubmit10, 0), UsbIpWire.U32(retSubmit10, 4)));
		await Task.Delay(50);
		Assert.Equal(1, device.OutSubmits);
	}

	private static byte[] MakeSubmit(uint seq, uint dir, uint ep, int len, byte[]? setup = null, byte[]? data = null)
	{
		byte[] h = new byte[48];
		UsbIpWire.W32(h, 0, UsbIpCodes.CmdSubmit);
		UsbIpWire.W32(h, 4, seq);
		UsbIpWire.W32(h, 8, 0x10001);
		UsbIpWire.W32(h, 12, dir);
		UsbIpWire.W32(h, 16, ep);
		UsbIpWire.W32(h, 24, (uint)len);
		UsbIpWire.W32(h, 32, unchecked((uint)-1));
		(setup ?? new byte[8]).CopyTo(h, 40);
		return [.. h, .. data ?? []];
	}

	private sealed class BlockingOutDevice(ManualResetEventSlim entered, ManualResetEventSlim release) : IUsbIpDevice
	{
		private int outSubmits;
		public int OutSubmits => Volatile.Read(ref outSubmits);

		public UsbIpDeviceInfo Info { get; } = new("/kopru/virtual", "1-1", 1, 1, UsbIpCodes.SpeedFull, 0x054C, 0x0CE6, 0x0100, 0, 0, 0, 1, 1,
			[(3, 0, 0)]);

		public void Submit(SubmitCommand command, Action<SubmitResult> complete)
		{
			if (!command.IsIn && !command.IsIsochronous && command.Endpoint == 3)
			{
				Interlocked.Increment(ref outSubmits);
				entered.Set();
				release.Wait(5000);
				complete(SubmitResult.Ok(command.Length));
				return;
			}
			complete(SubmitResult.In([0xAA, 0xBB, 0xCC, 0xDD]));
		}

		public bool Unlink(uint sequence) => false;
		public void Released() { }
	}
}
