using System.Text;

namespace WxKit;

internal static class CommandLabel {
	public static string Shortcut(string label) {
		int tab = label.IndexOf('\t', StringComparison.Ordinal);
		if (tab < 0) return string.Empty;
		string shortcut = label[(tab + 1)..];
		return OperatingSystem.IsMacOS() ? OnMac(shortcut) : shortcut;
	}

	public static string WithoutShortcut(string label) {
		int tab = label.IndexOf('\t', StringComparison.Ordinal);
		return tab < 0 ? label : label[..tab];
	}

	public static string Plain(string label) {
		string text = WithoutShortcut(label);
		StringBuilder plain = new(text.Length);
		for (int index = 0; index < text.Length; index++) {
			// East Asian labels have the mnemonic after the text, as in "Save(&S)".
			if (text.AsSpan(index) is ['(', '&', not '&', ')', ..]) {
				while (plain.Length > 0 && plain[^1] == ' ') plain.Length--;
				index += 3;
				continue;
			}
			if (text[index] == '&' && ++index == text.Length) break;
			plain.Append(text[index]);
		}
		string result = plain.ToString();
		if (result.EndsWith("...", StringComparison.Ordinal)) result = result[..^3];
		else if (result.EndsWith('\u2026')) result = result[..^1];
		return result.TrimEnd();
	}

	internal static string OnMac(string shortcut) => shortcut
		.Replace("RawCtrl+", "\u2303", StringComparison.OrdinalIgnoreCase)
		.Replace("Ctrl+", "\u2318", StringComparison.OrdinalIgnoreCase)
		.Replace("Alt+", "\u2325", StringComparison.OrdinalIgnoreCase)
		.Replace("Shift+", "\u21E7", StringComparison.OrdinalIgnoreCase);
}
