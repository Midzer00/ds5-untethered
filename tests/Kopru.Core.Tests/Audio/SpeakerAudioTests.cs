// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using Kopru.Core.Audio;
using Kopru.Core.Bluetooth;
using Kopru.Core.Hid;
using Kopru.Core.Protocol;
using Xunit;

namespace Kopru.Core.Tests;

internal sealed class FakeOpusEncoder : IOpusEncoder
{
	private readonly object gate = new();

	public List<short[]> Frames { get; } = [];

	public short[][] Snapshot()
	{
		lock (gate)
		{
			return Frames.ToArray();
		}
	}

	public int Encode(ReadOnlySpan<short> pcm, Span<byte> output)
	{
		lock (gate)
		{
			Frames.Add(pcm.ToArray());
		}
		output.Fill(0xAB);
		return output.Length;
	}

	public void Dispose()
	{
	}
}

[Collection("AppLog")]
public class SpeakerAudioTests
{
	// The built-in speaker's level for a mono mix of `level` (SpeakerAudioSender.SpeakerGain).
	internal static int Speaker(double level) => (int)Math.Round(level * SpeakerAudioSender.SpeakerGain);

	private static byte[] FourChannel(int frames, Func<int, (short L, short R, short H)> sample)
	{
		byte[] audio = new byte[frames * 8];
		for (int i = 0; i < frames; i++)
		{
			(short l, short r, short h) = sample(i);
			BinaryPrimitives.WriteInt16LittleEndian(audio.AsSpan(i * 8), l);
			BinaryPrimitives.WriteInt16LittleEndian(audio.AsSpan(i * 8 + 2), r);
			BinaryPrimitives.WriteInt16LittleEndian(audio.AsSpan(i * 8 + 4), h);
			BinaryPrimitives.WriteInt16LittleEndian(audio.AsSpan(i * 8 + 6), h);
		}
		return audio;
	}

	[Fact]
	public void SpeakerReportKeepsTheHapticsLayoutAndAddsOpus()
	{
		sbyte[] left = Enumerable.Range(0, 32).Select(i => (sbyte)i).ToArray();
		sbyte[] right = Enumerable.Range(0, 32).Select(i => (sbyte)-i).ToArray();
		byte[] opus = Enumerable.Range(0, 200).Select(i => (byte)i).ToArray();
		byte[] report = new byte[547];
		SpeakerReports.Build(left, right, opus, headset: false, sequence: 5, counter: 9, bufferDepth: 0x20, report);
		byte[] haptics = new byte[142];
		// The 0x32 layout with the speaker depth in all five buffer length slots (the haptics-only 0x20 is raised).
		BluetoothReports.BuildHaptics(left, right, 5, 9, BluetoothReports.SpeakerBufferDepth, haptics);

		Assert.Equal(0x36, report[0]);
		Assert.Equal(haptics.AsSpan(1, 76).ToArray(), report.AsSpan(1, 76).ToArray());
		Assert.All(report[5..10], b => Assert.Equal(BluetoothReports.SpeakerBufferDepth, b));
		Assert.Equal(0x93, report[77]);
		Assert.Equal(200, report[78]);
		Assert.Equal(opus, report.AsSpan(79, 200).ToArray());
		Assert.Equal(Crc.Compute(Crc.OutputSeed, report.AsSpan(0, 394)), BinaryPrimitives.ReadUInt32LittleEndian(report.AsSpan(394)));
		Assert.All(report.AsSpan(398).ToArray(), b => Assert.Equal(0, b));

		SpeakerReports.Build(left, right, opus, headset: true, 5, 9, 0x20, report);
		Assert.Equal(0x96, report[77]);
	}

	[Fact]
	public void SpeakerReportRejectsWrongSizes()
	{
		sbyte[] side = new sbyte[32];
		Assert.Throws<ArgumentException>(() => SpeakerReports.Build(side, side, new byte[199], false, 0, 0, 0x20, new byte[398]));
		Assert.Throws<ArgumentException>(() => SpeakerReports.Build(side, side, new byte[200], false, 0, 0, 0x20, new byte[397]));
	}

	[Fact]
	public void RouteSetsSpeakerOrHeadphones()
	{
		byte[] block = new byte[OutputBlock.Size];
		AudioOutput.SetRoute(block, headset: false, volume: 1);
		Assert.Equal(0xB0, block[0] & 0xB0);
		Assert.Equal(0x80, block[1] & 0x80);
		Assert.Equal(0x30, block[AudioOutput.AudioControl]);
		Assert.Equal(2, block[AudioOutput.AudioControl2]);
		Assert.Equal(0x64, block[AudioOutput.SpeakerVolume]);
		Assert.Equal(0, block[AudioOutput.HeadphoneVolume]);

		AudioOutput.SetRoute(block, headset: true, volume: 1);
		Assert.Equal(0, block[AudioOutput.AudioControl]);
		Assert.Equal(0x7F, block[AudioOutput.HeadphoneVolume]);
		Assert.Equal(0, block[AudioOutput.SpeakerVolume]);

		AudioOutput.SetRoute(block, headset: false, volume: 0);
		Assert.Equal(0, block[AudioOutput.SpeakerVolume]);

		AudioOutput.Clear(block);
		Assert.All(block, b => Assert.Equal(0, b));
	}

	[Fact]
	public void HeadphoneBitIsReadFromStatusByteOne()
	{
		byte[] body = new byte[63];
		Assert.False(AudioOutput.HeadphonesPlugged(body));
		body[53] = 0x02; // microphone only
		Assert.False(AudioOutput.HeadphonesPlugged(body));
		body[53] = 0x03;
		Assert.True(AudioOutput.HeadphonesPlugged(body));
	}

	[Fact]
	public void ResamplerTurns512SamplesInto480()
	{
		StereoResampler resampler = new(48000, 45000);
		int outputs = 0;
		for (int i = 0; i < 512 * 100; i++)
		{
			resampler.Process(1000, -1000, (_, _) => outputs++);
		}
		Assert.InRange(outputs, 480 * 100 - 1, 480 * 100 + 1);
	}

	[Fact]
	public void ResamplerKeepsLevelAndFrequency()
	{
		StereoResampler resampler = new(48000, 45000);
		List<short> output = [];
		for (int i = 0; i < 48000; i++)
		{
			short v = (short)Math.Round(10000 * Math.Sin(2 * Math.PI * 1000 * i / 48000.0));
			resampler.Process(v, v, (l, _) => output.Add((short)MathF.Round(l)));
		}
		// 1 kHz at 48 kHz in -> the same 1 000 cycles in one second of 45 kHz output (counted past the first 100 samples:
		// the band-limited start of the tone rings around zero for a few samples).
		int crossings = 0;
		for (int i = 101; i < output.Count; i++)
		{
			if (output[i - 1] < 0 && output[i] >= 0)
			{
				crossings++;
			}
		}
		Assert.InRange(crossings, 995, 1000);
		Assert.InRange(output.Max(), (short)9900, (short)10000);
	}

