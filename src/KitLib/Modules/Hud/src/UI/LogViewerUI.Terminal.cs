using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using KitLib.Logging;
using KitLib.Modding;
using MegaCrit.Sts2.Core.Logging;

namespace KitLib.UI;

internal static partial class LogViewerUI {
    private static readonly Regex TerminalEscape = new(@"\x1b\[([0-9;]*)m", RegexOptions.Compiled);
    private static readonly string[] TerminalPalette = [
        "#000000", "#cd3131", "#0dbc79", "#e5e510",
        "#2472c8", "#bc3fbc", "#11a8cd", "#e5e5e5",
        "#666666", "#f14c4c", "#23d18b", "#f5f543",
        "#3b8eea", "#d670d6", "#29b8db", "#ffffff",
    ];

    internal static string BuildTerminalText(List<LogCollector.Entry> entries, LogViewerFilterSnapshot? filter) {
        var loaded = ModRuntime.Catalog.GetIdSet();
        var aliases = LogModSourceResolver.BuildAliasLookup(loaded);
        var visible = new Dictionary<string, bool>(StringComparer.Ordinal);
        if (filter != null) {
            foreach (var source in filter.HiddenSources)
                visible[source] = false;
        }
        LogLevel? minimum = filter?.MinLevel switch {
            "info" => LogLevel.Info,
            "warn" => LogLevel.Warn,
            "error" => LogLevel.Error,
            _ => null,
        };
        var (filtered, _, _) = FilterEntries(entries, minimum, filter?.TextFilter ?? "",
            visible, loaded, aliases, countSuppression: false);
        var output = new StringBuilder(filtered.Count * 100);
        foreach (var (entry, _) in filtered) {
            if (LogCollector.IsSessionBoundary(entry)) {
                output.Append("[color=#888888]──── ")
                    .Append(EscapeBbCode(LogCollector.SessionBoundaryMarker))
                    .Append(" ────[/color]\n");
                continue;
            }
            string time = entry.HasWallClockTime && !entry.IsFromFile
                ? entry.Time.ToString("HH:mm:ss")
                : "--:--:--";
            string level = entry.IsFromFile ? "" : LevelBadge(entry.Level) + " ";
            string color = entry.Level switch {
                LogLevel.Error => "#f14c4c",
                LogLevel.Warn => "#e5c07b",
                LogLevel.Debug or LogLevel.VeryDebug => "#888888",
                _ => "#e2e2e2",
            };
            output.Append("[color=#888888]").Append(time).Append("[/color] ");
            if (level.Length > 0)
                output.Append("[color=").Append(color).Append("]").Append(level).Append("[/color]");
            AppendTerminalAnsi(output, entry.Text, color);
            output.Append('\n');
        }
        return output.ToString();
    }

    private static void AppendTerminalAnsi(StringBuilder output, string text, string initialColor) {
        string color = initialColor;
        int offset = 0;
        foreach (Match match in TerminalEscape.Matches(text)) {
            AppendTerminalSpan(output, text[offset..match.Index], color);
            var parts = match.Groups[1].Value.Split(';');
            for (int i = 0; i < parts.Length; i++) {
                if (!int.TryParse(parts[i], out int code))
                    code = 0;
                if (code == 0 || code == 39)
                    color = initialColor;
                else if (code is >= 30 and <= 37)
                    color = TerminalPalette[code - 30];
                else if (code is >= 90 and <= 97)
                    color = TerminalPalette[code - 90 + 8];
                else if (code == 38 && i + 2 < parts.Length && parts[i + 1] == "5" &&
                         int.TryParse(parts[i + 2], out int index) && index is >= 0 and <= 255) {
                    color = Terminal256Color(index);
                    i += 2;
                }
                else if (code == 38 && i + 4 < parts.Length && parts[i + 1] == "2" &&
                         int.TryParse(parts[i + 2], out int red) && red is >= 0 and <= 255 &&
                         int.TryParse(parts[i + 3], out int green) && green is >= 0 and <= 255 &&
                         int.TryParse(parts[i + 4], out int blue) && blue is >= 0 and <= 255) {
                    color = $"#{red:X2}{green:X2}{blue:X2}";
                    i += 4;
                }
            }
            offset = match.Index + match.Length;
        }
        AppendTerminalSpan(output, text[offset..], color);
    }

    private static void AppendTerminalSpan(StringBuilder output, string text, string color) {
        if (text.Length == 0)
            return;
        output.Append("[color=").Append(color).Append(']')
            .Append(EscapeBbCode(text)).Append("[/color]");
    }

    private static string Terminal256Color(int index) {
        if (index < 16)
            return TerminalPalette[index];
        if (index >= 232) {
            int gray = 8 + (index - 232) * 10;
            return $"#{gray:X2}{gray:X2}{gray:X2}";
        }
        index -= 16;
        int[] levels = [0, 95, 135, 175, 215, 255];
        return $"#{levels[index / 36]:X2}{levels[index / 6 % 6]:X2}{levels[index % 6]:X2}";
    }
}
