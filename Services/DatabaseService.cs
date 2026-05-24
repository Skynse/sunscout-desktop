using System.Text.Json;
using Microsoft.Data.Sqlite;
using SunScout.Desktop.Models;

namespace SunScout.Desktop.Services;

public sealed class DatabaseService
{
    private static readonly JsonSerializerOptions JsonOptions = new();

    public void Initialize()
    {
        AppPaths.EnsureDataDirectories();
        using var connection = OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            PRAGMA foreign_keys = ON;

            CREATE TABLE IF NOT EXISTS datasets (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                name TEXT NOT NULL,
                description TEXT NOT NULL DEFAULT '',
                source_type TEXT NOT NULL DEFAULT 'mixed',
                labels TEXT NOT NULL DEFAULT '["Clean","Bird-drop","Dusty","Electrical-damage","Physical-Damage","Snow-Covered"]',
                asset_count INTEGER NOT NULL DEFAULT 0,
                labeled_count INTEGER NOT NULL DEFAULT 0,
                analyzed_count INTEGER NOT NULL DEFAULT 0,
                created_at INTEGER NOT NULL,
                updated_at INTEGER NOT NULL
            );

            CREATE TABLE IF NOT EXISTS dataset_assets (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                dataset_id INTEGER NOT NULL,
                file_path TEXT NOT NULL,
                original_name TEXT NOT NULL,
                source_type TEXT NOT NULL DEFAULT 'mixed',
                user_label TEXT NOT NULL DEFAULT '',
                notes TEXT NOT NULL DEFAULT '',
                analysis_status TEXT NOT NULL DEFAULT 'pending',
                predicted_label TEXT,
                predicted_confidence REAL,
                panel_count INTEGER NOT NULL DEFAULT 0,
                created_at INTEGER NOT NULL,
                FOREIGN KEY (dataset_id) REFERENCES datasets (id) ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS dataset_runs (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                dataset_id INTEGER NOT NULL,
                status TEXT NOT NULL,
                asset_count INTEGER NOT NULL,
                defect_count INTEGER NOT NULL,
                healthy_count INTEGER NOT NULL,
                summary TEXT NOT NULL DEFAULT '',
                recommendations TEXT NOT NULL DEFAULT '',
                created_at INTEGER NOT NULL,
                FOREIGN KEY (dataset_id) REFERENCES datasets (id) ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS asset_detections (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                asset_id INTEGER NOT NULL,
                detector_class TEXT NOT NULL,
                detector_confidence REAL NOT NULL,
                x REAL NOT NULL,
                y REAL NOT NULL,
                width REAL NOT NULL,
                height REAL NOT NULL,
                fault_label TEXT,
                fault_confidence REAL,
                FOREIGN KEY (asset_id) REFERENCES dataset_assets (id) ON DELETE CASCADE
            );
            """;
        cmd.ExecuteNonQuery();
    }

    public PortfolioStats GetPortfolioStats()
    {
        using var connection = OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT
                (SELECT COUNT(*) FROM datasets) AS projects,
                COALESCE((SELECT SUM(asset_count) FROM datasets), 0) AS assets,
                COALESCE((SELECT SUM(labeled_count) FROM datasets), 0) AS labeled,
                COALESCE((SELECT SUM(analyzed_count) FROM datasets), 0) AS analyzed,
                (SELECT COUNT(*) FROM dataset_assets
                 WHERE predicted_label IS NOT NULL
                   AND predicted_label NOT IN ('Clean', 'Non-Defective')) AS faults
            """;
        using var reader = cmd.ExecuteReader();
        reader.Read();
        return new PortfolioStats
        {
            ProjectCount = reader.GetInt32(0),
            AssetCount = reader.GetInt32(1),
            LabeledCount = reader.GetInt32(2),
            AnalyzedCount = reader.GetInt32(3),
            FaultCount = reader.GetInt32(4),
        };
    }

    public IReadOnlyList<Dataset> GetDatasets()
    {
        using var connection = OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT * FROM datasets ORDER BY updated_at DESC";
        using var reader = cmd.ExecuteReader();
        var list = new List<Dataset>();
        while (reader.Read())
        {
            list.Add(ReadDataset(reader));
        }

        return list;
    }

    public Dataset? GetDataset(long id)
    {
        using var connection = OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT * FROM datasets WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? ReadDataset(reader) : null;
    }

    public long CreateDataset(string name, string description, string sourceType, IReadOnlyList<string>? labels = null)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        labels ??= DatasetDefaults.Labels;
        using var connection = OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO datasets (name, description, source_type, labels, created_at, updated_at)
            VALUES ($name, $description, $sourceType, $labels, $created, $updated);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$name", name.Trim());
        cmd.Parameters.AddWithValue("$description", description.Trim());
        cmd.Parameters.AddWithValue("$sourceType", sourceType);
        cmd.Parameters.AddWithValue("$labels", JsonSerializer.Serialize(labels, JsonOptions));
        cmd.Parameters.AddWithValue("$created", now);
        cmd.Parameters.AddWithValue("$updated", now);
        return (long)(cmd.ExecuteScalar() ?? 0L);
    }

    public void UpdateDataset(long id, string name, string description, string sourceType, IReadOnlyList<string> labels)
    {
        using var connection = OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            UPDATE datasets
            SET name = $name, description = $description, source_type = $sourceType,
                labels = $labels, updated_at = $updated
            WHERE id = $id
            """;
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$name", name.Trim());
        cmd.Parameters.AddWithValue("$description", description.Trim());
        cmd.Parameters.AddWithValue("$sourceType", sourceType);
        cmd.Parameters.AddWithValue("$labels", JsonSerializer.Serialize(labels, JsonOptions));
        cmd.Parameters.AddWithValue("$updated", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        cmd.ExecuteNonQuery();
    }

    public void DeleteDataset(long id)
    {
        var assets = GetDatasetAssets(id);
        using var connection = OpenConnection();
        using var tx = connection.BeginTransaction();
        using (var cmd = connection.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM datasets WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }

        tx.Commit();
        foreach (var asset in assets)
        {
            TryDeleteFile(asset.FilePath);
        }
    }

    public IReadOnlyList<DatasetAsset> GetDatasetAssets(long datasetId)
    {
        using var connection = OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT * FROM dataset_assets WHERE dataset_id = $id ORDER BY created_at DESC";
        cmd.Parameters.AddWithValue("$id", datasetId);
        using var reader = cmd.ExecuteReader();
        var list = new List<DatasetAsset>();
        while (reader.Read())
        {
            list.Add(ReadAsset(reader));
        }

        return list;
    }

    public DatasetAsset? GetAsset(long assetId)
    {
        using var connection = OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT * FROM dataset_assets WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", assetId);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? ReadAsset(reader) : null;
    }

    public long InsertAsset(long datasetId, string filePath, string originalName, string sourceType)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        using var connection = OpenConnection();
        using var tx = connection.BeginTransaction();

        long assetId;
        using (var cmd = connection.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO dataset_assets
                    (dataset_id, file_path, original_name, source_type, created_at)
                VALUES ($datasetId, $filePath, $originalName, $sourceType, $created);
                SELECT last_insert_rowid();
                """;
            cmd.Parameters.AddWithValue("$datasetId", datasetId);
            cmd.Parameters.AddWithValue("$filePath", filePath);
            cmd.Parameters.AddWithValue("$originalName", originalName);
            cmd.Parameters.AddWithValue("$sourceType", sourceType);
            cmd.Parameters.AddWithValue("$created", now);
            assetId = (long)(cmd.ExecuteScalar() ?? 0L);
        }

        RefreshDatasetMetrics(connection, tx, datasetId);
        tx.Commit();
        return assetId;
    }