	[Fact]
	public void LimiterComesAfterTheResampler_SoItsOvershootStaysUnderTheCeiling()
	{
		// A full-scale square wave: the band-limited resampler overshoots its steps (Gibbs) past full scale, which only a
		// limiter placed after it can keep under the ceiling (one before it would let ~9 % overshoot through). Was the
		// tanh soft-clip's ceiling (27850, -1.4 dBFS); now the limiter's -1.5 dBFS (27570), reached but never passed.
		FakeOpusEncoder encoder = new();
		using SpeakerAudioSender sender = new(encoder) { Headset = true };
		byte[] opus = new byte[200];
		sender.Push(FourChannel(9600, i => (i / 24 % 2 == 0 ? (short)32767 : (short)-32767, (short)32767, 0)));
		int peak = 0;
		while (sender.TakeFrame(opus))
		{
			peak = Math.Max(peak, encoder.Frames[^1].Max(s => Math.Abs((int)s)));
		}
		Assert.InRange(peak, 27000, (int)PeakLimiter.Ceiling + 1);
	}

	[Fact]
	public void SenderMixesToMonoForTheSpeakerAndKeepsStereoForHeadphones()
	{
		FakeOpusEncoder encoder = new();
		using SpeakerAudioSender sender = new(encoder);
		byte[] opus = new byte[200];
		Assert.False(sender.TakeFrame(opus));

		sender.Push(FourChannel(2800, _ => (2000, 0, 500))); // past the prefill
		Assert.True(sender.TakeFrame(opus));
		Assert.All(opus, b => Assert.Equal(0xAB, b));
		short[] frame = encoder.Frames[^1];
		Assert.Equal(960, frame.Length);
		Assert.Equal(0, frame[0]); // fades in on cold start; 400 is past the fade and the resampler's band-limited start
		// (2000 + 0) / 2, times the speaker gain.
		Assert.InRange(frame[400], Speaker(1000) - 1, Speaker(1000) + 1);
		Assert.Equal(frame[400], frame[401]);

		sender.Headset = true;
		sender.Push(FourChannel(2048, _ => (2000, -2000, 500)));
		while (sender.Buffered > 480)
		{
			sender.TakeFrame(opus);
		}
		sender.TakeFrame(opus);
		frame = encoder.Frames[^1];
		Assert.Equal(2000, frame[0]);
		Assert.Equal(-2000, frame[1]);
	}

	[Fact]
	public void SenderAcceptsAnyChunkingAndDropsOldAudio()
	{
		using SpeakerAudioSender sender = new(new FakeOpusEncoder());
		byte[] audio = FourChannel(512, _ => (100, 100, 0));
		for (int i = 0; i < audio.Length; i += 3)
		{
			sender.Push(audio.AsSpan(i, Math.Min(3, audio.Length - i)));
		}
		// 512 in -> 480 resampled, less the limiter's delay line (its last 2.8 ms come out with the next audio, or when the
		// game stops sending).
		Assert.InRange(sender.Buffered, 479 - PeakLimiter.Delay, 481 - PeakLimiter.Delay);
		sender.Push(FourChannel(48000, _ => (1, 1, 0)));
		Assert.Equal(SpeakerAudioSender.MaxBufferedSamples, sender.Buffered);
	}

	[Fact]
	public void SenderWaitsForThePrefill_WhileTheGameKeepsSending()
	{
		using SpeakerAudioSender sender = new(new FakeOpusEncoder());
		byte[] opus = new byte[200];
		for (int i = 0; i < 5; i++)
		{
			sender.Push(FourChannel(480, _ => (3000, 3000, 0))); // 450 samples a time: 2250 is still under the prefill
			Assert.False(sender.TakeFrame(opus));
		}
		sender.Push(FourChannel(480, _ => (3000, 3000, 0))); // 2700 samples
		Assert.True(sender.TakeFrame(opus));
		Assert.Equal(0, sender.Underruns);
	}

	[Fact]
	public void SenderPlaysAShortSoundOnceTheGameStopsSending()
	{
		FakeOpusEncoder encoder = new();
		using SpeakerAudioSender sender = new(encoder);
		byte[] opus = new byte[200];
		sender.Push(FourChannel(300, _ => (3000, 3000, 0))); // ~281 samples, never reaches the prefill
		for (int i = 0; i < SpeakerAudioSender.StoppedAfterTakes; i++)
		{
			Assert.False(sender.TakeFrame(opus)); // a late USB burst is waited for
		}
		Assert.True(sender.TakeFrame(opus)); // nothing new arrived for a while: the sound goes out, faded and padded at its end
		Assert.Equal(0, encoder.Frames[^1][0]); // cold-start fade-in
		Assert.InRange(encoder.Frames[^1][280], Speaker(3000) - 1, Speaker(3000) + 1); // full level (with the speaker gain): past the fade-in and the resampler's start, before the fade-out
		Assert.Equal(0, encoder.Frames[^1][^1]);
		Assert.False(sender.TakeFrame(opus));
		Assert.Equal(0, sender.Underruns); // the end of a sound is not an underrun
	}

	// The game's audio in 10 ms USB chunks (480 frames -> 450 samples), the reports every 10.67 ms at any phase: with the
	// prefill no frame runs dry mid-sound. Before, a frame went out (padded with silence) whenever anything was buffered,
	// several gaps a second (the crackle).
	[Theory]
	[InlineData(0.0)]
	[InlineData(2.5)]
	[InlineData(5.0)]
	[InlineData(7.5)]
	[InlineData(9.9)]
	public void SenderDoesNotRunDryMidSound_With10MsChunks(double phaseMs)
	{
		FakeOpusEncoder encoder = new();
		using SpeakerAudioSender sender = new(encoder);
		byte[] opus = new byte[200];
		byte[] chunk = FourChannel(480, _ => (3000, 3000, 0));
		const double ReportMs = 32.0 / 3;
		double nextChunk = 0, nextReport = phaseMs;
		int frames = 0;
		while (nextChunk < 2000)
		{
			if (nextChunk <= nextReport)
			{
				sender.Push(chunk);
				nextChunk += 10;
			}
			else
			{
				frames += sender.TakeFrame(opus) ? 1 : 0;
				nextReport += ReportMs;
			}
		}
		Assert.Equal(0, sender.Underruns);
		Assert.True(frames > 175);
		// No sample of silence inside the sound: every frame sent while the game was sending is full (the resampler's first
		// output samples come out of its silent history: half its taps, plus the kernel's own ramp).
		Assert.All(encoder.Frames.Select((f, i) => i == 0 ? f.Skip(2 * StereoResampler.Taps) : f), f => Assert.DoesNotContain((short)0, f));
	}

