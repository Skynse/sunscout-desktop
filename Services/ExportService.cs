using System.IO.Compression;
using System.Text;
using System.Text.Json;
using SunScout.Desktop.Models;

namespace SunScout.Desktop.Services;

public sealed class ExportService
{
    private readonly DatabaseService _database;

    public ExportService(DatabaseService database) => _database = database;

    public async Task<string> ExportProjectZipAsync(long datasetId, string destinationZipPath)
    {
        var dataset = _database.GetDataset(datasetId)
            ?? throw new InvalidOperationException("Project not found.");

        var assets = _database.GetDatasetAssets(datasetId)
            .Where(a => a.IsLabeled)
            .ToList();

        if (assets.Count == 0)
        {
            throw new InvalidOperationException("No labeled assets to export.");
        }

        var labels = dataset.Labels.Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
        var tempDir = Path.Combine(Path.GetTempPath(), $"sunscout_export_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var imagesDir = Path.Combine(tempDir, "images");
            var labelsDir = Path.Combine(tempDir, "labels");
            Directory.CreateDirectory(imagesDir);
            Directory.CreateDirectory(labelsDir);

            await File.WriteAllTextAsync(
                Path.Combine(tempDir, "classes.txt"),
                string.Join('\n', labels));

            var yaml = new StringBuilder()
                .AppendLine("train: ./images")
                .AppendLine("val: ./images")
                .AppendLine($"nc: {labels.Count}")
                .AppendLine($"names: [{string.Join(", ", labels.Select(l => $"'{l}'"))}]")
                .ToString();
            await File.WriteAllTextAsync(Path.Combine(tempDir, "dataset.yaml"), yaml);

            var manifest = new List<object>();
            foreach (var asset in assets)
            {
                var source = new ImageStorageService().GetAbsolutePath(asset.FilePath);
                if (!File.Exists(source))
                {
                    continue;
                }

                var ext = Path.GetExtension(asset.OriginalName);
                if (string.IsNullOrWhiteSpace(ext))
                {
                    ext = Path.GetExtension(source);
                }

                var imageName = $"{asset.Id}{ext}";
                File.Copy(source, Path.Combine(imagesDir, imageName), overwrite: true);

                var classId = labels.FindIndex(l =>
                    string.Equals(l, asset.UserLabel, StringComparison.OrdinalIgnoreCase));
                if (classId >= 0)
                {
                    await File.WriteAllTextAsync(
                        Path.Combine(labelsDir, $"{asset.Id}.txt"),
                        classId.ToString());
                }

                manifest.Add(new
                {
                    asset.Id,
                    asset.OriginalName,
                    asset.UserLabel,
                    asset.PredictedLabel,
                    asset.PredictedConfidence,
                    asset.PanelCount,
                });
            }

            await File.WriteAllTextAsync(
                Path.Combine(tempDir, "manifest.json"),
                JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));

            if (File.Exists(destinationZipPath))
            {
                File.Delete(destinationZipPath);
            }

            ZipFile.CreateFromDirectory(tempDir, destinationZipPath);
            return destinationZipPath;
        }
        finally
        {
            try
            {
                Directory.Delete(tempDir, recursive: true);
            }
            catch
            {
                // ignored
            }
        }
    }
}
