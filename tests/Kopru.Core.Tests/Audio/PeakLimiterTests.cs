// SPDX-License-Identifier: GPL-3.0-or-later
using Kopru.Core.Audio;
using Xunit;
using Xunit.Abstractions;

namespace Kopru.Core.Tests;

// Issue #37 (crackle at loud moments on the controller speaker and headphones): the speaker stream's look-ahead peak
// limiter, measured against the memoryless tanh soft-clip it replaced (kept here as OldSoftClip for the comparison).
public class PeakLimiterTests(ITestOutputHelper output)
{
	private const int Rate = PeakLimiter.SampleRate;
	private const double FullScale = 32767;

	private static double Db(double x) => 20 * Math.Log10(Math.Max(x, 1e-12));

	// The soft-clip used until issue #37: knee 22938 (-3.1 dBFS), ceiling 27850 (-1.4 dBFS), tanh in between.
	private static short OldSoftClip(double sample)
	{
		const double knee = 22938.0;
		const double ceil = 27850.0;
		const double span = ceil - knee;
		double a = Math.Abs(sample);
		if (a <= knee)
		{
			return (short)Math.Round(sample);
		}
		double y = knee + span * Math.Tanh((a - knee) / span);
		return (short)Math.Round(Math.CopySign(Math.Min(ceil, y), sample));
	}

	// Runs both channels through a fresh limiter, flushes, and returns what came out (same length as the input).
	private static (short[] Left, short[] Right, PeakLimiter Limiter) Limit(float[] left, float[] right)
	{
		PeakLimiter limiter = new();
		List<short> outLeft = new(left.Length), outRight = new(left.Length);
		for (int i = 0; i < left.Length; i++)
		{
			if (limiter.Process(left[i], right[i], out short l, out short r))
			{
				outLeft.Add(l);
				outRight.Add(r);
			}
		}
		limiter.Flush((l, r) =>
		{
			outLeft.Add(l);
			outRight.Add(r);
		});
		return ([.. outLeft], [.. outRight], limiter);
	}

	private static float[] Sine(double hz, double dbfs, int samples) =>
		Enumerable.Range(0, samples).Select(i => (float)(FullScale * Math.Pow(10, dbfs / 20) * Math.Sin(2 * Math.PI * hz * i / Rate))).ToArray();

	private static double Rms(IEnumerable<short> x) => Math.Sqrt(x.Average(v => (double)v * v));

	// Everything that is not the tone (harmonics, noise), relative to the tone, in dB: over a whole number of periods.
	private static double Distortion(short[] x, double hz, int from, int length)
	{
		double c = 0, s = 0, total = 0;
		for (int i = 0; i < length; i++)
		{
			double v = x[from + i];
			c += v * Math.Cos(2 * Math.PI * hz * i / Rate);
			s += v * Math.Sin(2 * Math.PI * hz * i / Rate);
			total += v * v;
		}
		double tone = 2 * (c * c + s * s) / length;
		return 10 * Math.Log10(Math.Max(total - tone, 1e-9) / tone);
	}

	[Fact]
	public void QuietSine_PassesUnchanged()
	{
		float[] sine = Sine(1000, -20, Rate);
		(short[] left, short[] right, PeakLimiter limiter) = Limit(sine, sine);
		Assert.Equal(sine.Length, left.Length);
		for (int i = 0; i < sine.Length; i++)
		{
			Assert.InRange(left[i], MathF.Round(sine[i]) - 1, MathF.Round(sine[i]) + 1);
		}
		double change = Db(Rms(left)) - Db(Math.Sqrt(sine.Average(v => (double)v * v)));
		output.WriteLine($"-20 dBFS sine: level change {change:+0.000;-0.000} dB");
		Assert.InRange(change, -0.1, 0.1);
		Assert.Equal(left, right);
		Assert.Equal(0, limiter.LimitedSamples);
		Assert.Equal(0, limiter.MaxReductionDb);
	}