	[Fact]
	public void SenderCountsUnderrunsAndDroppedSamples()
	{
		using SpeakerAudioSender sender = new(new FakeOpusEncoder());
		byte[] opus = new byte[200];
		sender.Push(FourChannel(2800, _ => (3000, 3000, 0)));
		Assert.True(sender.TakeFrame(opus));
		// The game still sends, but too little: the buffer runs dry.
		for (int i = 0; i < 9 && sender.Underruns == 0; i++)
		{
			sender.Push(FourChannel(48, _ => (3000, 3000, 0)));
			sender.TakeFrame(opus);
		}
		Assert.Equal(1, sender.Underruns); // counted when audio arrived after the dry frame
		Assert.Equal(0, sender.DroppedSamples);
		sender.Push(FourChannel(12000, _ => (1, 1, 0))); // ~11 000 samples into a buffer of MaxBufferedSamples
		Assert.Equal(SpeakerAudioSender.MaxBufferedSamples, sender.Buffered);
		Assert.InRange(sender.DroppedSamples, 1000L, 2000L);
	}

	[Fact]
	public void SessionInterleavesSpeakerWithHaptics()
	{
		FakeLink link = new();
		using BluetoothSession session = new(link);
		FakeOpusEncoder encoder = new();
		session.Speaker = new SpeakerAudioSender(encoder) { Volume = 1 };
		byte[] route = link.Writes.Last();
		Assert.Equal(0x31, route[0]);
		Assert.Equal(0x30, route[3 + AudioOutput.AudioControl]);
		Assert.Equal(0x64, route[3 + AudioOutput.SpeakerVolume]);

		for (int i = 0; i < 64; i++)
		{
			session.Haptics.Push(50, 50);
		}
		session.PushSpeakerAudio(FourChannel(2800, _ => (3000, 3000, 0))); // ~2625 samples (past the prefill): six Opus frames
		SpinWait.SpinUntil(() => link.Writes.Count(w => w[0] == SpeakerReports.ReportId) >= 8, 3000);

		List<byte[]> stream = link.Writes.Where(w => w[0] is 0x32 or 0x36).ToList();
		Assert.True(stream.Count >= 8);
		// First the six frames of speech (with haptics inside), then quiet 0x36 filler reports; the counter runs on and
		// the stream never switches down to 0x32.
		Assert.All(stream, w =>
		{
			Assert.Equal(SpeakerReports.ReportId, w[0]);
			Assert.All(w[5..10], b => Assert.Equal(BluetoothReports.SpeakerBufferDepth, b));
			Assert.Equal(547, w.Length);
		});
		for (int i = 0; i < 6; i++)
		{
			Assert.All(stream[i].AsSpan(SpeakerReports.OpusOffset, SpeakerReports.OpusFrameBytes).ToArray(), b => Assert.Equal(0xAB, b));
		}
		Assert.Equal(SpeakerReports.SilentOpusFrame.ToArray(), stream[6].AsSpan(SpeakerReports.OpusOffset, SpeakerReports.OpusFrameBytes).ToArray());
		Assert.True((sbyte)stream[0][13] > 0); // the mixer's haptics are inside the speaker report
		Assert.Equal(stream[0][10] + 1, stream[1][10]);
		Assert.Equal(stream[5][10] + 1, stream[6][10]);
		Assert.Equal(Crc.Compute(Crc.OutputSeed, stream[0].AsSpan(0, 394)), BinaryPrimitives.ReadUInt32LittleEndian(stream[0].AsSpan(394)));
		Assert.Equal(Crc.Compute(Crc.OutputSeed, stream[6].AsSpan(0, 394)), BinaryPrimitives.ReadUInt32LittleEndian(stream[6].AsSpan(394)));
		Assert.Equal(6, session.SpeakerReports);
	}

	[Fact]
	public void SilentOpusFrame_IsValid200ByteSilence_AndAllocatesNothing()
	{
		byte[] silent = SpeakerReports.SilentOpusFrame.ToArray();
		Assert.Equal(SpeakerReports.OpusFrameBytes, silent.Length);
#pragma warning disable CS0618
		Concentus.Structs.OpusDecoder decoder = new(SpeakerAudioSender.OpusRate, 2);
#pragma warning restore CS0618
		short[] decoded = new short[SpeakerAudioSender.FrameSamples * 2];
		Assert.Equal(SpeakerAudioSender.FrameSamples, decoder.Decode(silent, decoded, SpeakerAudioSender.FrameSamples, false));
		Assert.All(decoded, s => Assert.Equal(0, s));

		long before = GC.GetAllocatedBytesForCurrentThread();
		int total = 0;
		for (int i = 0; i < 100; i++)
		{
			total += SpeakerReports.SilentOpusFrame.Length;
		}
		long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
		Assert.Equal(100 * SpeakerReports.OpusFrameBytes, total);
		Assert.Equal(0, allocated);
	}

	private static bool HasSilentFillerAfterEncoded(FakeLink link, byte[] silentOpus)
	{
		byte[][] writes = link.Writes.ToArray();
		int lastEncoded = Array.FindLastIndex(writes, w => w[0] == SpeakerReports.ReportId && w[SpeakerReports.OpusOffset] == 0xAB);
		return lastEncoded >= 0 && Array.FindIndex(writes, lastEncoded + 1,
			w => w[0] == SpeakerReports.ReportId && w.AsSpan(SpeakerReports.OpusOffset, SpeakerReports.OpusFrameBytes).SequenceEqual(silentOpus)) >= 0;
	}

