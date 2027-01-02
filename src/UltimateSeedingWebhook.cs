using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using HarmonyLib;
using UnityEngine;

namespace PuckUltimateFrisbeeMod
{
    public static class UltimateSeedingWebhook
    {
        private static bool _armed = false;
        private static string _webhookUrl = "";
        private static string _serverName = "Ultimate Frisbee Public";
        private static float _cooldownSeconds = 1800f; // 30 minutes default
        private static readonly HashSet<int> _triggerCounts = new HashSet<int> { 1, 3 };

        private static float _nextCheckTime = 0f;
        private static float _lastPostTime = -99999f;
        private static int _lastPlayerCount = 0;
        private static float _emptySinceTime = -1f;
        private static int _highestPostedCountInSession = 0;

        public static void Initialize()
        {
            Dispose();

            if (!UltimateFrisbeePlugin.IsHeadlessServer)
                return;

            // Never fire public LFG pings from private automated match servers
            if (UltimateMatchReporter.IsMatchServer)
                return;

            string configPath = FindConfigPath();
            if (string.IsNullOrEmpty(configPath))
            {
                UltimateFrisbeePlugin.ModLogger.Info("UltimateSeedingWebhook: No seeding_config.json found (disabled).");
                return;
            }

            try
            {
                string raw = File.ReadAllText(configPath, Encoding.UTF8);
                _webhookUrl = ExtractJsonString(raw, "webhook_url");
                string name = ExtractJsonString(raw, "server_name");
                if (!string.IsNullOrEmpty(name)) _serverName = name;

                float cooldownMin = ExtractJsonFloat(raw, "cooldown_minutes", 30f);
                _cooldownSeconds = Mathf.Max(60f, cooldownMin * 60f);

                var parsedCounts = ExtractJsonIntArray(raw, "trigger_player_counts");
                if (parsedCounts.Count > 0)
                {
                    _triggerCounts.Clear();
                    foreach (int c in parsedCounts) _triggerCounts.Add(c);
                }

                if (!string.IsNullOrEmpty(_webhookUrl))
                {
                    _armed = true;
                    _nextCheckTime = Time.realtimeSinceStartup + 10f;
                    UltimateFrisbeePlugin.ModLogger.Info(
                        $"UltimateSeedingWebhook: Armed for '{_serverName}' (cooldown={cooldownMin:F0}m, triggers=[{string.Join(",", _triggerCounts)}]).");
                }
            }
            catch (Exception ex)
            {
                UltimateFrisbeePlugin.ModLogger.Error($"UltimateSeedingWebhook: Failed reading seeding_config.json: {ex}");
            }
        }

        public static void Dispose()
        {
            _armed = false;
            _lastPlayerCount = 0;
            _highestPostedCountInSession = 0;
            _emptySinceTime = -1f;
        }

        public static void Tick()
        {
            if (!_armed || !NetworkRoles.IsServer || UltimateMatchReporter.IsMatchServer)
                return;

            float now = Time.realtimeSinceStartup;
            if (now < _nextCheckTime) return;
            _nextCheckTime = now + 10f;

            var players = PlayerRegistry.GetPlayers(false)
                .Where(p => p != null && !UltimateBotIdentity.IsBot(p))
                .ToList();
            int count = players.Count;

            if (count == 0)
            {
                if (_emptySinceTime < 0f) _emptySinceTime = now;
                else if (now - _emptySinceTime >= 600f)
                {
                    // Server has been empty 10+ minutes; reset session threshold ladder
                    _highestPostedCountInSession = 0;
                }
                _lastPlayerCount = 0;
                return;
            }

            _emptySinceTime = -1f;

            // Trigger only when player count crosses upward past a configured milestone
            if (count > _lastPlayerCount && count > _highestPostedCountInSession)
            {
                int matchedThreshold = _triggerCounts
                    .Where(t => t <= count && t > _highestPostedCountInSession)
                    .OrderByDescending(t => t)
                    .FirstOrDefault();

                if (matchedThreshold > 0 && (now - _lastPostTime >= _cooldownSeconds))
                {
                    _lastPostTime = now;
                    _highestPostedCountInSession = matchedThreshold;

                    string names = string.Join(", ", players
                        .Select(p => string.IsNullOrEmpty(p.Username) ? "Player" : p.Username)
                        .Take(6));

                    string phase = UltimateRulesManager.IsWarmup ? "Warmup / Disc Golf" : "Live Match";
                    string title = count == 1
                        ? $"Lobby Seeding on {_serverName}!"
                        : $"{count} Players Active on {_serverName}!";
                    string desc = count == 1
                        ? $"**{names}** just jumped in for {phase}. Hop on to get a game going!"
                        : $"**{names}** are on the field ({phase}). Jump in and join the game!";

                    string payload =
                        "{" +
                        "\"embeds\":[{" +
                        $"\"title\":\"{EscapeJson(title)}\"," +
                        $"\"description\":\"{EscapeJson(desc)}\"," +
                        "\"color\":3066993" +
                        "}]" +
                        "}";

                    Task.Run(() => PostWebhook(payload));
                }
            }

            _lastPlayerCount = count;
        }