	// A sine 6 dB over full scale (what the speaker's +3 dB mix makes of a loud centred sound): the limiter brings it to
	// the ceiling as a clean sine; the tanh flattened its tops into near-square (odd harmonics up the whole band).
	[Theory]
	[InlineData(1000)]
	[InlineData(100)]
	[InlineData(3000)]
	public void LoudSine_StaysUnderTheCeiling_WithFarLessDistortionThanTheSoftClip(double hz)
	{
		float[] sine = Sine(hz, 6, Rate);
		(short[] left, _, PeakLimiter limiter) = Limit(sine, sine);
		short[] old = sine.Select(v => OldSoftClip(v)).ToArray();
		// Past the attack (and the first hold/release), over a whole number of periods.
		int from = Rate / 5, length = Rate / 2;
		double limited = Distortion(left, hz, from, length), clipped = Distortion(old, hz, from, length);
		int peak = left.Max(v => Math.Abs((int)v));
		output.WriteLine($"{hz} Hz at +6 dBFS: limiter peak {Db(peak / FullScale):F2} dBFS, distortion {limited:F1} dB, rms {Db(Rms(left.Skip(from)) / FullScale):F2} dBFS | " +
			$"tanh peak {Db(old.Max(v => Math.Abs((int)v)) / FullScale):F2} dBFS, distortion {clipped:F1} dB, rms {Db(Rms(old.Skip(from)) / FullScale):F2} dBFS | max reduction {limiter.MaxReductionDb:F1} dB");
		Assert.True(peak <= PeakLimiter.Ceiling + 0.5, $"peak {peak}");
		Assert.True(limited < -60, $"limiter {limited:F1} dB");
		Assert.True(limited < clipped - 40, $"limiter {limited:F1} dB, tanh {clipped:F1} dB");
	}

	// Sudden bursts out of silence and out of a quiet sound, far over full scale (resampler overshoot plus gain): not one
	// sample past the ceiling.
	[Fact]
	public void TransientBursts_NeverPassTheCeiling()
	{
		Random random = new(37);
		int n = Rate * 2;
		float[] left = new float[n], right = new float[n];
		for (int i = 0; i < n; i++)
		{
			double quiet = 3000 * Math.Sin(2 * Math.PI * 440 * i / Rate);
			// Every 100 ms a 5 ms burst of noise up to +12 dBFS, some starting in a single sample.
			bool burst = i % (Rate / 10) < Rate / 200;
			double scale = burst ? FullScale * 4 * random.NextDouble() : 0;
			left[i] = (float)(quiet + scale * (random.NextDouble() * 2 - 1));
			right[i] = (float)(quiet + scale * (random.NextDouble() * 2 - 1));
		}
		left[12345] = 131068; // a lone full-scale-times-four click
		(short[] outLeft, short[] outRight, PeakLimiter limiter) = Limit(left, right);
		int peak = Math.Max(outLeft.Max(v => Math.Abs((int)v)), outRight.Max(v => Math.Abs((int)v)));
		output.WriteLine($"bursts: peak {peak} ({Db(peak / FullScale):F2} dBFS), ceiling {PeakLimiter.Ceiling:F0}, limited {PeakLimiter.Milliseconds(limiter.LimitedSamples)} ms, max reduction {limiter.MaxReductionDb:F1} dB");
		Assert.True(peak <= PeakLimiter.Ceiling + 0.5, $"peak {peak}");
		Assert.True(limiter.MaxReductionDb > 10);
	}

	// After a loud burst the gain holds for HoldMs, then releases smoothly: back within 0.1 dB about 120 ms after it.
	[Fact]
	public void Gain_RecoversWithinTheReleaseTime()
	{
		PeakLimiter limiter = new();
		int burst = Rate / 50; // 20 ms, 6 dB over the ceiling
		List<(int At, float Gain)> gains = [];
		for (int i = 0; i < Rate / 2; i++)
		{
			float x = i < burst ? PeakLimiter.Ceiling * 2 * (i % 2 == 0 ? 1 : -1) : 1000;
			limiter.Process(x, x, out _, out _);
			gains.Add((i, limiter.Gain));
		}
		float Gain(double msAfter) => gains[burst + (int)(msAfter * Rate / 1000)].Gain;
		output.WriteLine($"gain after the burst: 5 ms {Db(Gain(5)):F2} dB, 20 ms {Db(Gain(20)):F2}, 50 ms {Db(Gain(50)):F2}, 100 ms {Db(Gain(100)):F2}, 120 ms {Db(Gain(120)):F3}");
		Assert.InRange(Db(gains[burst - 1].Gain), -6.1, -5.9);
		Assert.True(Db(Gain(5)) < -5.5); // held
		Assert.True(Db(Gain(120)) > -0.1, $"{Db(Gain(120)):F3} dB");
		// Smooth: no step larger than a small fraction of a dB per sample while releasing.
		for (int i = burst + 1; i < gains.Count; i++)
		{
			Assert.InRange(Db(gains[i].Gain) - Db(gains[i - 1].Gain), -0.01, 0.01);
		}
	}

