using System;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace TyperHyper
{
    public enum DeliveryMode
    {
        HumanTyper = 0,
        InstantPaste = 1
    }

    public class AppConfig
    {
        public string ApiKey { get; set; }
        public string Model { get; set; }
        public string SystemPrompt { get; set; }
        public string TriggerKeyword { get; set; }
        public string CaptureHotkey { get; set; }
        public int DeliveryModeIndex { get; set; }
        public int TypingDelayMs { get; set; }
        public int TypingJitterMs { get; set; }
        public bool CancelTypingOnEscape { get; set; }
        public bool StripMarkdownFences { get; set; }
        public bool HideWindowDuringCapture { get; set; }
        public bool CaptureAllMonitors { get; set; }
        public bool AutoOcrFallback { get; set; }
        public int MaxImageWidth { get; set; }
        public int JpegQuality { get; set; }

        public AppConfig()
        {
            ApiKey = "";
            Model = "nvidia/nemotron-3.5-super-vl:free";
            SystemPrompt =
                "Analyze the entire screenshot carefully. " +
                "If it contains a programming, coding, or algorithm question, respond ONLY with clean, complete, compilable C++ code that solves it (no markdown code fences, no extra prose outside code comments). " +
                "If it contains multiple-choice, math, short-answer, or general content, provide a direct, accurate, concise answer.";
            TriggerKeyword = "/go";
            CaptureHotkey = "Ctrl+Shift+S";
            DeliveryModeIndex = (int)DeliveryMode.HumanTyper;
            TypingDelayMs = 12;
            TypingJitterMs = 6;
            CancelTypingOnEscape = true;
            StripMarkdownFences = true;
            HideWindowDuringCapture = true;
            CaptureAllMonitors = true;
            AutoOcrFallback = true;
            MaxImageWidth = 1920;
            JpegQuality = 85;
        }

        public DeliveryMode GetDeliveryMode()
        {
            if (DeliveryModeIndex == (int)DeliveryMode.InstantPaste)
            {
                return DeliveryMode.InstantPaste;
            }
            return DeliveryMode.HumanTyper;
        }

        public static string GetConfigDirectory()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return Path.Combine(appData, "TyperHyper");
        }

        public static string GetConfigPath()
        {
            return Path.Combine(GetConfigDirectory(), "config.json");
        }

        public static string GetLogPath()
        {
            return Path.Combine(GetConfigDirectory(), "typerhyper.log");
        }

        public static AppConfig Load()
        {
            AppConfig cfg = new AppConfig();
            string path = GetConfigPath();
            try
            {
                if (File.Exists(path))
                {
                    string json = File.ReadAllText(path, Encoding.UTF8);
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    AppConfig loaded = ser.Deserialize<AppConfig>(json);
                    if (loaded != null)
                    {
                        cfg = loaded;
                    }
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("Config.Load", ex);
            }

            if (string.IsNullOrWhiteSpace(cfg.ApiKey))
            {
                string envKey = Environment.GetEnvironmentVariable("OPENROUTER_API_KEY");
                if (!string.IsNullOrWhiteSpace(envKey))
                {
                    cfg.ApiKey = envKey.Trim();
                }
            }

            if (string.IsNullOrWhiteSpace(cfg.Model))
            {
                cfg.Model = "nvidia/nemotron-3.5-super-vl:free";
            }
            if (string.IsNullOrWhiteSpace(cfg.TriggerKeyword))
            {
                cfg.TriggerKeyword = "/go";
            }
            if (string.IsNullOrWhiteSpace(cfg.CaptureHotkey))
            {
                cfg.CaptureHotkey = "Ctrl+Shift+S";
            }
            if (cfg.TypingDelayMs < 1 || cfg.TypingDelayMs > 250)
            {
                cfg.TypingDelayMs = 12;
            }
            if (cfg.TypingJitterMs < 0 || cfg.TypingJitterMs > 100)
            {
                cfg.TypingJitterMs = 6;
            }
            if (cfg.MaxImageWidth < 640)
            {
                cfg.MaxImageWidth = 1920;
            }
            if (cfg.JpegQuality < 30 || cfg.JpegQuality > 100)
            {
                cfg.JpegQuality = 85;
            }

            return cfg;
        }

        public void Save()
        {
            string dir = GetConfigDirectory();
            if (!Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            JavaScriptSerializer ser = new JavaScriptSerializer();
            string json = ser.Serialize(this);
            string targetPath = GetConfigPath();
            string tempPath = targetPath + ".tmp";

            File.WriteAllText(tempPath, json, Encoding.UTF8);
            if (File.Exists(targetPath))
            {
                File.Replace(tempPath, targetPath, null);
            }
            else
            {
                File.Move(tempPath, targetPath);
            }
        }
    }

    public static class AppLog
    {
        private static readonly object _logLock = new object();

        public static void Error(string context, Exception ex)
        {
            Write("ERROR", context + ": " + (ex != null ? ex.ToString() : "null"));
        }

        public static void Info(string message)
        {
            Write("INFO", message);
        }

        private static void Write(string level, string message)
        {
            lock (_logLock)
            {
                try
                {
                    string dir = AppConfig.GetConfigDirectory();
                    if (!Directory.Exists(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }
                    string logPath = AppConfig.GetLogPath();
                    if (File.Exists(logPath))
                    {
                        FileInfo fi = new FileInfo(logPath);
                        if (fi.Length > 512 * 1024)
                        {
                            string backup = logPath + ".old";
                            if (File.Exists(backup)) File.Delete(backup);
                            File.Move(logPath, backup);
                        }
                    }

                    string line = string.Format(
                        "[{0}] [{1}] {2}{3}",
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                        level,
                        message,
                        Environment.NewLine);
                    File.AppendAllText(logPath, line, Encoding.UTF8);
                }
                catch
                {
                }
            }
        }
    }
}
