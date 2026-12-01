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
                File.WriteAllText(path, json);
            }
            catch (Exception ex)
            {
                // Only show error if it's not a directory creation issue
                MessageBox.Show($"Error writing JSON, please note:\n{ex}");
            }
        }

        public static void LoadJSON(Dictionary<string, dynamic> dictionary, string path = "bin\\configs\\Default.cfg", bool strict = true)
        {
            LoadJSON(dictionary, path, configuration =>
            {
                foreach (var (key, value) in configuration)
                    if (!strict || dictionary.ContainsKey(key))
                        dictionary[key] = value;
            });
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
            Action<IReadOnlyDictionary<string, dynamic>> apply)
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
                    LogManager.Log(LogManager.LogLevel.Warning, $"Invalid setting in {path}: {ex.Message}", true);
                }
            }
            catch (Exception ex)
            {
                // If there's an error loading, try to recreate the file with defaults
                try
                {
                    WriteJSON(dictionary, path);
                }
                catch
                {
                    // Only show error if we can't even create a default file
                    MessageBox.Show("Error loading JSON, please note:\n" + ex.ToString());
                }
            }
        }
    }
}
