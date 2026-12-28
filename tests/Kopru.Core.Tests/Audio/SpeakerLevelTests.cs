// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using Kopru.Core.Audio;
using Xunit;
using Xunit.Abstractions;

namespace Kopru.Core.Tests;

// Discussion #32: the built-in speaker over Bluetooth was clearly quieter than over USB. Over USB the speaker plays the
// game's right channel as sent; over Bluetooth the sender mixes L + R to mono (and limits peaks, and encodes). These measure
// the level the speaker gets (the PCM handed to the encoder) against that right channel, for kinds of game sound.
public class SpeakerLevelTests(ITestOutputHelper output)
{
	private const int Frames = 48000 * 2;

	private static double Db(double x) => 20 * Math.Log10(Math.Max(x, 1e-9));

	private static double Gauss(Random r) => Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble());

	// Returns (speaker rms minus USB right-channel rms in dB, speaker peak in dBFS).
	private static (double VsUsb, double Peak) Measure(Func<int, (double L, double R)> signal)
	{
		double[] right = new double[Frames];
		byte[] audio = new byte[Frames * 8];
		for (int i = 0; i < Frames; i++)
		{
			(double l, double r) = signal(i);
			right[i] = r;
			BinaryPrimitives.WriteInt16LittleEndian(audio.AsSpan(i * 8), (short)Math.Round(Math.Clamp(l, -1, 1) * 32767));
			BinaryPrimitives.WriteInt16LittleEndian(audio.AsSpan(i * 8 + 2), (short)Math.Round(Math.Clamp(r, -1, 1) * 32767));
		}
		FakeOpusEncoder encoder = new();
		using SpeakerAudioSender sender = new(encoder);
		sender.Push(audio);
		byte[] opus = new byte[SpeakerReports.OpusFrameBytes];
		while (sender.TakeFrame(opus))
		{
		}
		// Past the first frames (fade-in, the resampler's start); the speaker plays the right channel of the frame.
		short[] played = encoder.Frames.Skip(2).SelectMany(f => f.Where((_, k) => k % 2 == 1)).ToArray();
		double rms = Math.Sqrt(played.Average(s => (double)s * s)) / 32768;
		double usb = Math.Sqrt(right.Average(x => x * x));
		return (Db(rms) - Db(usb), Db(played.Max(s => Math.Abs((int)s)) / 32768.0));
	}

	public static TheoryData<string> Sounds => new() { "centred tone", "centred loud mix", "wide mix", "uncorrelated stereo" };

	private static Func<int, (double L, double R)> Signal(string name)
	{
		Random rnd = new(7);
		return name switch
		{
			"centred tone" => i => { double s = 0.5 * Math.Sin(2 * Math.PI * 200 * i / 48000); return (s, s); },
			// A loud, limited master: rms -10 dBFS, peaks at full scale.
			"centred loud mix" => _ => { double s = Math.Clamp(Gauss(rnd) * 0.316, -1, 1); return (s, s); },
			// 70 % of the sound shared by both sides, rms -12 dBFS.
			"wide mix" => _ => { double c = Gauss(rnd), a = Gauss(rnd), b = Gauss(rnd); return (0.251 * (0.84 * c + 0.55 * a), 0.251 * (0.84 * c + 0.55 * b)); },
			_ => _ => (Gauss(rnd) * 0.178, Gauss(rnd) * 0.178),
		};
	}

	// With DefaultSpeakerGainDb = 0 (unity pass-through after AudioOutput keeps NoiseCancelEnable and EchoCancelEnable set),
	// centred sound matches the USB right channel (~-0.1 dB, peak -6.0 dBFS), while (L + R) / 2 naturally measures lower for
	// wide (-1.8 dB) and uncorrelated stereo (-4.0 dB, including the 20 kHz resampler roll-off on white noise). The dense
	// full-scale master is held at the -1.5 dBFS limiter ceiling (-2.1 dB vs USB).
	[Theory]
	[MemberData(nameof(Sounds))]
	public void Speaker_MatchesUnityForCentredSound_AndStaysUnderTheCeiling(string sound)
	{
		(double vsUsb, double peak) = Measure(Signal(sound));
		output.WriteLine($"{sound}: {vsUsb:+0.0;-0.0} dB vs the USB right channel, peak {peak:F1} dBFS");
		(double low, double high) = sound switch
		{
			"centred tone" => (-0.5, 0.5),
			"centred loud mix" => (-2.6, -1.5),
			"wide mix" => (-2.5, -1.0),
			_ => (-4.5, -3.5),
		};
		Assert.InRange(vsUsb, low, high);
		Assert.True(peak <= -1.3, $"peak {peak:F2} dBFS");
	}
}
