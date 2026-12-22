using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace VoidUI.Services
{
    // Writes the graphics page into Rust's own cfg/client.cfg. Rust rewrites that
    // file when it exits, so edits only stick while the game is closed.
    public class RustConfigService
    {
        private static readonly string[] GameProcesses = { "Rust", "RustClient" };

        private readonly SteamService _steam;

        public RustConfigService(SteamService steam) => _steam = steam;

        public string? ClientCfgPath
        {
            get
            {
                var det = _steam.DetectSteam();
                return det.Success && File.Exists(det.ClientCfg) ? det.ClientCfg : null;
            }
        }

        public static string BackupFor(string cfgPath) => cfgPath + ".sweety-void.bak";

        private static bool IsGameRunning() =>
            GameProcesses.Any(name => Process.GetProcessesByName(name).Length > 0);

        // Returns null on success, otherwise the reason nothing was written.
        public string? Apply(IReadOnlyDictionary<string, string> cvars)
        {
            var path = ClientCfgPath;
            if (path == null) return "Rust client.cfg not found";
            if (IsGameRunning()) return "Rust is running - close it first";

            try
            {
                var text = File.ReadAllText(path);
                var backup = BackupFor(path);
                if (!File.Exists(backup)) File.Copy(path, backup);

                foreach (var pair in cvars)
                    text = SetLine(text, pair.Key, pair.Value);

                File.WriteAllText(path, text);
                return null;
            }
            catch (Exception ex)
            {
                return "Write failed: " + ex.Message;
            }
        }

        public string? RestoreBackup()
        {
            var path = ClientCfgPath;
            if (path == null) return "Rust client.cfg not found";

            var backup = BackupFor(path);
            if (!File.Exists(backup)) return "No backup yet";
            if (IsGameRunning()) return "Rust is running - close it first";

            try
            {
                File.Copy(backup, path, true);
                return null;
            }
            catch (Exception ex)
            {
                return "Restore failed: " + ex.Message;
            }
        }

        public Dictionary<string, string> Read(IReadOnlyCollection<string> names)
        {
            var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var path = ClientCfgPath;
            if (path == null) return found;

            try
            {
                foreach (var line in File.ReadAllLines(path))
                {
                    var m = Regex.Match(line.Trim(), @"^(\S+)\s+""(.*)""$");
                    if (m.Success && names.Contains(m.Groups[1].Value, StringComparer.OrdinalIgnoreCase))
                        found[m.Groups[1].Value] = m.Groups[2].Value;
                }
            }
            catch { }

            return found;
        }

        private static string SetLine(string text, string name, string value)
        {
            var line = name + " \"" + value + "\"";
            var pattern = new Regex(@"^(\s*)" + Regex.Escape(name) + @"(\s+)\S.*$",
                                    RegexOptions.Multiline | RegexOptions.IgnoreCase);

            if (pattern.IsMatch(text))
                return pattern.Replace(text, m => m.Groups[1].Value + name + m.Groups[2].Value + "\"" + value + "\"");

            return text.Length == 0 || text.EndsWith("\n") ? text + line + "\n" : text + "\n" + line + "\n";
        }

        public static string Num(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
    }
}
