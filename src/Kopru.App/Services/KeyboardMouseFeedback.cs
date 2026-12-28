// SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Kopru.Core.Bridge;
using Kopru.Core.Diagnostics;

namespace Kopru.App.Services;

// UI thread only. Raw Input lets games keep receiving all input, including when the window
// is hidden in the tray. No key codes are decoded, stored or logged.
internal sealed class KeyboardMouseFeedback(Window window, IReadOnlyList<BridgeHost> hosts)
{
	private const uint WmInput = 0x00FF, RidInput = 0x10000003, InputSink = 0x100, Remove = 1;
	private const uint Mouse = 0, Keyboard = 1;
	private static readonly uint DeviceSize = (uint)Marshal.SizeOf<Device>();
	private static readonly uint HeaderSize = (uint)Marshal.SizeOf<Header>();
	private static readonly uint PacketSize = (uint)Marshal.SizeOf<Packet>();
	private bool listening;
	private MouseMotion motion;

	public void SetEnabled(bool enabled)
	{
		if (enabled == listening)
		{
			return;
		}
		nint target = enabled ? window.TryGetPlatformHandle()?.Handle ?? 0 : 0;
		uint flags = enabled ? InputSink : Remove;
		Device[] devices = [new(2, flags, target), new(6, flags, target)];
		if ((enabled && target == 0) || !RegisterRawInputDevices(devices, 2, DeviceSize))
		{
			AppLog.Write("feedback: keyboard/mouse registration failed");
			if (enabled)
			{
				return;
			}
		}
		listening = enabled;
		if (enabled)
		{
			Win32Properties.AddWndProcHookCallback(window, OnMessage);
		}
		else
		{
			Win32Properties.RemoveWndProcHookCallback(window, OnMessage);
			motion = default;
			SetActive(false);
		}
	}

	private nint OnMessage(nint hwnd, uint message, nint wParam, nint lParam, ref bool handled)
	{
		// Only background input. Clicking in our own window should not mute the controller tester.
		// Leave handled alone so the normal window procedure still runs.
		if (message != WmInput || wParam != 1)
		{
			return 0;
		}
		uint size = PacketSize;
		uint read = GetRawInputData(lParam, RidInput, out Packet packet, ref size, HeaderSize);
		if (read == uint.MaxValue || read < HeaderSize + 16 || packet.Header.Device == 0)
		{
			return 0;
		}
		Data data = packet.Data;
		if ((packet.Header.Type == Keyboard && (data.KeyFlags & 1) == 0) ||
			(packet.Header.Type == Mouse && read >= HeaderSize + 24 &&
				motion.Active(data.ButtonFlags, (data.MouseFlags & 1) != 0, data.X, data.Y, Environment.TickCount64)))
		{
			SetActive(true);
		}
		return 0;
	}

	private void SetActive(bool active)
	{
		for (int i = 0; i < hosts.Count; i++)
		{
			hosts[i].SetKeyboardMouseActive(active);
		}
	}

	internal struct MouseMotion
	{
		private int dx, dy, lastX, lastY;
		private bool havePosition;
		private long start;

		public bool Active(ushort buttons, bool absolute, int x, int y, long now)
		{
			// Left, right, middle and side button presses, vertical and horizontal wheels.
			if ((buttons & 0x0D55) != 0)
			{
				dx = dy = 0;
				return true;
			}
			if (absolute)
			{
				(int previousX, int previousY) = (lastX, lastY);
				lastX = x;
				lastY = y;
				if (!havePosition)
				{
					havePosition = true;
					return false;
				}
				x -= previousX;
				y -= previousY;
			}
			// Accumulate small deltas from high polling rate mice. Opposite jitter cancels.
			if (now - start > 40 || (dx == 0 && dy == 0))
			{
				dx = dy = 0;
				start = now;
			}
			dx += x;
			dy += y;
			if (Math.Abs((long)dx) + Math.Abs((long)dy) < 3)
			{
				return false;
			}
			dx = dy = 0;
			return true;
		}
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct Device(ushort usage, uint flags, nint target)
	{
		public ushort Page = 1;
		public ushort Usage = usage;
		public uint Flags = flags;
		public nint Target = target;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct Header
	{
		public uint Type, Size;
		public nint Device, WParam;
	}

	// RAWKEYBOARD and RAWMOUSE share the payload following the pointer-sized RAWINPUTHEADER.
	[StructLayout(LayoutKind.Explicit, Size = 24)]
	private struct Data
	{
		[FieldOffset(0)] public ushort MouseFlags;
		[FieldOffset(2)] public ushort KeyFlags;
		[FieldOffset(4)] public ushort ButtonFlags;
		[FieldOffset(12)] public int X;
		[FieldOffset(16)] public int Y;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct Packet
	{
		public Header Header;
		public Data Data;
	}

	[DllImport("user32.dll")]
	private static extern bool RegisterRawInputDevices([In] Device[] devices, uint count, uint size);

	[DllImport("user32.dll")]
	private static extern uint GetRawInputData(nint input, uint command, out Packet packet, ref uint size, uint headerSize);
}
