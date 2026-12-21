using Other;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;

namespace Aimmy2.UILibrary
{
    /// <summary>
    /// Interaction logic for ADownloadGateway.xaml
    /// </summary>
    public partial class ADownloadGateway : UserControl
    {
        private static readonly HttpClient httpClient = new();

        public ADownloadGateway(string Name, string Path)
        {
            InitializeComponent();
            Title.Content = Name;

            DownloadButton.Click += async (s, e) =>
            {
                if ((string)DownloadButton.Content == "\xE895") return;

                DownloadButton.Content = "\xE895";
                SetupHttpClientHeaders();

                var encodedName = Uri.EscapeDataString(Name);
                var downloadUri = new Uri($"https://github.com/BabyHamsta/Aimmy/raw/Aimmy-V2/{Path}/{encodedName}");
                bool downloadResult = false;
                try
                {
                    downloadResult = await DownloadFileAsync(downloadUri, Path, Name);
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException)
                {
                    LogManager.Log(LogManager.LogLevel.Error, $"Failed to download {Name}: {ex.Message}", true);
                }

                if (downloadResult)
                {
                    LogManager.Log(LogManager.LogLevel.Info, $"Downloaded {Name} to bin/{Path}/{Name}", true);
                    RemoveFromParent();
                }
                else
                {
                    DownloadButton.Content = "\xE896"; // Consider resetting this in both cases for consistency
                }
            };
        }

        private static void SetupHttpClientHeaders()
        {
            if (!httpClient.DefaultRequestHeaders.Contains("User-Agent"))
            {
                httpClient.DefaultRequestHeaders.Add("User-Agent", "Aimmy2");
            }
            if (!httpClient.DefaultRequestHeaders.Contains("Accept"))
            {
                httpClient.DefaultRequestHeaders.Add("Accept", "application/vnd.github.v3+json");
            }
        }

        private static async Task<bool> DownloadFileAsync(Uri uri, string path, string name)
        {
            using var response = await httpClient.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead);

            if (!response.IsSuccessStatusCode)
            {
                LogManager.Log(LogManager.LogLevel.Error, $"Failed to download {name} from {uri}. Status: {response.StatusCode} - {response.ReasonPhrase}", true);
                return false;
            }

            var filePath = Path.Combine("bin", path, name);

            if (Path.GetDirectoryName(filePath) is { Length: > 0 } directory)
                Directory.CreateDirectory(directory);

            // The model and config lists watch this folder, so the final name must only appear once the file is complete.
            var partialPath = filePath + ".part";
            try
            {
                await using (var file = File.Create(partialPath))
                {
                    await response.Content.CopyToAsync(file);
                }
                File.Move(partialPath, filePath, true);
            }
            catch
            {
                File.Delete(partialPath);
                throw;
            }
            return true;
        }

        private void RemoveFromParent() // lol
        {
            if (Parent is StackPanel stackPanel)
            {
                Application.Current.Dispatcher.Invoke(() => stackPanel.Children.Remove(this));
            }
        }
    }
}