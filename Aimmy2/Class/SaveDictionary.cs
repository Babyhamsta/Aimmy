using Aimmy2.Class;
using Newtonsoft.Json;
using InputLogic;
using Other;
using System.IO;
using MessageBox = System.Windows.MessageBox;

namespace Class
{
    internal class SaveDictionary
    {
        // Ensure all required directories exist at startup
        public static void EnsureDirectoriesExist()
        {
            var requiredDirectories = new[]
            {
                "bin",
                "bin\\configs",
                "bin\\labels",
                "bin\\models"
            };

            foreach (var dir in requiredDirectories)
            {
                if (!Directory.Exists(dir))
                {
                    try
                    {
                        Directory.CreateDirectory(dir);
                    }
                    catch (Exception ex)
                    {
                        LogManager.Log(LogManager.LogLevel.Error, $"Failed to create directory {dir}: {ex.Message}", true);
                    }
                }
            }
        }
        public static void WriteJSON(IReadOnlyDictionary<string, dynamic> dictionary, string path = "bin\\configs\\Default.cfg", string SuggestedModel = "", string ExtraStrings = "")
        {
            try
            {
                // Ensure the directory exists
                string? directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                var SavedJSONSettings = new Dictionary<string, dynamic>(dictionary);
                if (!string.IsNullOrEmpty(SuggestedModel) && SavedJSONSettings.ContainsKey("Suggested Model"))
                {
                    SavedJSONSettings["Suggested Model"] = SuggestedModel + ".onnx" + ExtraStrings;
                }

                string json = JsonConvert.SerializeObject(SavedJSONSettings, Formatting.Indented);

                // Replace the file in one step so a crash mid-write cannot leave it truncated.
                string temporaryPath = path + ".tmp";
                File.WriteAllText(temporaryPath, json);
                File.Move(temporaryPath, path, true);
            }
            catch (Exception ex)
            {
                // Only show error if it's not a directory creation issue
                MessageBox.Show($"Error writing JSON, please note:\n{ex}");
            }
        }

        public static void LoadJSON(Dictionary<string, dynamic> dictionary, string path = "bin\\configs\\Default.cfg", bool strict = true, bool notifyUser = true)
        {
            LoadJSON(dictionary, path, configuration =>
            {
                foreach (var (key, value) in configuration)
                    if (!strict || dictionary.ContainsKey(key))
                        dictionary[key] = value;
            }, notifyUser);
        }

        internal static void WriteProfile(string path = "bin\\configs\\Default.cfg", string suggestedModel = "",
            string extraStrings = "", bool includeCaptureMethod = true)
        {
            var settings = AimSettings.Current;
            var profile = settings.Sliders.SetItems(settings.Dropdowns)
                .SetItem(SensitivityCurve.ToggleKey, settings.CustomSensitivityCurve);
            if (!includeCaptureMethod) profile = profile.Remove("Screen Capture Method");
            WriteJSON(profile, path, suggestedModel, extraStrings);
        }

        internal static void LoadProfile(string path) =>
            LoadJSON(Dictionary.sliderSettings, path, AimSettings.ApplyProfile);

        internal static void LoadJSON(IReadOnlyDictionary<string, dynamic> dictionary, string path,
            Action<IReadOnlyDictionary<string, dynamic>> apply, bool notifyUser = true)
        {
            try
            {
                // Ensure the directory exists before checking for the file
                string? directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                if (!File.Exists(path))
                {
                    WriteJSON(dictionary, path);
                    apply(new Dictionary<string, dynamic>());
                    return;
                }

                var configuration = JsonConvert.DeserializeObject<Dictionary<string, dynamic>>(File.ReadAllText(path));
                if (configuration == null) return;

                try
                {
                    apply(configuration);
                }
                catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException)
                {
                    LogManager.Log(LogManager.LogLevel.Warning, $"Invalid setting in {path}: {ex.Message}", notifyUser);
                }
            }
            catch (JsonException ex)
            {
                LogManager.Log(LogManager.LogLevel.Error, $"{path} is not valid JSON: {ex.Message}", notifyUser);
                KeepBrokenFile(path);
            }
            catch (Exception ex)
            {
                LogManager.Log(LogManager.LogLevel.Error, $"Could not load {path}: {ex.Message}", notifyUser);
            }
        }

        // The app writes its current settings on exit, which would replace the only copy of a damaged file.
        private static void KeepBrokenFile(string path)
        {
            try
            {
                File.Copy(path, path + ".bak", true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                LogManager.Log(LogManager.LogLevel.Warning, $"Could not back up {path}: {ex.Message}");
            }
        }
    }
}
