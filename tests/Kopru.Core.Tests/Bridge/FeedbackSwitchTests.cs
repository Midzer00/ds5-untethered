// SPDX-License-Identifier: GPL-3.0-or-later
using Kopru.Core.Bluetooth;
using Kopru.Core.Bridge;
using Kopru.Core.Hid;
using Kopru.Core.Protocol;

namespace Kopru.Core.Tests;

public class FeedbackSwitchTests
{
	[Fact]
	public void RestingPadIgnoresDriftMotionAndSequence()
	{
		byte[] body = RemovableLink.Input(0x08)[2..];
		body[0] -= InputActivity.StickTolerance;
		body[3] += InputActivity.StickTolerance;
		body[4] = 2;
		body[6] = body[15] = body[27] = 255;
		Assert.False(InputActivity.Engaged(body));
		body[3]++;
		Assert.True(InputActivity.Engaged(body));
	}

	[Theory]
	[InlineData(4, 4)]
	[InlineData(5, 100)]
	[InlineData(7, 0)]
	[InlineData(7, 0x28)]
	[InlineData(8, 1)]
	[InlineData(9, 2)]
	public void HeldControlTakesPriority(int offset, int value)
	{
		byte[] body = RemovableLink.Input(0x08)[2..];
		body[offset] = (byte)value;
		Assert.True(InputActivity.Engaged(body));
		Assert.True(InputActivity.Engaged(body));
	}

	[Theory]
	[InlineData(Transport.Bluetooth, 3)]
	[InlineData(Transport.Usb, 1)]
	public void StopsBothSidesOnce_ThenRestoresLatestPartialOutput(Transport transport, int offset)
	{
		FakeLink link = new(transport);
		using BluetoothSession session = new(link);
		byte[] right = TriggerEffects.Feedback(1, 4), left = TriggerEffects.Weapon(2, 7, 6);
		session.UpdateOutput(b => OutputBlock.SetTriggers(b, right, left));
		session.SetClassicRumble(50, 80);
		session.SetFeedbackPaused(true);
		byte[] stopped = link.Writes.Last()[offset..];
		Assert.Equal(0, stopped[OutputBlock.MotorLeft]);
		Assert.Equal(0, stopped[OutputBlock.MotorRight]);
		Assert.Equal(TriggerEffects.Off(), stopped[OutputBlock.RightTrigger..(OutputBlock.RightTrigger + TriggerEffects.Size)]);
		Assert.Equal(TriggerEffects.Off(), stopped[OutputBlock.LeftTrigger..(OutputBlock.LeftTrigger + TriggerEffects.Size)]);
		int writes = link.Writes.Count;
		session.SetFeedbackPaused(true);
		Assert.Equal(writes, link.Writes.Count);

		byte[] newer = TriggerEffects.Vibration(2, 4, 50);
		session.SetClassicRumble(21, 42);
		session.UpdateOutput(b =>
		{
			Array.Clear(b);
			b[OutputBlock.Flag0] = OutputBlock.LeftTriggerEffect;
			newer.CopyTo(b, OutputBlock.LeftTrigger);
			OutputBlock.SetLightbar(b, 123, 0, 0);
		});
		byte[] muted = link.Writes.Last()[offset..];
		Assert.Equal(123, muted[OutputBlock.Red]);
		Assert.Equal(0, muted[OutputBlock.MotorLeft]);
		Assert.Equal(TriggerEffects.Off(), muted[OutputBlock.LeftTrigger..(OutputBlock.LeftTrigger + TriggerEffects.Size)]);
		session.SetFeedbackPaused(false);
		byte[] resumed = link.Writes.Last()[offset..];
		Assert.Equal(21, resumed[OutputBlock.MotorLeft]);
		Assert.Equal(42, resumed[OutputBlock.MotorRight]);
		Assert.Equal(right, resumed[OutputBlock.RightTrigger..(OutputBlock.RightTrigger + TriggerEffects.Size)]);
		Assert.Equal(newer, resumed[OutputBlock.LeftTrigger..(OutputBlock.LeftTrigger + TriggerEffects.Size)]);
	}

	[Fact]
	public void MutedAudioAndQueuedHitsNeverReplay()
	{
		using BluetoothSession session = new(new FakeLink());
		sbyte[] left = new sbyte[1], right = new sbyte[1];
		session.Haptics.Push(100, 100);
		session.SetFeedbackPaused(true);
		session.Haptics.Push(60, 70);
		Assert.False(session.Haptics.Take(left, right));
		Assert.Equal(0, left[0]);
		Assert.Equal(0, right[0]);
		session.Haptics.Push(80, 90);
		session.SetFeedbackPaused(false);
		session.Haptics.Push(20, 30);
		Assert.True(session.Haptics.Take(left, right));
		Assert.Equal(20, left[0]);
		Assert.Equal(30, right[0]);
	}
}