    public void UpdateAssetLabel(long assetId, string userLabel, string notes)
    {
        var asset = GetAsset(assetId) ?? throw new InvalidOperationException("Asset not found.");
        using var connection = OpenConnection();
        using var tx = connection.BeginTransaction();
        using (var cmd = connection.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                UPDATE dataset_assets
                SET user_label = $label, notes = $notes
                WHERE id = $id
                """;
            cmd.Parameters.AddWithValue("$id", assetId);
            cmd.Parameters.AddWithValue("$label", userLabel.Trim());
            cmd.Parameters.AddWithValue("$notes", notes.Trim());
            cmd.ExecuteNonQuery();
        }

        RefreshDatasetMetrics(connection, tx, asset.DatasetId);
        tx.Commit();
    }

    public void SaveInspectionResult(long assetId, AssetInspectionResult result)
    {
        var asset = GetAsset(assetId) ?? throw new InvalidOperationException("Asset not found.");
        using var connection = OpenConnection();
        using var tx = connection.BeginTransaction();

        using (var deleteCmd = connection.CreateCommand())
        {
            deleteCmd.Transaction = tx;
            deleteCmd.CommandText = "DELETE FROM asset_detections WHERE asset_id = $assetId";
            deleteCmd.Parameters.AddWithValue("$assetId", assetId);
            deleteCmd.ExecuteNonQuery();
        }

        foreach (var panel in result.Panels)
        {
            using var insertCmd = connection.CreateCommand();
            insertCmd.Transaction = tx;
            insertCmd.CommandText = """
                INSERT INTO asset_detections
                    (asset_id, detector_class, detector_confidence, x, y, width, height, fault_label, fault_confidence)
                VALUES ($assetId, $detClass, $detConf, $x, $y, $w, $h, $fault, $faultConf)
                """;
            insertCmd.Parameters.AddWithValue("$assetId", assetId);
            insertCmd.Parameters.AddWithValue("$detClass", panel.DetectorClass);
            insertCmd.Parameters.AddWithValue("$detConf", panel.DetectorConfidence);
            insertCmd.Parameters.AddWithValue("$x", panel.X);
            insertCmd.Parameters.AddWithValue("$y", panel.Y);
            insertCmd.Parameters.AddWithValue("$w", panel.Width);
            insertCmd.Parameters.AddWithValue("$h", panel.Height);
            insertCmd.Parameters.AddWithValue("$fault", (object?)panel.FaultLabel ?? DBNull.Value);
            insertCmd.Parameters.AddWithValue("$faultConf", (object?)panel.FaultConfidence ?? DBNull.Value);
            insertCmd.ExecuteNonQuery();
        }

        using (var updateCmd = connection.CreateCommand())
        {
            updateCmd.Transaction = tx;
            updateCmd.CommandText = """
                UPDATE dataset_assets
                SET analysis_status = 'complete',
                    predicted_label = $label,
                    predicted_confidence = $confidence,
                    panel_count = $panelCount
                WHERE id = $id
                """;
            updateCmd.Parameters.AddWithValue("$id", assetId);
            updateCmd.Parameters.AddWithValue("$label", result.PredictedLabel);
            updateCmd.Parameters.AddWithValue("$confidence", result.PredictedConfidence);
            updateCmd.Parameters.AddWithValue("$panelCount", result.Panels.Count);
            updateCmd.ExecuteNonQuery();
        }

        RefreshDatasetMetrics(connection, tx, asset.DatasetId);
        tx.Commit();
    }

    public IReadOnlyList<PanelDetection> GetAssetDetections(long assetId)
    {
        using var connection = OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT * FROM asset_detections WHERE asset_id = $id ORDER BY id";
        cmd.Parameters.AddWithValue("$id", assetId);
        using var reader = cmd.ExecuteReader();
        var list = new List<PanelDetection>();
        while (reader.Read())
        {
            list.Add(new PanelDetection
            {
                Id = reader.GetInt64(reader.GetOrdinal("id")),
                AssetId = reader.GetInt64(reader.GetOrdinal("asset_id")),
                DetectorClass = reader.GetString(reader.GetOrdinal("detector_class")),
                DetectorConfidence = (float)reader.GetDouble(reader.GetOrdinal("detector_confidence")),
                X = (float)reader.GetDouble(reader.GetOrdinal("x")),
                Y = (float)reader.GetDouble(reader.GetOrdinal("y")),
                Width = (float)reader.GetDouble(reader.GetOrdinal("width")),
                Height = (float)reader.GetDouble(reader.GetOrdinal("height")),
                FaultLabel = reader.IsDBNull(reader.GetOrdinal("fault_label"))
                    ? null
                    : reader.GetString(reader.GetOrdinal("fault_label")),
                FaultConfidence = reader.IsDBNull(reader.GetOrdinal("fault_confidence"))
                    ? null
                    : (float?)reader.GetDouble(reader.GetOrdinal("fault_confidence")),
            });
        }

        return list;
    }

    public void DeleteAsset(long assetId)
    {
        var asset = GetAsset(assetId);
        if (asset == null)
        {
            return;
        }
        using var connection = OpenConnection();
        using var tx = connection.BeginTransaction();
        using (var cmd = connection.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM dataset_assets WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", assetId);
            cmd.ExecuteNonQuery();
        }

        RefreshDatasetMetrics(connection, tx, asset.DatasetId);
        tx.Commit();
        TryDeleteFile(asset.FilePath);
    }

    public long InsertRun(DatasetRun run)
    {
        using var connection = OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO dataset_runs
                (dataset_id, status, asset_count, defect_count, healthy_count, summary, recommendations, created_at)
            VALUES ($datasetId, $status, $assetCount, $defectCount, $healthyCount, $summary, $recommendations, $created);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$datasetId", run.DatasetId);
        cmd.Parameters.AddWithValue("$status", run.Status);
        cmd.Parameters.AddWithValue("$assetCount", run.AssetCount);
        cmd.Parameters.AddWithValue("$defectCount", run.DefectCount);
        cmd.Parameters.AddWithValue("$healthyCount", run.HealthyCount);
        cmd.Parameters.AddWithValue("$summary", run.Summary);
        cmd.Parameters.AddWithValue("$recommendations", run.Recommendations);
        cmd.Parameters.AddWithValue("$created", run.CreatedAt.ToUnixTimeMilliseconds());
        return (long)(cmd.ExecuteScalar() ?? 0L);
    }

    public IReadOnlyList<DatasetRun> GetRuns(long datasetId)
    {
        using var connection = OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT * FROM dataset_runs WHERE dataset_id = $id ORDER BY created_at DESC";
        cmd.Parameters.AddWithValue("$id", datasetId);
        using var reader = cmd.ExecuteReader();
        var list = new List<DatasetRun>();
        while (reader.Read())
        {
            list.Add(ReadRun(reader));
        }

        return list;
    }

    public void ClearAllData()
    {
        var assets = GetAllAssets();
        using var connection = OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            DELETE FROM asset_detections;
            DELETE FROM dataset_runs;
            DELETE FROM dataset_assets;
            DELETE FROM datasets;
            """;
        cmd.ExecuteNonQuery();
        foreach (var asset in assets)
        {
            TryDeleteFile(asset.FilePath);
        }
    }

    private IReadOnlyList<DatasetAsset> GetAllAssets()
    {
        using var connection = OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT * FROM dataset_assets";
        using var reader = cmd.ExecuteReader();
        var list = new List<DatasetAsset>();
        while (reader.Read())
        {
            list.Add(ReadAsset(reader));
        }

        return list;
    }

    private static void RefreshDatasetMetrics(SqliteConnection connection, SqliteTransaction tx, long datasetId)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            UPDATE datasets SET
                asset_count = (SELECT COUNT(*) FROM dataset_assets WHERE dataset_id = $id),
                labeled_count = (SELECT COUNT(*) FROM dataset_assets WHERE dataset_id = $id AND TRIM(user_label) <> ''),
                analyzed_count = (SELECT COUNT(*) FROM dataset_assets WHERE dataset_id = $id AND analysis_status = 'complete'),
                updated_at = $updated
            WHERE id = $id
            """;
        cmd.Parameters.AddWithValue("$id", datasetId);
        cmd.Parameters.AddWithValue("$updated", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        cmd.ExecuteNonQuery();
    }

    private static SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection($"Data Source={AppPaths.DatabasePath}");
        connection.Open();
        return connection;
    }

    private static Dataset ReadDataset(SqliteDataReader reader) =>
        new()
        {
            Id = reader.GetInt64(reader.GetOrdinal("id")),
            Name = reader.GetString(reader.GetOrdinal("name")),
            Description = reader.GetString(reader.GetOrdinal("description")),
            SourceType = reader.GetString(reader.GetOrdinal("source_type")),
            Labels = JsonSerializer.Deserialize<List<string>>(reader.GetString(reader.GetOrdinal("labels"))) ??
                     DatasetDefaults.Labels.ToList(),
            AssetCount = reader.GetInt32(reader.GetOrdinal("asset_count")),
            LabeledCount = reader.GetInt32(reader.GetOrdinal("labeled_count")),
            AnalyzedCount = reader.GetInt32(reader.GetOrdinal("analyzed_count")),
            CreatedAt = DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(reader.GetOrdinal("created_at"))),
            UpdatedAt = DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(reader.GetOrdinal("updated_at"))),
        };

    private static DatasetAsset ReadAsset(SqliteDataReader reader) =>
        new()
        {
            Id = reader.GetInt64(reader.GetOrdinal("id")),
            DatasetId = reader.GetInt64(reader.GetOrdinal("dataset_id")),
            FilePath = reader.GetString(reader.GetOrdinal("file_path")),
            OriginalName = reader.GetString(reader.GetOrdinal("original_name")),
            SourceType = reader.GetString(reader.GetOrdinal("source_type")),
            UserLabel = reader.GetString(reader.GetOrdinal("user_label")),
            Notes = reader.GetString(reader.GetOrdinal("notes")),
            AnalysisStatus = reader.GetString(reader.GetOrdinal("analysis_status")),
            PredictedLabel = reader.IsDBNull(reader.GetOrdinal("predicted_label"))
                ? null
                : reader.GetString(reader.GetOrdinal("predicted_label")),
            PredictedConfidence = reader.IsDBNull(reader.GetOrdinal("predicted_confidence"))
                ? null
                : reader.GetDouble(reader.GetOrdinal("predicted_confidence")),
            PanelCount = reader.GetInt32(reader.GetOrdinal("panel_count")),
            CreatedAt = DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(reader.GetOrdinal("created_at"))),
        };

    private static DatasetRun ReadRun(SqliteDataReader reader) =>
        new()
        {
            Id = reader.GetInt64(reader.GetOrdinal("id")),
            DatasetId = reader.GetInt64(reader.GetOrdinal("dataset_id")),
            Status = reader.GetString(reader.GetOrdinal("status")),
            AssetCount = reader.GetInt32(reader.GetOrdinal("asset_count")),
            DefectCount = reader.GetInt32(reader.GetOrdinal("defect_count")),
            HealthyCount = reader.GetInt32(reader.GetOrdinal("healthy_count")),
            Summary = reader.GetString(reader.GetOrdinal("summary")),
            Recommendations = reader.GetString(reader.GetOrdinal("recommendations")),
            CreatedAt = DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(reader.GetOrdinal("created_at"))),
        };

    private static void TryDeleteFile(string relativePath)
    {
        try
        {
            var path = AppPaths.ResolveAssetPath(relativePath);
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // ignored
        }
    }
}
