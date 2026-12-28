// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using Kopru.Core.Audio;
using Xunit;

namespace Kopru.Core.Tests;

[Collection("AppLog")]
public class AdaptiveSpeakerBufferTests
{
	private static byte[] FourChannel(int frames, Func<int, (short L, short R)> sample)
	{
		byte[] audio = new byte[frames * 8];
		for (int i = 0; i < frames; i++)
		{
			(short l, short r) = sample(i);
			BinaryPrimitives.WriteInt16LittleEndian(audio.AsSpan(i * 8), l);
			BinaryPrimitives.WriteInt16LittleEndian(audio.AsSpan(i * 8 + 2), r);
		}
		return audio;
	}

	[Fact]
	public void AdaptiveSpeaker_StartsAtTwoFrames_InsteadOfFive()
	{
		using SpeakerAudioSender sender = new(new FakeOpusEncoder(), adaptiveBuffer: true);
		byte[] opus = new byte[SpeakerReports.OpusFrameBytes];
		Assert.True(sender.AdaptiveBuffer);
		Assert.Equal(SpeakerAudioSender.MinAdaptiveTargetSamples, sender.CurrentTargetSamples);

		// Chunk 1: 450 - 127 (limiter) = 323 < 960; Chunk 2: 773 < 960; Chunk 3: 1223 >= 960 -> plays immediately.
		sender.Push(FourChannel(480, _ => (3000, 3000)));
		Assert.False(sender.TakeFrame(opus));
		sender.Push(FourChannel(480, _ => (3000, 3000)));
		Assert.False(sender.TakeFrame(opus));
		sender.Push(FourChannel(480, _ => (3000, 3000)));
		Assert.True(sender.TakeFrame(opus));
		Assert.Equal(0, sender.Underruns);
	}

	[Theory]
	[InlineData(0.0)]
	[InlineData(2.5)]
	[InlineData(5.0)]
	[InlineData(7.5)]
	[InlineData(9.9)]
	public void AdaptiveSpeaker_Clean10MsChunks_ZeroUnderrunsAcrossAllBeatPhases(double phaseMs)
	{
		using SpeakerAudioSender sender = new(new FakeOpusEncoder(), adaptiveBuffer: true);
		byte[] opus = new byte[SpeakerReports.OpusFrameBytes];
		byte[] chunk = FourChannel(480, _ => (3000, 3000));
		const double ReportMs = 32.0 / 3;
		double nextChunk = 0, nextReport = phaseMs;
		int frames = 0;
		while (nextChunk < 3000)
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
		Assert.Equal(0, sender.DroppedSamples);
		Assert.Equal(SpeakerAudioSender.MinAdaptiveTargetSamples, sender.CurrentTargetSamples);
		Assert.True(frames > 270);
	}

	[Fact]
	public void AdaptiveSpeaker_EndOfSoundDrain_DoesNotInflateTarget()
	{
		using SpeakerAudioSender sender = new(new FakeOpusEncoder(), adaptiveBuffer: true);
		byte[] opus = new byte[SpeakerReports.OpusFrameBytes];
		byte[] chunk = FourChannel(480, _ => (3000, 3000));

		// Play 5 separate sounds separated by full drains; target must stay at MinAdaptiveTargetSamples.
		for (int sound = 0; sound < 5; sound++)
		{
			for (int i = 0; i < 12; i++)
			{
				sender.Push(chunk);
				sender.TakeFrame(opus);
			}
			for (int i = 0; i < 10; i++)
			{
				sender.TakeFrame(opus);
			}
		}
		Assert.Equal(0, sender.Underruns);
		Assert.Equal(SpeakerAudioSender.MinAdaptiveTargetSamples, sender.CurrentTargetSamples);
	}

