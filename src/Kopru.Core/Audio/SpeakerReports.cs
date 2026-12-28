// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using Kopru.Core.Protocol;

namespace Kopru.Core.Audio;

// EXPERIMENTAL, not verified on hardware (see docs/research/bt-audio.md). Speaker / headset-jack audio over Bluetooth
// goes in output report 0x36 (398 B), which carries the same stream-control (0x11) and haptics (0x12) sub-packets as
// report 0x32 plus one Opus frame (48 kHz stereo, CBR, 200 B) in sub-packet 0x13 (speaker) or 0x16 (headset jack).
// Once a Bluetooth haptics stream takes its first encoded speaker frame, it latches to 0x36 on the same 10.67 ms clock
// (carrying SilentOpusFrame when quiet). After 5 minutes of continuous speaker silence inside a quiet haptics gap
// (BluetoothSession.SpeakerLatchIdleReports / SpeakerUnlatchQuietHapticsReports), it steps back down to 0x32.
public static class SpeakerReports
{
	public const byte ReportId = 0x36;
	public const int Size = 398;
	public const int CrcOffset = Size - 4;

	public const byte SpeakerPacket = 0x13;
	public const byte HeadsetPacket = 0x16;

	public const int OpusFrameBytes = 200;
	public const int OpusHeaderOffset = BluetoothReports.HapticsSamplesOffset + BluetoothReports.HapticsFrames * 2;
	public const int OpusOffset = OpusHeaderOffset + 2;

	private static readonly Lazy<byte[]> silentOpusFrame = new(EncodeSilentOpusFrame);

	// Cached 200-byte silent Opus frame (480 zero stereo samples at SpeakerAudioSender.OpusBitrate), reused on quiet
	// 0x36 reports with zero per-tick allocation.
	public static ReadOnlySpan<byte> SilentOpusFrame => silentOpusFrame.Value;

	private static byte[] EncodeSilentOpusFrame()
	{
		using ConcentusOpusEncoder encoder = new(SpeakerAudioSender.OpusBitrate);
		byte[] packet = new byte[OpusFrameBytes];
		encoder.Encode(new short[SpeakerAudioSender.FrameSamples * 2], packet);
		return packet;
	}

	// bufferDepth: the haptics-only (0x32) depth; the report carries BluetoothReports.SpeakerDepth of it in all five slots.
	public static void Build(ReadOnlySpan<sbyte> left, ReadOnlySpan<sbyte> right, ReadOnlySpan<byte> opus, bool headset,
		byte sequence, byte counter, byte bufferDepth, Span<byte> report)
	{
		if (opus.Length != OpusFrameBytes)
		{
			throw new ArgumentException($"need an Opus frame of {OpusFrameBytes} bytes", nameof(opus));
		}
		if (report.Length < Size)
		{
			throw new ArgumentException($"need at least {Size} bytes", nameof(report));
		}
		// Bytes 0..76 follow report 0x32 built with the speaker depth (all five buffer length slots, bytes 5..9: zeros in
		// 5..8 starve the controller's audio jitter buffer, heard as crackling and static; PR #29).
		Span<byte> haptics = stackalloc byte[BluetoothReports.HapticsSize];
		BluetoothReports.BuildHaptics(left, right, sequence, counter, BluetoothReports.SpeakerDepth(bufferDepth), haptics);
		report.Clear();
		haptics[..OpusHeaderOffset].CopyTo(report);
		report[0] = ReportId;
		report[OpusHeaderOffset] = (byte)(0x80 | (headset ? HeadsetPacket : SpeakerPacket));
		report[OpusHeaderOffset + 1] = OpusFrameBytes;
		opus.CopyTo(report[OpusOffset..]);
		BinaryPrimitives.WriteUInt32LittleEndian(report[CrcOffset..], Crc.Compute(Crc.OutputSeed, report[..CrcOffset]));
	}
}