	// Headphones: one gain for both channels, so a loud left side does not move the sound to the right.
	[Fact]
	public void StereoLink_KeepsTheBalance()
	{
		float[] left = Sine(500, 6, Rate), right = left.Select(v => v * 0.25f).ToArray();
		(short[] outLeft, short[] outRight, _) = Limit(left, right);
		double balance = Db(Rms(outRight.Skip(Rate / 5))) - Db(Rms(outLeft.Skip(Rate / 5)));
		output.WriteLine($"input balance -12.04 dB, output {balance:F3} dB");
		Assert.InRange(balance, Db(0.25) - 0.05, Db(0.25) + 0.05);
		Assert.True(outLeft.Max(v => Math.Abs((int)v)) <= PeakLimiter.Ceiling + 0.5);
	}

	// Program material at a normal level (rms -20 dBFS after the speaker's +3 dB) with a loud hit (+6 dBFS peaks,
	// 50 ms) once a second: the normal part keeps its full level, only the hits (and the release after them) are turned
	// down. This is what the +3 dB speaker gain is for (discussion #32), and it stays.
	[Fact]
	public void NormalMaterial_KeepsTheGain_OnlyThePeaksAreReduced()
	{
		Random random = new(11);
		double Gauss() => Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble());
		int n = Rate * 3;
		float[] mix = new float[n];
		bool[] hit = new bool[n];
		for (int i = 0; i < n; i++)
		{
			hit[i] = i % Rate >= Rate / 2 && i % Rate < Rate / 2 + Rate / 20;
			mix[i] = (float)(Gauss() * FullScale * 0.1 + (hit[i] ? 2 * FullScale * Math.Sin(2 * Math.PI * 80 * i / Rate) : 0));
		}
		(short[] limited, _, PeakLimiter limiter) = Limit(mix, mix);
		short[] old = mix.Select(v => OldSoftClip(v)).ToArray();
		// The normal part: from the start of each second to just before the hit (its look-ahead), and from 200 ms after it.
		bool Normal(int i) => i % Rate < Rate / 2 - Rate / 200 || i % Rate >= Rate / 2 + Rate / 20 + Rate / 5;
		double inDb = Db(Math.Sqrt(Enumerable.Range(0, n).Where(Normal).Average(i => (double)mix[i] * mix[i])) / FullScale);
		double normalDb = Db(Rms(Enumerable.Range(0, n).Where(Normal).Select(i => limited[i])) / FullScale);
		double limitedAll = Db(Rms(limited) / FullScale), oldAll = Db(Rms(old) / FullScale);
		output.WriteLine($"normal part: in {inDb:F2} dBFS rms, out {normalDb:F2} | whole: limiter {limitedAll:F2} dBFS rms, tanh {oldAll:F2}; limited {PeakLimiter.Milliseconds(limiter.LimitedSamples)} of {n * 1000 / Rate} ms, max reduction {limiter.MaxReductionDb:F1} dB");
		Assert.InRange(normalDb - inDb, -0.1, 0.1);
		Assert.InRange(PeakLimiter.Milliseconds(limiter.LimitedSamples), 150, 450);
		Assert.True(limited.Max(v => Math.Abs((int)v)) <= PeakLimiter.Ceiling + 0.5);
	}

	// The worst case for loudness: a dense master that peaks at full scale every few samples (white noise, rms -10 dBFS),
	// after the +3 dB. Its peaks need ~4.5 dB of reduction all the time, so the clean limiter plays it ~4 dB quieter than
	// the tanh, which kept the level only by flattening every peak (the distortion this replaces). Measured, not a goal.
	[Fact]
	public void DenseFullScaleMaster_IsTurnedDownToTheCeiling()
	{
		Random random = new(7);
		double Gauss() => Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble());
		float[] mix = Enumerable.Range(0, Rate * 2)
			.Select(_ => (float)(Math.Clamp(Gauss() * 0.316, -1, 1) * FullScale * Math.Pow(10, 3.0 / 20))).ToArray();
		(short[] limited, _, PeakLimiter limiter) = Limit(mix, mix);
		short[] old = mix.Select(v => OldSoftClip(v)).ToArray();
		double inDb = Db(Math.Sqrt(mix.Average(v => (double)v * v)) / FullScale);
		double limitedDb = Db(Rms(limited) / FullScale), oldDb = Db(Rms(old) / FullScale);
		output.WriteLine($"dense master (+3 dB): in {inDb:F2} dBFS rms, limiter {limitedDb:F2}, tanh {oldDb:F2}; limited {PeakLimiter.Milliseconds(limiter.LimitedSamples)} of {mix.Length * 1000 / Rate} ms, max reduction {limiter.MaxReductionDb:F1} dB");
		Assert.InRange(inDb - limitedDb, 3.5, 4.7);
		Assert.True(limited.Max(v => Math.Abs((int)v)) <= PeakLimiter.Ceiling + 0.5);
	}

	[Fact]
	public void Flush_PutsOutEverySampleInOrder_AndResets()
	{
		PeakLimiter limiter = new();
		List<short> got = [];
		for (int i = 1; i <= 50; i++) // fewer than the delay line holds
		{
			Assert.False(limiter.Process(i, -i, out _, out _));
		}
		Assert.Equal(50, limiter.Pending);
		limiter.Flush((l, r) =>
		{
			Assert.Equal(-l, r);
			got.Add(l);
		});
		Assert.Equal(Enumerable.Range(1, 50).Select(i => (short)i), got);
		Assert.Equal(0, limiter.Pending);
		limiter.Flush((_, _) => Assert.Fail("nothing held"));
	}

	[Fact]
	public void Diagnostics_CountLimitedTime_AndResetPerRead()
	{
		PeakLimiter limiter = new();
		for (int i = 0; i < Rate / 10; i++) // 100 ms of a 1 kHz square 6 dB over the ceiling
		{
			float x = PeakLimiter.Ceiling * 2 * ((i / 22) % 2 == 0 ? 1 : -1);
			limiter.Process(x, x, out _, out _);
		}
		(long samples, double db) = limiter.ReadRecent();
		output.WriteLine($"limited {PeakLimiter.Milliseconds(samples)} ms, max reduction {db:F2} dB");
		Assert.InRange(PeakLimiter.Milliseconds(samples), 95, 100);
		Assert.InRange(db, 5.9, 6.1);
		Assert.Equal((0L, 0.0), limiter.ReadRecent());
		Assert.Equal(samples, limiter.LimitedSamples); // totals are kept
		Assert.Equal("limited 97 ms, max reduction 6.0 dB", SpeakerAudioSender.LimitingText(97, 6.02));
	}

	// The limiter runs per output sample (45 000 a second) on the audio path: no allocation, and a small fraction of real
	// time.
	[Fact]
	public void Process_AllocatesNothing_AndIsCheap()
	{
		PeakLimiter limiter = new();
		float[] sine = Sine(997, 3, Rate);
		for (int i = 0; i < Rate; i++)
		{
			limiter.Process(sine[i], sine[i], out _, out _);
		}
		System.Diagnostics.Stopwatch watch = new();
		long before = GC.GetAllocatedBytesForCurrentThread();
		watch.Start();
		const int Seconds = 10;
		Run(limiter, sine, Seconds);
		watch.Stop();
		long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
		output.WriteLine($"{Seconds} s of stereo audio in {watch.Elapsed.TotalMilliseconds:F1} ms ({watch.Elapsed.TotalMilliseconds / (Seconds * 10):F3} % of real time), {allocated} bytes allocated");
		Assert.Equal(0, allocated);
		Assert.True(watch.Elapsed.TotalSeconds < Seconds * 0.05, $"{watch.Elapsed.TotalMilliseconds:F0} ms");
	}

	// Fully optimized from the start: no tier-up or on-stack replacement of the test's own loop mid-measurement.
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
	private static void Run(PeakLimiter limiter, float[] sine, int seconds)
	{
		for (int s = 0; s < seconds; s++)
		{
			for (int i = 0; i < sine.Length; i++)
			{
				limiter.Process(sine[i], -sine[i], out _, out _);
			}
		}
	}
}