	[Fact]
	public void SessionWithSpeaker_UpgradesFrom0x32ToLatched0x36_OnFirstSpeakerFrame()
	{
		FakeLink link = new();
		using BluetoothSession session = new(link);
		FakeOpusEncoder encoder = new();
		session.Speaker = new SpeakerAudioSender(encoder) { Volume = 1 };
		byte[] silentOpus = SpeakerReports.SilentOpusFrame.ToArray();

		// Haptics active while speaker is quiet: stays on 0x32 at DefaultBufferDepth (0x20) with no 0x36 reports.
		for (int i = 0; i < 64; i++)
		{
			session.Haptics.Push(40, -40);
		}
		session.WakeHaptics();
		Assert.True(SpinWait.SpinUntil(() => link.Writes.Count(w => w[0] == BluetoothReports.HapticsId) >= 3, 3000));
		int quietPrefix = link.Writes.Count(w => w[0] is 0x32 or 0x36);
		Assert.Equal(0, session.SpeakerReports);
		Assert.DoesNotContain(link.Writes, w => w[0] == SpeakerReports.ReportId);

		// First real speaker frame latches to 0x36(0x50) and stays latched with SilentOpusFrame after draining.
		session.PushSpeakerAudio(FourChannel(2800, _ => (3000, 3000, 0)));
		Assert.True(SpinWait.SpinUntil(() => session.SpeakerReports >= 6 && session.Speaker.Buffered == 0, 3000));
		Assert.True(SpinWait.SpinUntil(() => HasSilentFillerAfterEncoded(link, silentOpus), 3000));

		Assert.Equal(1, session.HapticsStreams);
		List<byte[]> stream = link.Writes.Where(w => w[0] is 0x32 or 0x36).ToList();
		int firstSpeaker = stream.FindIndex(w => w[0] == SpeakerReports.ReportId);
		Assert.True(firstSpeaker >= quietPrefix);
		Assert.All(stream.Take(firstSpeaker), w =>
		{
			Assert.Equal(BluetoothReports.HapticsId, w[0]);
			Assert.All(w[5..10], b => Assert.Equal(BluetoothReports.DefaultBufferDepth, b));
			Assert.All(w.AsSpan(BluetoothReports.HapticsSize).ToArray(), b => Assert.Equal(0, b));
		});
		Assert.All(stream.Skip(firstSpeaker), w =>
		{
			Assert.Equal(SpeakerReports.ReportId, w[0]);
			Assert.All(w[5..10], b => Assert.Equal(BluetoothReports.SpeakerBufferDepth, b));
		});
		Assert.All(stream[firstSpeaker].AsSpan(SpeakerReports.OpusOffset, SpeakerReports.OpusFrameBytes).ToArray(), b => Assert.Equal(0xAB, b));
		Assert.Equal(silentOpus, stream[^1].AsSpan(SpeakerReports.OpusOffset, SpeakerReports.OpusFrameBytes).ToArray());
		for (int i = 1; i < stream.Count; i++)
		{
			Assert.Equal(unchecked((byte)(stream[i - 1][10] + 1)), stream[i][10]);
		}
		Assert.Equal(6, session.SpeakerReports);
	}

	[Fact]
	public void SessionWithoutSpeaker_HapticsOnly_Stays0x32AtDefaultDepth()
	{
		FakeLink link = new();
		RecordingWait wait = new();
		using BluetoothSession session = new(link) { PreciseWaitFactory = () => wait };
		for (int i = 0; i < 64; i++)
		{
			session.Haptics.Push(40, -40);
		}
		session.WakeHaptics();
		Assert.True(SpinWait.SpinUntil(() => session.HapticsStreams == 1 && !session.IsHapticsStreaming, 3000));

		List<byte[]> stream = link.Writes.Where(w => w[0] is 0x32 or 0x36).ToList();
		Assert.Equal(2 + BluetoothSession.SilentReportsBeforeStop, stream.Count);
		Assert.All(stream, w =>
		{
			Assert.Equal(BluetoothReports.HapticsId, w[0]);
			Assert.All(w[5..10], b => Assert.Equal(BluetoothReports.DefaultBufferDepth, b));
		});
	}

	[Fact]
	public void SessionWithSpeaker_SilentSpeaker_Stays0x32AtDefaultDepth_AndStopsCleanlyWhenIdle()
	{
		FakeLink link = new();
		RecordingWait wait = new();
		using BluetoothSession session = new(link)
		{
			PreciseWaitFactory = () => wait,
			Speaker = new SpeakerAudioSender(new FakeOpusEncoder())
		};

		// Attaching a silent speaker does not start an idle stream.
		session.WakeHaptics();
		Assert.False(session.IsHapticsStreaming);
		Assert.Equal(0, session.HapticsStreams);

		// A haptics burst starts the stream, stays on 0x32(0x20), never sends 0x36, and stops after the normal silent tail.
		for (int i = 0; i < 64; i++)
		{
			session.Haptics.Push(40, -40);
		}
		session.WakeHaptics();
		Assert.True(SpinWait.SpinUntil(() => session.HapticsStreams == 1 && !session.IsHapticsStreaming, 3000));

		List<byte[]> stream = link.Writes.Where(w => w[0] is 0x32 or 0x36).ToList();
		Assert.Equal(2 + BluetoothSession.SilentReportsBeforeStop, stream.Count);
		Assert.Equal(0, session.SpeakerReports);
		Assert.All(stream, w =>
		{
			Assert.Equal(BluetoothReports.HapticsId, w[0]);
			Assert.All(w[5..10], b => Assert.Equal(BluetoothReports.DefaultBufferDepth, b));
			Assert.Equal(Crc.Compute(Crc.OutputSeed, w.AsSpan(0, BluetoothReports.HapticsSize - 4)),
				BinaryPrimitives.ReadUInt32LittleEndian(w.AsSpan(BluetoothReports.HapticsSize - 4)));
		});
	}

	[Fact]
	public void SessionWithSpeaker_StreamStopAndRestart_ResetsLatchBackTo0x32()
	{
		FakeLink link = new();
		RecordingWait wait = new();
		using BluetoothSession session = new(link)
		{
			PreciseWaitFactory = () => wait,
			Speaker = new SpeakerAudioSender(new FakeOpusEncoder())
		};

		// Stream 1: speaker audio latches 0x36(0x50) through the idle tail.
		session.PushSpeakerAudio(FourChannel(2800, _ => (3000, 3000, 0)));
		Assert.True(SpinWait.SpinUntil(() => session.HapticsStreams == 1 && !session.IsHapticsStreaming, 3000));
		List<byte[]> stream1 = link.Writes.Where(w => w[0] is 0x32 or 0x36).ToList();
		Assert.Equal(6 + BluetoothSession.SilentReportsBeforeStop, stream1.Count);
		Assert.All(stream1, w => Assert.Equal(SpeakerReports.ReportId, w[0]));
		Assert.Equal(6, session.SpeakerReports);

		// Stream 2: haptics only returns to 0x32(0x20) with no 0x36 reports.
		int afterStream1 = link.Writes.Count;
		for (int i = 0; i < 64; i++)
		{
			session.Haptics.Push(40, -40);
		}
		session.WakeHaptics();
		Assert.True(SpinWait.SpinUntil(() => session.HapticsStreams == 2 && !session.IsHapticsStreaming, 3000));
		List<byte[]> stream2 = link.Writes.Skip(afterStream1).Where(w => w[0] is 0x32 or 0x36).ToList();
		Assert.Equal(2 + BluetoothSession.SilentReportsBeforeStop, stream2.Count);
		Assert.All(stream2, w =>
		{
			Assert.Equal(BluetoothReports.HapticsId, w[0]);
			Assert.All(w[5..10], b => Assert.Equal(BluetoothReports.DefaultBufferDepth, b));
		});
		Assert.Equal(6, session.SpeakerReports);

		// Stream 3: speaker audio latches 0x36(0x50) again.
		int afterStream2 = link.Writes.Count;
		session.PushSpeakerAudio(FourChannel(2800, _ => (3000, 3000, 0)));
		Assert.True(SpinWait.SpinUntil(() => session.HapticsStreams == 3 && !session.IsHapticsStreaming, 3000));
		List<byte[]> stream3 = link.Writes.Skip(afterStream2).Where(w => w[0] is 0x32 or 0x36).ToList();
		Assert.Equal(6 + BluetoothSession.SilentReportsBeforeStop, stream3.Count);
		Assert.All(stream3, w => Assert.Equal(SpeakerReports.ReportId, w[0]));
		Assert.Equal(12, session.SpeakerReports);
	}

