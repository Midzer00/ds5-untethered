// SPDX-License-Identifier: GPL-3.0-or-later
using Kopru.Core.Haptics;
using Xunit;

namespace Kopru.Core.Tests;

public class HapticsSustainedTrimTests
{
	[Fact]
	public void HapticsMixer_SustainedExcess_IsCrossfadeTrimmedWithoutClicks()
	{
		HapticsMixer mixer = new();
		sbyte[] l = new sbyte[32], r = new sbyte[32];
		long phase = 0;

		void PushSine(int frames)
		{
			sbyte[] pl = new sbyte[frames], pr = new sbyte[frames];
			for (int i = 0; i < frames; i++)
			{
				pl[i] = pr[i] = (sbyte)Math.Round(90 * Math.Sin(2 * Math.PI * 80 * phase++ / HapticsMixer.Rate));
			}
			mixer.Push(pl, pr);
		}

		// Start with 96 frames buffered (32 above Take + MinCushionFrames = 64, below TrimSlackFrames threshold 128).
		PushSine(96);
		int last = 0;
		int clicks = 0;
		for (int t = 0; t < HapticsMixer.SustainedTrimTakes + 10; t++)
		{
			mixer.Take(l, r, hold: true);
			foreach (sbyte v in l)
			{
				if (Math.Abs(v - last) > 40) clicks++;
				last = v;
			}
			PushSine(32);
		}
		Assert.Equal(0, clicks);
		Assert.True(mixer.HoldState.Trimmed > 0, "expected sustained excess to be trimmed");
		Assert.InRange(mixer.Buffered, 32, 32 + HapticsMixer.MinCushionFrames + HapticsMixer.SustainedTrimMargin);
	}

	[Fact]
	public void HapticsMixer_StreamEndHold_RestoresCushion()
	{
		HapticsMixer mixer = new();
		sbyte[] l = new sbyte[32], r = new sbyte[32];
		Assert.Equal(HapticsMixer.MinCushionFrames, mixer.HoldState.Cushion);

		mixer.Take(l, r, hold: true);
		Assert.Equal(HapticsMixer.MinCushionFrames + HapticsMixer.CushionStep, mixer.HoldState.Cushion);

		mixer.Take(l, r, hold: false);
		Assert.Equal(HapticsMixer.MinCushionFrames, mixer.HoldState.Cushion);
	}

	[Fact]
	public void HapticsMixer_PeriodicLateStalls_DoesNotRelaxAndTrimIntoRepeatedHolds()
	{
		HapticsMixer mixer = new();
		const int Take = 32, Chunk = 30;
		int end = 120 * HapticsMixer.Rate;
		List<int> due = [];
		for (int t = Chunk; t < end; t += Chunk)
		{
			bool stalled = (t % 7500) is >= 3000 and < 3060; // 20 ms late stall every 2.5 s
			due.Add(stalled ? t + 60 : t);
		}
		due.Sort();
		int next = 0;
		long phase = 0;
		sbyte[] l = new sbyte[Chunk], r = new sbyte[Chunk];
		sbyte[] outL = new sbyte[Take], outR = new sbyte[Take];
		for (int i = 0; i < 3; i++)
		{
			for (int k = 0; k < Chunk; k++) l[k] = r[k] = (sbyte)Math.Round(100 * Math.Sin(2 * Math.PI * 80 * phase++ / HapticsMixer.Rate));
			mixer.Push(l, r);
		}
		int clicks = 0, last = 0;
		for (int t = Take; t < end; t += Take)
		{
			while (next < due.Count && due[next] <= t)
			{
				for (int k = 0; k < Chunk; k++) l[k] = r[k] = (sbyte)Math.Round(100 * Math.Sin(2 * Math.PI * 80 * phase++ / HapticsMixer.Rate));
				mixer.Push(l, r);
				next++;
			}
			mixer.Take(outL, outR, hold: true);
			foreach (sbyte v in outL)
			{
				if (Math.Abs(v - last) > 40) clicks++;
				last = v;
			}
		}
		Assert.Equal(0, clicks);
		Assert.Equal(HapticsMixer.MaxCushionFrames, mixer.HoldState.Cushion);
		Assert.InRange(mixer.HoldState.Holds, 1, 2);
	}
}