	[Fact]
	public void AdaptiveSpeaker_GrowsOnUnderrun_AndRelaxesAfterCleanStretch()
	{
		using SpeakerAudioSender sender = new(new FakeOpusEncoder(), adaptiveBuffer: true);
		byte[] opus = new byte[SpeakerReports.OpusFrameBytes];
		byte[] chunk = FourChannel(480, _ => (3000, 3000));

		for (int i = 0; i < 3; i++) sender.Push(chunk);
		Assert.True(sender.TakeFrame(opus));

		// Starve while still pushing tiny amounts -> triggers an underrun and grows target.
		for (int i = 0; i < 6 && sender.Underruns == 0; i++)
		{
			sender.Push(FourChannel(48, _ => (3000, 3000)));
			sender.TakeFrame(opus);
		}
		Assert.Equal(1, sender.Underruns);
		int grownTarget = sender.CurrentTargetSamples;
		Assert.True(grownTarget > SpeakerAudioSender.MinAdaptiveTargetSamples);
		Assert.True(grownTarget <= SpeakerAudioSender.TargetSamples);

		const double ReportMs = 32.0 / 3;
		double nextChunk = 0, nextReport = 0;
		for (int i = 0; i < 4; i++) sender.Push(chunk);
		while (nextReport < 45_000)
		{
			if (nextChunk <= nextReport)
			{
				sender.Push(chunk);
				nextChunk += 10;
			}
			else
			{
				sender.TakeFrame(opus);
				nextReport += ReportMs;
			}
		}
		Assert.True(sender.CurrentTargetSamples < grownTarget, $"expected relaxation below {grownTarget}, got {sender.CurrentTargetSamples}");
	}

	[Fact]
	public void AdaptiveSpeaker_MidStreamUsbStall_DoesNotShrinkIntoUnderruns()
	{
		using SpeakerAudioSender sender = new(new FakeOpusEncoder(), adaptiveBuffer: true);
		byte[] opus = new byte[SpeakerReports.OpusFrameBytes];
		byte[] chunk = FourChannel(480, _ => (3000, 3000));
		const double ReportMs = 32.0 / 3;

		// Periodic 14 ms stall every 1.0 s (misses a 10.67 ms take boundary -> takesSincePush == 1).
		double nextChunk = 0, nextReport = 0;
		while (nextReport < 180_000)
		{
			int chunkIdx = (int)Math.Round(nextChunk / 10.0);
			bool stalled = chunkIdx > 10 && chunkIdx % 100 == 0;
			double due = stalled ? nextChunk + 14.0 : nextChunk;
			if (due <= nextReport)
			{
				sender.Push(chunk);
				nextChunk += 10;
			}
			else
			{
				sender.TakeFrame(opus);
				nextReport += ReportMs;
			}
		}
		Assert.InRange(sender.Underruns, 0, 1);
		Assert.True(sender.CurrentTargetSamples > SpeakerAudioSender.MinAdaptiveTargetSamples);
	}

	[Fact]
	public void AdaptiveSpeaker_ProactiveGrow_HasCooldown_NoRunawayToMax()
	{
		using SpeakerAudioSender sender = new(new FakeOpusEncoder(), adaptiveBuffer: true);
		byte[] opus = new byte[SpeakerReports.OpusFrameBytes];
		byte[] chunk = FourChannel(480, _ => (3000, 3000));

		// Prime to ~600 samples right before a take (headroom ~120 < AdaptiveNearUnderrunMargin = 144) with takesSincePush == 0,
		// then feed steady nominal 512-sample (480 @ 45 kHz) takes so the buffer holds without underrunning while Steer() climbs.
		for (int i = 0; i < 3; i++) sender.Push(chunk);
		Assert.True(sender.TakeFrame(opus));
		sender.Push(FourChannel(370, _ => (3000, 3000)));
		Assert.True(sender.TakeFrame(opus));
		sender.Push(FourChannel(16, _ => (3000, 3000)));

		Assert.True(sender.TakeFrame(opus));
		int afterFirst = sender.CurrentTargetSamples;
		Assert.Equal(SpeakerAudioSender.MinAdaptiveTargetSamples + SpeakerAudioSender.AdaptiveGrowStep, afterFirst);
		for (int t = 0; t < 10; t++)
		{
			sender.Push(FourChannel(512, _ => (3000, 3000)));
			Assert.True(sender.TakeFrame(opus));
		}
		Assert.Equal(0, sender.Underruns);
		Assert.Equal(afterFirst, sender.CurrentTargetSamples);
	}