	[Fact]
	public void SessionWithSpeaker_DetachingSpeakerMidStream_ResetsLatchTo0x32()
	{
		FakeLink link = new();
		using BluetoothSession session = new(link) { Speaker = new SpeakerAudioSender(new FakeOpusEncoder()) };
		byte[] silentOpus = SpeakerReports.SilentOpusFrame.ToArray();
		session.MicStreamEnabled = true;

		session.PushSpeakerAudio(FourChannel(2800, _ => (3000, 3000, 0)));
		Assert.True(SpinWait.SpinUntil(() => HasSilentFillerAfterEncoded(link, silentOpus), 3000));

		int atDetach = link.Writes.Count;
		session.Speaker = null;
		Assert.True(SpinWait.SpinUntil(() => link.Writes.Skip(atDetach).Count(w => w[0] == BluetoothReports.HapticsId) >= 2, 3000));

		// Re-attaching a silent speaker stays on 0x32(0x20) until speaker audio plays again.
		int atReattach = link.Writes.Count;
		session.Speaker = new SpeakerAudioSender(new FakeOpusEncoder());
		Assert.True(SpinWait.SpinUntil(() => link.Writes.Skip(atReattach).Count(w => w[0] is 0x32 or 0x36) >= 3, 3000));

		Assert.Equal(1, session.HapticsStreams);
		List<byte[]> afterReattach = link.Writes.Skip(atReattach).Where(w => w[0] is 0x32 or 0x36).ToList();
		Assert.All(afterReattach, w =>
		{
			Assert.Equal(BluetoothReports.HapticsId, w[0]);
			Assert.All(w[5..10], b => Assert.Equal(BluetoothReports.DefaultBufferDepth, b));
			Assert.Equal(MicPackets.StreamMicOn, w[MicPackets.StreamControlOffset]);
			Assert.Equal(Crc.Compute(Crc.OutputSeed, w.AsSpan(0, BluetoothReports.HapticsSize - 4)),
				BinaryPrimitives.ReadUInt32LittleEndian(w.AsSpan(BluetoothReports.HapticsSize - 4)));
			Assert.All(w.AsSpan(BluetoothReports.HapticsSize).ToArray(), b => Assert.Equal(0, b));
		});
	}

	[Fact]
	public void SessionWithSpeaker_ReplacingSpeakerMidStream_ResetsLatchTo0x32()
	{
		FakeLink link = new();
		using BluetoothSession session = new(link) { Speaker = new SpeakerAudioSender(new FakeOpusEncoder()) };
		byte[] silentOpus = SpeakerReports.SilentOpusFrame.ToArray();
		session.MicStreamEnabled = true;

		session.PushSpeakerAudio(FourChannel(2800, _ => (3000, 3000, 0)));
		Assert.True(SpinWait.SpinUntil(() => HasSilentFillerAfterEncoded(link, silentOpus), 3000));

		// Replace directly with a new silent SpeakerAudioSender instance (never going through null).
		int atReplace = link.Writes.Count;
		session.Speaker = new SpeakerAudioSender(new FakeOpusEncoder());
		Assert.True(SpinWait.SpinUntil(() => link.Writes.Skip(atReplace).Count(w => w[0] == BluetoothReports.HapticsId) >= 3, 3000));

		Assert.Equal(1, session.HapticsStreams);
		List<byte[]> postReplace = link.Writes.Skip(atReplace).Where(w => w[0] is 0x32 or 0x36).ToList();
		int firstReset = postReplace.FindIndex(w => w[0] == BluetoothReports.HapticsId);
		Assert.True(firstReset >= 0);
		Assert.All(postReplace.Skip(firstReset), w =>
		{
			Assert.Equal(BluetoothReports.HapticsId, w[0]);
			Assert.All(w[5..10], b => Assert.Equal(BluetoothReports.DefaultBufferDepth, b));
			Assert.Equal(Crc.Compute(Crc.OutputSeed, w.AsSpan(0, BluetoothReports.HapticsSize - 4)),
				BinaryPrimitives.ReadUInt32LittleEndian(w.AsSpan(BluetoothReports.HapticsSize - 4)));
		});

		// Speaker audio on the replacement instance latches 0x36(0x50) again.
		int beforeSecondSpeech = link.Writes.Count;
		session.PushSpeakerAudio(FourChannel(2800, _ => (3000, 3000, 0)));
		Assert.True(SpinWait.SpinUntil(() => session.SpeakerReports >= 12, 3000));
		Assert.Contains(link.Writes.Skip(beforeSecondSpeech), w => w[0] == SpeakerReports.ReportId);
	}