// Audio fields of the 47-byte output block (offsets and bits per public DualSense output report documentation).
public static class AudioOutput
{
	public const int HeadphoneVolume = 4;
	public const int SpeakerVolume = 5;
	public const int MicVolume = 6;
	public const int AudioControl = 7;
	public const int AudioControl2 = 37;

	// Flag0
	public const byte HeadphoneVolumeEnable = 0x10; // uncertain: not consistently documented in public output report notes
	public const byte SpeakerVolumeEnable = 0x20;
	public const byte MicVolumeEnable = 0x40;
	public const byte AudioControlEnable = 0x80;

	// Flag1
	public const byte AudioControl2Enable = 0x80;

	public const byte PathMask = 0x30;
	public const byte PathHeadphones = 0x00; // L+R to the jack, speaker muted
	public const byte PathSpeaker = 0x30;    // right channel to the speaker
	public const byte PreampMask = 0x07;

	public const byte MaxHeadphoneVolume = 0x7F;
	// Public DualSense output report documentation notes the speaker reacting in about 0x3D..0x64 (0x64 with preamp 2).
	public const byte MinSpeakerVolume = 0x3D;
	public const byte MaxSpeakerVolume = 0x64;
	public const byte DefaultPreamp = 2;

	// The preamp the session sends with the user's volume. Diagnostic: KOPRU_SPEAKER_PREAMP (0..7) replaces
	// DefaultPreamp, for listening tests (higher may be louder; whether it adds hiss or distortion is not measured).
	public static readonly byte Preamp =
		byte.TryParse(Environment.GetEnvironmentVariable("KOPRU_SPEAKER_PREAMP"), System.Globalization.NumberStyles.Integer,
			System.Globalization.CultureInfo.InvariantCulture, out byte p) && p <= PreampMask ? p : DefaultPreamp;

	// volume: 0..1 of the usable range for the chosen output; 0 mutes.
	public static void SetRoute(Span<byte> block, bool headset, double volume, byte preamp = DefaultPreamp)
	{
		volume = Math.Clamp(volume, 0, 1);
		block[OutputBlock.Flag0] |= AudioControlEnable | SpeakerVolumeEnable | HeadphoneVolumeEnable;
		block[OutputBlock.Flag1] |= AudioControl2Enable;
		block[AudioControl] = (byte)((block[AudioControl] & ~PathMask) | (headset ? PathHeadphones : PathSpeaker));
		block[AudioControl2] = (byte)((block[AudioControl2] & ~PreampMask) | (preamp & PreampMask));
		block[HeadphoneVolume] = headset ? (byte)Math.Round(volume * MaxHeadphoneVolume) : (byte)0;
		block[SpeakerVolume] = headset || volume == 0 ? (byte)0
			: (byte)Math.Round(MinSpeakerVolume + volume * (MaxSpeakerVolume - MinSpeakerVolume));
	}

	// Speaker and jack silent, audio fields back to "not set".
	public static void Clear(Span<byte> block)
	{
		block[OutputBlock.Flag0] &= unchecked((byte)~(AudioControlEnable | SpeakerVolumeEnable | HeadphoneVolumeEnable));
		block[OutputBlock.Flag1] &= unchecked((byte)~AudioControl2Enable);
		block[HeadphoneVolume] = block[SpeakerVolume] = block[AudioControl] = block[AudioControl2] = 0;
	}

	// Status byte 1 of the 63-byte input body (body[53]): bit 0 headphones, bit 1 microphone.
	public const int StatusPlugged = 53;

	public static bool HeadphonesPlugged(ReadOnlySpan<byte> body) => body.Length > StatusPlugged && (body[StatusPlugged] & 0x01) != 0;

	public static bool MicrophonePlugged(ReadOnlySpan<byte> body) => body.Length > StatusPlugged && (body[StatusPlugged] & 0x02) != 0;

	// The jack line for the log: what the controller reports in its jack (headphones bit 0, microphone bit 1).
	public static string JackDescription(bool headphones, bool microphone) =>
		$"jack: headphones {(headphones ? "in" : "out")}, microphone {(microphone ? "in" : "out")}";
}