	[Fact]
	public void AdaptiveSpeaker_RelaxesBackToMin_UnderMildOsJitter()
	{
		using SpeakerAudioSender sender = new(new FakeOpusEncoder(), adaptiveBuffer: true);
		byte[] opus = new byte[SpeakerReports.OpusFrameBytes];
		byte[] chunk = FourChannel(480, _ => (3000, 3000));
		const double ReportMs = 32.0 / 3;

		for (int i = 0; i < 3; i++) sender.Push(chunk);
		sender.TakeFrame(opus);
		sender.Push(FourChannel(370, _ => (3000, 3000)));
		sender.TakeFrame(opus);
		sender.Push(FourChannel(16, _ => (3000, 3000)));
		sender.TakeFrame(opus);
		Assert.Equal(SpeakerAudioSender.MinAdaptiveTargetSamples + SpeakerAudioSender.AdaptiveGrowStep, sender.CurrentTargetSamples);

		sender.Push(chunk);
		sender.Push(chunk);
		Random rng = new(42);
		double nextChunk = 0, nextReport = 0, lastDue = 0;
		while (nextReport < 60_000)
		{
			double due = Math.Max(lastDue, nextChunk + rng.NextDouble() * 1.0);
			if (due <= nextReport)
			{
				lastDue = due;
				sender.Push(chunk);
				nextChunk += 10;
			}
			else
			{
				sender.TakeFrame(opus);
				nextReport += ReportMs;
			}
		}
		Assert.Equal(0, sender.Underruns);
		Assert.Equal(SpeakerAudioSender.MinAdaptiveTargetSamples, sender.CurrentTargetSamples);
	}

	[Fact]
	public void AdaptiveSpeaker_HeadsetStereo_PreservesHardPannedChannels()
	{
		FakeOpusEncoder encoder = new();
		using SpeakerAudioSender sender = new(encoder, adaptiveBuffer: true) { Headset = true };
		byte[] opus = new byte[SpeakerReports.OpusFrameBytes];
		byte[] leftOnly = FourChannel(480, i => ((short)Math.Round(10000 * Math.Sin(2 * Math.PI * 1000 * i / 48000.0)), (short)0));
		byte[] rightOnly = FourChannel(480, i => ((short)0, (short)Math.Round(10000 * Math.Sin(2 * Math.PI * 1000 * i / 48000.0))));

		const double ReportMs = 32.0 / 3;
		double nextChunk = 0, nextReport = 0;
		while (nextChunk < 600)
		{
			if (nextChunk <= nextReport)
			{
				sender.Push(nextChunk < 300 ? leftOnly : rightOnly);
				nextChunk += 10;
			}
			else
			{
				sender.TakeFrame(opus);
				nextReport += ReportMs;
			}
		}
		Assert.Equal(0, sender.Underruns);
		Assert.Equal(SpeakerAudioSender.MinAdaptiveTargetSamples, sender.CurrentTargetSamples);
		short[] leftFrame = encoder.Frames[10];
		Assert.True(leftFrame.Where((_, i) => i % 2 == 0).Max(v => Math.Abs((int)v)) > 8000);
		Assert.All(leftFrame.Where((_, i) => i % 2 == 1), v => Assert.Equal(0, v));
		short[] rightFrame = encoder.Frames[^3];
		Assert.All(rightFrame.Where((_, i) => i % 2 == 0), v => Assert.Equal(0, v));
		Assert.True(rightFrame.Where((_, i) => i % 2 == 1).Max(v => Math.Abs((int)v)) > 8000);
	}

	[Fact]
	public void StereoResampler_SilentFastPath_MatchesZeroAndResumesCleanly()
	{
		StereoResampler resampler = new(48000, 45000);
		List<float> outL = [];
		for (int i = 0; i < 480; i++) resampler.Process(0f, 0f, (l, _) => outL.Add(l));
		Assert.All(outL, v => Assert.Equal(0f, v));

		outL.Clear();
		for (int i = 0; i < 4800; i++)
		{
			float s = (float)(10000 * Math.Sin(2 * Math.PI * 1000 * i / 48000.0));
			resampler.Process(s, s, (l, _) => outL.Add(l));
		}
		Assert.InRange(outL.Max(), 9900f, 10100f);

		outL.Clear();
		for (int i = 0; i < 480; i++) resampler.Process(0f, 0f, (l, _) => outL.Add(l));
		Assert.All(outL.Skip(StereoResampler.Taps), v => Assert.Equal(0f, v));
	}