	[Fact]
	public void SessionWithSpeaker_MicOn_WritesValidCrcFor0x32BeforeLatch_And0x36AfterLatch()
	{
		FakeLink link = new();
		using BluetoothSession session = new(link) { Speaker = new SpeakerAudioSender(new FakeOpusEncoder()) };
		byte[] silentOpus = SpeakerReports.SilentOpusFrame.ToArray();
		session.MicStreamEnabled = true;

		// Before speaker audio plays: mic-on report is 0x32(0x20) with the 0x32 CRC offset.
		Assert.True(SpinWait.SpinUntil(() => link.Writes.Count(w => w[0] == BluetoothReports.HapticsId) >= 2, 3000));
		Assert.DoesNotContain(link.Writes, w => w[0] == SpeakerReports.ReportId);
		Assert.Equal(0, session.SpeakerReports);
		byte[] beforeLatch = link.Writes.First(w => w[0] == BluetoothReports.HapticsId);
		Assert.All(beforeLatch[5..10], b => Assert.Equal(BluetoothReports.DefaultBufferDepth, b));
		Assert.Equal(MicPackets.StreamMicOn, beforeLatch[MicPackets.StreamControlOffset]);
		Assert.Equal(Crc.Compute(Crc.OutputSeed, beforeLatch.AsSpan(0, BluetoothReports.HapticsSize - 4)),
			BinaryPrimitives.ReadUInt32LittleEndian(beforeLatch.AsSpan(BluetoothReports.HapticsSize - 4)));
		Assert.All(beforeLatch.AsSpan(BluetoothReports.HapticsSize).ToArray(), b => Assert.Equal(0, b));

		// After speaker audio plays: encoded and latched quiet 0x36(0x50) reports use the 0x36 CRC offset.
		session.PushSpeakerAudio(FourChannel(2800, _ => (3000, 3000, 0)));
		Assert.True(SpinWait.SpinUntil(() => HasSilentFillerAfterEncoded(link, silentOpus), 3000));

		byte[] encoded = link.Writes.First(w => w[0] == SpeakerReports.ReportId && w[SpeakerReports.OpusOffset] == 0xAB);
		byte[] quiet = link.Writes.Last(w => w[0] == SpeakerReports.ReportId
			&& w.AsSpan(SpeakerReports.OpusOffset, SpeakerReports.OpusFrameBytes).SequenceEqual(silentOpus));
		foreach (byte[] report in new[] { encoded, quiet })
		{
			Assert.All(report[5..10], b => Assert.Equal(BluetoothReports.SpeakerBufferDepth, b));
			Assert.Equal(MicPackets.StreamMicOn, report[MicPackets.StreamControlOffset]);
			Assert.Equal(Crc.Compute(Crc.OutputSeed, report.AsSpan(0, SpeakerReports.CrcOffset)),
				BinaryPrimitives.ReadUInt32LittleEndian(report.AsSpan(SpeakerReports.CrcOffset)));
		}
		Assert.Equal(6, session.SpeakerReports);
	}

	[Fact]
	public void SessionWithSpeaker_WiredAudioHandoff_ResetsLatchOnReturnToBluetooth()
	{
		FakeLink bt = new();
		using BluetoothSession session = new(bt) { Speaker = new SpeakerAudioSender(new FakeOpusEncoder()) };
		byte[] silentOpus = SpeakerReports.SilentOpusFrame.ToArray();
		session.HapticsRefill = () =>
		{
			if (session.Haptics.Buffered < 64)
			{
				session.Haptics.Push(20, -20);
			}
		};

		session.PushSpeakerAudio(FourChannel(2800, _ => (3000, 3000, 0)));
		Assert.True(SpinWait.SpinUntil(() => HasSilentFillerAfterEncoded(bt, silentOpus), 3000));

		FakeLink usb = new(Transport.Usb, UsbReports.OutputSize);
		FakeWiredAudioSink sink = new();
		session.AttachWired(usb, sink);
		Assert.True(SpinWait.SpinUntil(() => { lock (sink.Writes) return sink.Writes.Count >= 2; }, 3000));

		int beforeDetach = bt.Writes.Count;
		session.DetachWired("test");
		Assert.True(SpinWait.SpinUntil(() => bt.Writes.Skip(beforeDetach).Count(w => w[0] is 0x32 or 0x36) >= 3, 3000));

		Assert.Equal(1, session.HapticsStreams);
		List<byte[]> resumed = bt.Writes.Skip(beforeDetach).Where(w => w[0] is 0x32 or 0x36).ToList();
		Assert.All(resumed, w =>
		{
			Assert.Equal(BluetoothReports.HapticsId, w[0]);
			Assert.All(w[5..10], b => Assert.Equal(BluetoothReports.DefaultBufferDepth, b));
		});
	}

	[Fact]
	public void SessionFollowsTheHeadphoneJack()
	{
		FakeLink link = new();
		using BluetoothSession session = new(link);
		session.Speaker = new SpeakerAudioSender(new FakeOpusEncoder()) { Volume = 1 };
		session.Start();
		byte[] input = FakeLink.Input(0, 1);
		input[2 + 53] = 0x01;
		BinaryPrimitives.WriteUInt32LittleEndian(input.AsSpan(74), Crc.Compute(Crc.InputSeed, input.AsSpan(0, 74)));
		link.Feed(input);
		SpinWait.SpinUntil(() => session.Speaker.Headset, 3000);
		SpinWait.SpinUntil(() => link.Writes.Last()[3 + AudioOutput.HeadphoneVolume] == 0x7F, 3000);
		Assert.True(session.Speaker.Headset);
		Assert.Equal(0, link.Writes.Last()[3 + AudioOutput.AudioControl]);
	}

	[Fact]
	public void JackBitsAndTheirLogLine()
	{
		byte[] body = new byte[63];
		Assert.False(AudioOutput.MicrophonePlugged(body));
		body[53] = 0x03;
		Assert.True(AudioOutput.MicrophonePlugged(body));
		Assert.Equal("jack: headphones in, microphone in", AudioOutput.JackDescription(true, true));
		Assert.Equal("jack: headphones out, microphone out", AudioOutput.JackDescription(false, false));
	}

	[Fact]
	public void SessionLogsJackChangesOnce()
	{
		System.Collections.Concurrent.ConcurrentQueue<string> lines = new();
		void OnLine(string line)
		{
			if (line.StartsWith("bt: jack:", StringComparison.Ordinal))
			{
				lines.Enqueue(line);
			}
		}
		Kopru.Core.Diagnostics.AppLog.Written += OnLine;
		try
		{
			FakeLink link = new();
			using BluetoothSession session = new(link);
			session.Start();
			foreach (byte status in new byte[] { 0x00, 0x03, 0x03, 0x00 })
			{
				byte[] input = FakeLink.Input(0, 1);
				input[2 + 53] = status;
				BinaryPrimitives.WriteUInt32LittleEndian(input.AsSpan(74), Crc.Compute(Crc.InputSeed, input.AsSpan(0, 74)));
				link.Feed(input);
				bool want = status != 0;
				SpinWait.SpinUntil(() => session.HeadphonesPlugged == want && session.MicrophonePlugged == want, 3000);
			}
			SpinWait.SpinUntil(() => lines.Count >= 2, 3000);
		}
		finally
		{
			Kopru.Core.Diagnostics.AppLog.Written -= OnLine;
		}
		// Other tests may log jack lines at the same time, so only presence is checked.
		Assert.Contains(lines, l => l == "bt: jack: headphones in, microphone in");
		Assert.Contains(lines, l => l == "bt: jack: headphones out, microphone out");
	}

