namespace SunScout.Desktop.Services;

public sealed class ImageStorageService
{
    public string SaveAssetImage(string sourcePath, string? preferredName = null)
    {
        AppPaths.EnsureDataDirectories();
        var extension = Path.GetExtension(preferredName ?? sourcePath);
        if (string.IsNullOrWhiteSpace(extension))
        {
            extension = ".jpg";
        }

        var fileName = $"asset_{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}_{Guid.NewGuid():N}{extension}";
        var absolutePath = Path.Combine(AppPaths.ImagesDirectory, fileName);
        File.Copy(sourcePath, absolutePath, overwrite: true);
        return Path.Combine("images", fileName).Replace('\\', '/');
    }

    public string SaveAssetImage(ReadOnlySpan<byte> bytes, string extension = ".jpg")
    {
        AppPaths.EnsureDataDirectories();
        if (!extension.StartsWith('.'))
        {
            extension = "." + extension;
        }

        var fileName = $"asset_{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}_{Guid.NewGuid():N}{extension}";
        var absolutePath = Path.Combine(AppPaths.ImagesDirectory, fileName);
        File.WriteAllBytes(absolutePath, bytes);
        return Path.Combine("images", fileName).Replace('\\', '/');
    }

    public string GetAbsolutePath(string storedPath) => AppPaths.ResolveAssetPath(storedPath);
}