	[Fact]
	public void AdaptiveSpeaker_LogsTargetTransitionsAndUnderruns()
	{
		System.Collections.Concurrent.ConcurrentQueue<string> lines = new();
		void OnLine(string line)
		{
			if (line.StartsWith("speaker: adaptive buffer", StringComparison.Ordinal))
			{
				lines.Enqueue(line);
			}
		}

		Kopru.Core.Diagnostics.AppLog.Written += OnLine;
		try
		{
			using SpeakerAudioSender sender = new(new FakeOpusEncoder(), adaptiveBuffer: true);
			byte[] opus = new byte[SpeakerReports.OpusFrameBytes];
			byte[] chunk = FourChannel(480, _ => (3000, 3000));

			for (int i = 0; i < 3; i++) sender.Push(chunk);
			Assert.True(sender.TakeFrame(opus));

			for (int i = 0; i < 6 && sender.Underruns == 0; i++)
			{
				sender.Push(FourChannel(48, _ => (3000, 3000)));
				sender.TakeFrame(opus);
			}
			Assert.Equal(1, sender.Underruns);
			Assert.Contains(lines, l => l.Contains("underrun #1", StringComparison.Ordinal));

			const double ReportMs = 32.0 / 3;
			double nextChunk = 0, nextReport = 0;
			for (int i = 0; i < 4; i++) sender.Push(chunk);
			while (nextReport < 45_000)
			{
				if (nextChunk <= nextReport)
				{
					sender.Push(chunk);
					nextChunk += 10;
				}
				else
				{
					sender.TakeFrame(opus);
					nextReport += ReportMs;
				}
			}
			Assert.Contains(lines, l => l.Contains("relax min headroom", StringComparison.Ordinal));

			int beforeSteady = lines.Count;
			while (nextReport < 55_000)
			{
				if (nextChunk <= nextReport)
				{
					sender.Push(chunk);
					nextChunk += 10;
				}
				else
				{
					sender.TakeFrame(opus);
					nextReport += ReportMs;
				}
			}
			Assert.Equal(beforeSteady, lines.Count);
		}
		finally
		{
			Kopru.Core.Diagnostics.AppLog.Written -= OnLine;
		}
	}

	[Fact]
	public void AdaptiveSpeaker_LogsNearMissStallPartialPushAndAtMaxUnderrun()
	{
		System.Collections.Concurrent.ConcurrentQueue<string> lines = new();
		void OnLine(string line)
		{
			if (line.StartsWith("speaker: adaptive buffer", StringComparison.Ordinal))
			{
				lines.Enqueue(line);
			}
		}

		Kopru.Core.Diagnostics.AppLog.Written += OnLine;
		try
		{
			byte[] opus = new byte[SpeakerReports.OpusFrameBytes];
			byte[] chunk = FourChannel(480, _ => (3000, 3000));

			using (SpeakerAudioSender nearMiss = new(new FakeOpusEncoder(), adaptiveBuffer: true))
			{
				for (int i = 0; i < 3; i++) nearMiss.Push(chunk);
				Assert.True(nearMiss.TakeFrame(opus));
				nearMiss.Push(FourChannel(370, _ => (3000, 3000)));
				Assert.True(nearMiss.TakeFrame(opus));
				nearMiss.Push(FourChannel(16, _ => (3000, 3000)));
				Assert.True(nearMiss.TakeFrame(opus));
			}
			Assert.Contains(lines, l => l.Contains("near-miss headroom", StringComparison.Ordinal));

			using (SpeakerAudioSender stall = new(new FakeOpusEncoder(), adaptiveBuffer: true))
			{
				for (int i = 0; i < 3; i++) stall.Push(chunk);
				Assert.True(stall.TakeFrame(opus));
				stall.Push(FourChannel(370, _ => (3000, 3000)));
				Assert.True(stall.TakeFrame(opus));
				Assert.True(stall.TakeFrame(opus));
				stall.Push(chunk);
			}
			Assert.Contains(lines, l => l.Contains("stall headroom", StringComparison.Ordinal));

			using (SpeakerAudioSender partial = new(new FakeOpusEncoder(), adaptiveBuffer: true))
			{
				for (int i = 0; i < 3; i++) partial.Push(chunk);
				Assert.True(partial.TakeFrame(opus));
				Assert.True(partial.TakeFrame(opus));
				partial.Push(new byte[8]);
				Assert.True(partial.TakeFrame(opus));
				partial.Push(new byte[] { 0x01, 0x02 });
				Assert.Equal(1, partial.Underruns);
			}
			Assert.Contains(lines, l => l.Contains("21 -> 32 ms (960 -> 1440 samples, underrun #1)", StringComparison.Ordinal));

			static void TriggerUnderrun(SpeakerAudioSender sender, byte[] opusBuf, byte[] fillChunk, byte[] resumeChunk)
			{
				while (!sender.TakeFrame(opusBuf))
				{
					sender.Push(fillChunk);
				}
				while (sender.Buffered >= SpeakerAudioSender.FrameSamples)
				{
					sender.Push(new byte[8]);
					sender.TakeFrame(opusBuf);
				}
				sender.Push(new byte[8]);
				sender.TakeFrame(opusBuf);
				sender.Push(resumeChunk);
			}

			using (SpeakerAudioSender atMax = new(new FakeOpusEncoder(), adaptiveBuffer: true))
			{
				while (atMax.CurrentTargetSamples < SpeakerAudioSender.TargetSamples)
				{
					TriggerUnderrun(atMax, opus, chunk, chunk);
				}
				Assert.Equal(SpeakerAudioSender.TargetSamples, atMax.CurrentTargetSamples);
				TriggerUnderrun(atMax, opus, chunk, chunk);
			}
			Assert.Contains(lines, l => l.Contains("(at max 53 ms, 2400 samples)", StringComparison.Ordinal));

			int beforeStatic = lines.Count;
			using (SpeakerAudioSender staticSender = new(new FakeOpusEncoder(), adaptiveBuffer: false))
			{
				TriggerUnderrun(staticSender, opus, chunk, chunk);
				Assert.Equal(1, staticSender.Underruns);
			}
			Assert.Equal(beforeStatic, lines.Count);
		}
		finally
		{
			Kopru.Core.Diagnostics.AppLog.Written -= OnLine;
		}
	}