	private sealed class TickWait(Action<int> beforeNextTick) : IPreciseWait
	{
		private int nextTick;

		public bool HighResolution => true;

		public bool WaitUntil(long timestamp, bool spinFinal, WaitHandle? wake = null)
		{
			beforeNextTick(++nextTick);
			return true;
		}

		public void Idle()
		{
		}

		public void Dispose()
		{
		}
	}

	private static void PushHapticsFrame(BluetoothSession session)
	{
		for (int i = 0; i < BluetoothReports.HapticsFrames; i++)
		{
			session.Haptics.Push(40, -40);
		}
	}

	private static void AssertValidHapticsReport(byte[] report)
	{
		Assert.Equal(BluetoothReports.HapticsId, report[0]);
		Assert.All(report[5..10], b => Assert.Equal(BluetoothReports.DefaultBufferDepth, b));
		Assert.Equal(Crc.Compute(Crc.OutputSeed, report.AsSpan(0, BluetoothReports.HapticsSize - 4)),
			BinaryPrimitives.ReadUInt32LittleEndian(report.AsSpan(BluetoothReports.HapticsSize - 4)));
		Assert.All(report.AsSpan(BluetoothReports.HapticsSize).ToArray(), b => Assert.Equal(0, b));
	}

	private static void AssertValidSpeakerReport(byte[] report)
	{
		Assert.Equal(SpeakerReports.ReportId, report[0]);
		Assert.All(report[5..10], b => Assert.Equal(BluetoothReports.SpeakerBufferDepth, b));
		Assert.Equal(Crc.Compute(Crc.OutputSeed, report.AsSpan(0, SpeakerReports.CrcOffset)),
			BinaryPrimitives.ReadUInt32LittleEndian(report.AsSpan(SpeakerReports.CrcOffset)));
	}

	[Fact]
	public void SessionWithSpeaker_LatchedStream_StepsDownTo0x32_AfterIdleAndQuietHaptics()
	{
		FakeLink link = new();
		byte[] silentOpus = SpeakerReports.SilentOpusFrame.ToArray();
		using BluetoothSession session = new(link)
		{
			PreciseWaitFactory = () => new TickWait(_ => { }),
			Speaker = new SpeakerAudioSender(new FakeOpusEncoder()),
			SpeakerLatchIdleThreshold = 6,
			SpeakerUnlatchQuietHapticsThreshold = 3
		};

		session.PushSpeakerAudio(FourChannel(2800, _ => (3000, 3000, 0))); // 6 encoded frames: ticks 0..5
		Assert.True(SpinWait.SpinUntil(() => session.HapticsStreams == 1 && !session.IsHapticsStreaming, 3000));

		List<byte[]> stream = link.Writes.Where(w => w[0] is 0x32 or 0x36).ToList();
		Assert.Equal(6 + BluetoothSession.SilentReportsBeforeStop, stream.Count);
		Assert.Equal(6, session.SpeakerReports);

		// Ticks 0..5: encoded 0x36; ticks 6..10: quiet 0x36 filler while speaker silence climbs 1..5.
		Assert.All(stream.Take(11), AssertValidSpeakerReport);
		Assert.All(stream.Skip(6).Take(5),
			w => Assert.Equal(silentOpus, w.AsSpan(SpeakerReports.OpusOffset, SpeakerReports.OpusFrameBytes).ToArray()));

		// Tick 11: quietSpeakerReports reaches 6 with quietHapticsReports >= 3 -> downgrades to 0x32(0x20).
		Assert.All(stream.Skip(11), AssertValidHapticsReport);
		for (int i = 1; i < stream.Count; i++)
		{
			Assert.Equal(unchecked((byte)(stream[i - 1][10] + 1)), stream[i][10]);
		}
	}

	[Fact]
	public void SessionWithSpeaker_ActiveHaptics_DelaysUnlatchPastIdleThreshold()
	{
		FakeLink link = new();
		using BluetoothSession session = new(link)
		{
			Speaker = new SpeakerAudioSender(new FakeOpusEncoder()),
			SpeakerLatchIdleThreshold = 6,
			SpeakerUnlatchQuietHapticsThreshold = 3
		};
		session.PreciseWaitFactory = () => new TickWait(tick =>
		{
			if (tick is 10 or 11 or 12)
			{
				PushHapticsFrame(session);
			}
		});

		session.PushSpeakerAudio(FourChannel(2800, _ => (3000, 3000, 0))); // 6 encoded frames: ticks 0..5
		Assert.True(SpinWait.SpinUntil(() => session.HapticsStreams == 1 && !session.IsHapticsStreaming, 3000));

		List<byte[]> stream = link.Writes.Where(w => w[0] is 0x32 or 0x36).ToList();
		Assert.Equal(1, session.HapticsStreams);
		Assert.Equal(6, session.SpeakerReports);

		// Active haptics on ticks 10..12 hold the stream on 0x36 past tick 11 until ticks 13..14 stay quiet too;
		// unlatch happens on tick 15 (the 3rd consecutive silent haptics report).
		Assert.True(stream.Count > 16);
		Assert.All(stream.Take(15), AssertValidSpeakerReport);
		Assert.All(stream.Skip(15), AssertValidHapticsReport);
		for (int i = 1; i < stream.Count; i++)
		{
			Assert.Equal(unchecked((byte)(stream[i - 1][10] + 1)), stream[i][10]);
		}
	}

	[Fact]
	public void SessionWithSpeaker_NewSpeakerAudioBeforeIdleThreshold_ResetsTimerAndStaysLatched()
	{
		FakeLink link = new();
		using BluetoothSession session = new(link)
		{
			Speaker = new SpeakerAudioSender(new FakeOpusEncoder()),
			SpeakerLatchIdleThreshold = 6,
			SpeakerUnlatchQuietHapticsThreshold = 3
		};
		session.PreciseWaitFactory = () => new TickWait(tick =>
		{
			if (tick == 10)
			{
				session.PushSpeakerAudio(FourChannel(2800, _ => (3000, 3000, 0)));
			}
		});

		session.PushSpeakerAudio(FourChannel(2800, _ => (3000, 3000, 0))); // ticks 0..5
		Assert.True(SpinWait.SpinUntil(() => session.HapticsStreams == 1 && !session.IsHapticsStreaming, 3000));

		List<byte[]> stream = link.Writes.Where(w => w[0] is 0x32 or 0x36).ToList();
		Assert.Equal(1, session.HapticsStreams);
		Assert.Equal(12, session.SpeakerReports);

		// Second burst at tick 10 resets the idle timer (never drops to 0x32 at tick 11).
		// Ticks 10..15 encoded, ticks 16..20 quiet 0x36, tick 21 steps down to 0x32(0x20).
		Assert.True(stream.Count > 22);
		Assert.All(stream.Take(21), AssertValidSpeakerReport);
		Assert.All(stream.Skip(21), AssertValidHapticsReport);
		for (int i = 1; i < stream.Count; i++)
		{
			Assert.Equal(unchecked((byte)(stream[i - 1][10] + 1)), stream[i][10]);
		}
	}