        private static string FindConfigPath()
        {
            string cwdPath = Path.Combine(Directory.GetCurrentDirectory(), "seeding_config.json");
            if (File.Exists(cwdPath)) return cwdPath;

            if (!string.IsNullOrEmpty(UltimateFrisbeePlugin.PluginDirectory))
            {
                string pluginPath = Path.Combine(UltimateFrisbeePlugin.PluginDirectory, "seeding_config.json");
                if (File.Exists(pluginPath)) return pluginPath;
            }
            return null;
        }

        private static void PostWebhook(string jsonPayload)
        {
            try
            {
                string curlExe = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "curl.exe" : "/usr/bin/curl";
                var psi = new ProcessStartInfo
                {
                    FileName = curlExe,
                    Arguments = $"-sS -f -m 10 -X POST -H \"Content-Type: application/json\" --data-binary @- \"{_webhookUrl}\"",
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                using (var proc = Process.Start(psi))
                {
                    using (var writer = new StreamWriter(proc.StandardInput.BaseStream, new UTF8Encoding(false)))
                    {
                        writer.Write(jsonPayload);
                    }
                    string stderr = proc.StandardError.ReadToEnd();
                    proc.WaitForExit(12000);

                    if (proc.ExitCode == 0)
                        UltimateFrisbeePlugin.ModLogger.Info($"UltimateSeedingWebhook: Posted lobby alert for '{_serverName}'.");
                    else
                        UltimateFrisbeePlugin.ModLogger.Warning($"UltimateSeedingWebhook: curl exited {proc.ExitCode}: {stderr.Trim()}");
                }
            }
            catch (Exception ex)
            {
                UltimateFrisbeePlugin.ModLogger.Warning($"UltimateSeedingWebhook: Failed posting alert: {ex.Message}");
            }
        }

        private static string ExtractJsonString(string json, string key)
        {
            var m = Regex.Match(json, $"\"{Regex.Escape(key)}\"\\s*:\\s*\"([^\"]*)\"");
            return m.Success ? m.Groups[1].Value : "";
        }

        private static float ExtractJsonFloat(string json, string key, float fallback)
        {
            var m = Regex.Match(json, $"\"{Regex.Escape(key)}\"\\s*:\\s*([0-9]+(?:\\.[0-9]+)?)");
            return m.Success && float.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out float val) ? val : fallback;
        }

        private static List<int> ExtractJsonIntArray(string json, string key)
        {
            var list = new List<int>();
            var m = Regex.Match(json, $"\"{Regex.Escape(key)}\"\\s*:\\s*\\[([^\\]]*)\\]");
            if (!m.Success) return list;
            foreach (Match num in Regex.Matches(m.Groups[1].Value, @"\d+"))
            {
                if (int.TryParse(num.Value, out int v) && v > 0) list.Add(v);
            }
            return list;
        }

        private static string EscapeJson(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", " ").Replace("\r", "");
        }
    }

    [HarmonyPatch(typeof(PhysicsManager), "Update")]
    public static class PhysicsManager_SeedingWebhook_Patch
    {
        [HarmonyPostfix]
        public static void Postfix()
        {
            UltimateSeedingWebhook.Tick();
        }
    }
}