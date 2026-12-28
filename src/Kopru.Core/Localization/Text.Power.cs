// SPDX-License-Identifier: GPL-3.0-or-later
namespace Kopru.Core.Localization;

// User-facing texts of power-off, measured latency and the diagnostics export.
public static partial class Text
{
	public static string PowerOffDone(Language? l = null) => T(l, "Power.OffDone");

	public static string PowerOffFailed(Language? l = null) => T(l, "Power.OffFailed");

	public static string PowerOffIdle(double minutes, Language? l = null) => T(l, "Power.OffIdle", A("minutes", minutes, "F0"));

	public static string PowerOffWhenIdleSetting(Language? l = null) => T(l, "Power.OffWhenIdleSetting");

	// Source catalogs are owner-maintained. Keep these together until the keys are added.
	public static (string Label, string Short, string Hint) KeyboardMouseFeedback(Language? l = null) =>
		(l ?? Localizer.Current).Code switch
		{
			"zh-Hans" => ("使用键鼠时暂停反馈", "操作手柄即可恢复震动和扳机效果。",
				"在其他应用中使用键盘或鼠标时，暂停震动、触觉反馈和自适应扳机。手柄保持连接，操作手柄即可恢复。"),
			"tr" => ("Klavye ve Farede Duraklat", "Kumandayı kullanınca titreşim ve tetikler geri gelir.",
				"Başka bir uygulamada klavye veya fare kullanırken titreşimi, haptiği ve uyarlanabilir tetikleri duraklatır. Kumanda bağlı kalır ve kullanıldığında efektler geri gelir."),
			"pt-BR" => ("Pausar com teclado ou mouse", "Use o controle para reativar a vibração e os gatilhos.",
				"Suspende a vibração, a resposta tátil e os gatilhos adaptáveis ao usar o teclado ou o mouse em outro aplicativo. O controle permanece conectado."),
			"ru" => ("Пауза при игре с клавиатурой или мышью", "Возьмите геймпад в руки и нажмите кнопку для возврата эффектов.",
				"При использовании клавиатуры или мыши в другом приложении вибрация, тактильная отдача и адаптивные триггеры отключаются. Геймпад остаётся подключённым."),
			_ => ("Pause on Keyboard or Mouse", "Use the controller to resume vibration and triggers.",
				"Pause rumble, haptics and adaptive triggers when using the keyboard or mouse in another app. The controller stays connected and feedback resumes on controller input.")
		};

	// "Pause Haptics In Silence" (Settings, General, Power).
	public static string PauseHapticsInSilence(Language? l = null) => T(l, "Pause.HapticsInSilence");

	public static string PauseHapticsInSilenceShort(Language? l = null) => T(l, "Pause.HapticsInSilenceShort");

	public static string PauseHapticsInSilenceHint(Language? l = null) => T(l, "Pause.HapticsInSilenceHint");

	public static string LatencyValue(double p50, double p99, double relay, Language? l = null) => T(l, "Latency.Value", A("p50", p50, "F1"), A("p99", p99, "F1"), A("relay", relay, "F2"));

	public static string LatencyUnknown(Language? l = null) => T(l, "Latency.Unknown");

	public static string DiagnosticsSaved(string path, Language? l = null) => T(l, "Diagnostics.Saved", A("path", path));

	public static string DiagnosticsFailed(string detail, Language? l = null) => T(l, "Diagnostics.Failed", A("detail", detail));
}
