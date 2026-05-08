using SynzPhantom.Core.Models;

namespace SynzPhantom.Core.Data;

/// <summary>
/// Parses the training_loss_history.csv produced by the WGAN-GP training loop.
/// Supports live reloading via FileSystemWatcher when training writes new epochs.
/// 
/// CSV format (from wgan_gp.py):
///   epoch, d_loss, wasserstein, diagnostic_real, diagnostic_fake, network_loss, total_g_loss
/// </summary>
public sealed class TrainingHistoryParser : IDisposable
{
    private readonly string _csvPath;
    private FileSystemWatcher? _watcher;
    private List<TrainingEpoch> _epochs = [];

    /// <summary>Raised when the CSV file is updated with new training data.</summary>
    public event Action<List<TrainingEpoch>>? OnDataUpdated;

    /// <summary>Current parsed training epochs.</summary>
    public IReadOnlyList<TrainingEpoch> Epochs => _epochs.AsReadOnly();

    public bool FileExists => File.Exists(_csvPath);

    public TrainingHistoryParser(string csvPath)
    {
        _csvPath = csvPath;
    }

    /// <summary>
    /// Parse the CSV file and return all training epochs.
    /// </summary>
    public List<TrainingEpoch> Parse()
    {
        if (!File.Exists(_csvPath))
            return [];

        var epochs = new List<TrainingEpoch>();

        try
        {
            var lines = File.ReadAllLines(_csvPath);
            // Skip header row
            for (int i = 1; i < lines.Length; i++)
            {
                var line = lines[i].Trim();
                if (string.IsNullOrEmpty(line)) continue;

                var parts = line.Split(',');
                if (parts.Length < 7) continue;

                if (int.TryParse(parts[0].Trim(), out int epoch) &&
                    double.TryParse(parts[1].Trim(), out double dLoss) &&
                    double.TryParse(parts[2].Trim(), out double wasserstein) &&
                    double.TryParse(parts[3].Trim(), out double diagReal) &&
                    double.TryParse(parts[4].Trim(), out double diagFake) &&
                    double.TryParse(parts[5].Trim(), out double netLoss) &&
                    double.TryParse(parts[6].Trim(), out double totalGLoss))
                {
                    epochs.Add(new TrainingEpoch(epoch, dLoss, wasserstein, diagReal, diagFake, netLoss, totalGLoss));
                }
            }
        }
        catch (IOException)
        {
            // File may be locked by training process — return what we have
        }

        _epochs = epochs;
        return epochs;
    }

    /// <summary>
    /// Start watching the CSV file for changes. Calls OnDataUpdated when new data is available.
    /// </summary>
    public void StartWatching()
    {
        var dir = Path.GetDirectoryName(_csvPath);
        var file = Path.GetFileName(_csvPath);

        if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(file))
            return;

        if (!Directory.Exists(dir))
            Directory.CreateDirectory(dir);

        _watcher = new FileSystemWatcher(dir, file)
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size,
            EnableRaisingEvents = true,
        };

        _watcher.Changed += OnCsvChanged;
    }

    private void OnCsvChanged(object sender, FileSystemEventArgs e)
    {
        // Small delay to let the training process finish writing
        Thread.Sleep(200);
        var data = Parse();
        OnDataUpdated?.Invoke(data);
    }

    /// <summary>
    /// Stop watching the CSV file.
    /// </summary>
    public void StopWatching()
    {
        if (_watcher is not null)
        {
            _watcher.Changed -= OnCsvChanged;
            _watcher.EnableRaisingEvents = false;
            _watcher.Dispose();
            _watcher = null;
        }
    }

    public void Dispose() => StopWatching();
}