	[Fact]
	public void SessionWithSpeaker_AfterIdleUnlatch_NewSpeakerAudioRelatchesTo0x36()
	{
		FakeLink link = new();
		byte[] silentOpus = SpeakerReports.SilentOpusFrame.ToArray();
		using BluetoothSession session = new(link)
		{
			Speaker = new SpeakerAudioSender(new FakeOpusEncoder()),
			SpeakerLatchIdleThreshold = 6,
			SpeakerUnlatchQuietHapticsThreshold = 3
		};
		session.PreciseWaitFactory = () => new TickWait(tick =>
		{
			if (tick == 14)
			{
				session.PushSpeakerAudio(FourChannel(2800, _ => (3000, 3000, 0)));
			}
		});

		session.PushSpeakerAudio(FourChannel(2800, _ => (3000, 3000, 0))); // ticks 0..5
		Assert.True(SpinWait.SpinUntil(() => session.HapticsStreams == 1 && !session.IsHapticsStreaming, 3000));

		List<byte[]> stream = link.Writes.Where(w => w[0] is 0x32 or 0x36).ToList();
		Assert.Equal(1, session.HapticsStreams);
		Assert.Equal(12, session.SpeakerReports);

		// 0..10: initial latched 0x36; 11..13: unlatched 0x32; 14..24: re-latched 0x36; 25..: unlatched 0x32.
		Assert.True(stream.Count > 26);
		Assert.All(stream.Take(11), AssertValidSpeakerReport);
		Assert.All(stream.Skip(11).Take(3), AssertValidHapticsReport);
		Assert.All(stream.Skip(14).Take(11), AssertValidSpeakerReport);
		Assert.All(stream.Skip(14).Take(6),
			w => Assert.All(w.AsSpan(SpeakerReports.OpusOffset, SpeakerReports.OpusFrameBytes).ToArray(), b => Assert.Equal(0xAB, b)));
		Assert.All(stream.Skip(20).Take(5),
			w => Assert.Equal(silentOpus, w.AsSpan(SpeakerReports.OpusOffset, SpeakerReports.OpusFrameBytes).ToArray()));
		Assert.All(stream.Skip(25), AssertValidHapticsReport);
		for (int i = 1; i < stream.Count; i++)
		{
			Assert.Equal(unchecked((byte)(stream[i - 1][10] + 1)), stream[i][10]);
		}
	}

	[Fact]
	public void SessionLogsSpeakerLatchAndUnlatchTransitions()
	{
		System.Collections.Concurrent.ConcurrentQueue<string> latchLines = new();
		System.Collections.Concurrent.ConcurrentQueue<string> unlatchLines = new();
		void OnLine(string line)
		{
			if (line.StartsWith("bt: speaker latch ->", StringComparison.Ordinal))
			{
				latchLines.Enqueue(line);
			}
			else if (line.StartsWith("bt: speaker unlatch ->", StringComparison.Ordinal))
			{
				unlatchLines.Enqueue(line);
			}
		}
		Kopru.Core.Diagnostics.AppLog.Written += OnLine;
		try
		{
			FakeLink link = new();
			using BluetoothSession session = new(link)
			{
				Speaker = new SpeakerAudioSender(new FakeOpusEncoder()),
				SpeakerLatchIdleThreshold = 6,
				SpeakerUnlatchQuietHapticsThreshold = 3
			};
			session.PreciseWaitFactory = () => new TickWait(tick =>
			{
				if (tick == 14)
				{
					session.PushSpeakerAudio(FourChannel(2800, _ => (3000, 3000, 0)));
				}
			});

			session.PushSpeakerAudio(FourChannel(2800, _ => (3000, 3000, 0)));
			Assert.True(SpinWait.SpinUntil(() => session.HapticsStreams == 1 && !session.IsHapticsStreaming, 3000));
		}
		finally
		{
			Kopru.Core.Diagnostics.AppLog.Written -= OnLine;
		}

		Assert.True(latchLines.Count >= 2, $"expected >= 2 latch lines, got {latchLines.Count}");
		Assert.All(latchLines, line => Assert.Equal("bt: speaker latch -> 0x36(0x50)", line));
		Assert.Equal(2, unlatchLines.Count);
		Assert.All(unlatchLines, line => Assert.Equal("bt: speaker unlatch -> 0x32(0x20) (idle 0 s)", line));
	}

	[Fact]
	public void SessionLogsDelayedUnlatchElapsedSeconds()
	{
		System.Collections.Concurrent.ConcurrentQueue<string> unlatchLines = new();
		void OnLine(string line)
		{
			if (line.StartsWith("bt: speaker unlatch ->", StringComparison.Ordinal))
			{
				unlatchLines.Enqueue(line);
			}
		}

		Kopru.Core.Diagnostics.AppLog.Written += OnLine;
		try
		{
			FakeLink link = new();
			using BluetoothSession session = new(link)
			{
				Speaker = new SpeakerAudioSender(new FakeOpusEncoder()),
				SpeakerLatchIdleThreshold = 6,
				SpeakerUnlatchQuietHapticsThreshold = 3
			};
			session.PreciseWaitFactory = () => new TickWait(tick =>
			{
				if (tick < 100)
				{
					PushHapticsFrame(session);
				}
			});

			session.PushSpeakerAudio(FourChannel(480 * 3, _ => (3000, 3000, 0)));
			Assert.True(SpinWait.SpinUntil(() => session.HapticsStreams == 1 && !session.IsHapticsStreaming, 3000));
		}
		finally
		{
			Kopru.Core.Diagnostics.AppLog.Written -= OnLine;
		}

		Assert.Contains(unlatchLines, l => l == "bt: speaker unlatch -> 0x32(0x20) (idle 1 s)");
	}

	[Fact]
	public void SpeakerIsOffByDefault()
	{
		FakeLink link = new();
		using BluetoothSession session = new(link);
		Assert.Null(session.Speaker);
		session.PushSpeakerAudio(FourChannel(512, _ => (3000, 3000, 0)));
		Assert.Empty(link.Writes);
	}
}