	private sealed class TickWait(Action<int> onTick) : Kopru.Core.Bluetooth.IPreciseWait
	{
		private int ticks;

		public bool HighResolution => true;

		public bool WaitUntil(long timestamp, bool spinFinal, WaitHandle? wake = null)
		{
			onTick(++ticks);
			return true;
		}

		public void Idle()
		{
		}

		public void Dispose()
		{
		}
	}

	private sealed class CallbackLink(Action onWrite) : Kopru.Core.Hid.IHidLink
	{
		private readonly ManualResetEventSlim closed = new();

		public Kopru.Core.Hid.HidDevice Device { get; } = new("\\\\?\\hid#{00001124-0000-1000-8000-00805f9b34fb}_cb", 0x054C, 0x0CE6, 78, 547, 64);

		public int Read(Span<byte> buffer)
		{
			closed.Wait();
			throw new IOException("closed");
		}

		public void Write(ReadOnlySpan<byte> report) => onWrite();

		public byte[] GetFeature(byte reportId) => new byte[64];

		public void CancelRead() => closed.Set();

		public void Dispose()
		{
			closed.Set();
			closed.Dispose();
		}
	}

	[Fact]
	public void SessionLogsAdaptiveBufferTransitionAfterWrite()
	{
		System.Collections.Concurrent.ConcurrentQueue<string> adaptiveLines = new();
		int adaptiveAtWrite = -1;
		int adaptiveAfterStream = -1;
		void OnLine(string line)
		{
			if (line.StartsWith("speaker: adaptive buffer", StringComparison.Ordinal))
			{
				adaptiveLines.Enqueue(line);
			}
		}

		Kopru.Core.Diagnostics.AppLog.Written += OnLine;
		try
		{
			int reportIndex = 0;
			CallbackLink link = new(() =>
			{
				if (reportIndex == 2)
				{
					adaptiveAtWrite = adaptiveLines.Count;
				}
				reportIndex++;
			});
			using Kopru.Core.Bluetooth.BluetoothSession session = new(link)
			{
				Speaker = new SpeakerAudioSender(new FakeOpusEncoder(), adaptiveBuffer: true)
			};
			session.PreciseWaitFactory = () => new TickWait(tick =>
			{
				if (tick == 1)
				{
					session.PushSpeakerAudio(FourChannel(370, _ => (3000, 3000)));
				}
				else if (tick == 2)
				{
					session.PushSpeakerAudio(FourChannel(16, _ => (3000, 3000)));
				}
				else if (tick == 3)
				{
					adaptiveAfterStream = adaptiveLines.Count;
				}
			});

			session.PushSpeakerAudio(FourChannel(480 * 3, _ => (3000, 3000)));
			Assert.True(SpinWait.SpinUntil(() => session.HapticsStreams == 1 && !session.IsHapticsStreaming, 3000));
		}
		finally
		{
			Kopru.Core.Diagnostics.AppLog.Written -= OnLine;
		}

		Assert.Equal(0, adaptiveAtWrite);
		Assert.True(adaptiveAfterStream >= 1, $"expected adaptive log after link.Write, got {adaptiveAfterStream}");
		Assert.Contains(adaptiveLines, l => l.Contains("near-miss headroom", StringComparison.Ordinal));
	}
}
