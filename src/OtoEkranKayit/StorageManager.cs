namespace OtoEkranKayit;

internal static class StorageManager
{
    const long GB = 1024L * 1024L * 1024L;

    /// <summary>Yalnızca bu uygulamanın ürettiği (Kayit_*.mp4) dosyalara dokunur.</summary>
    public static void Cleanup(AppSettings s)
    {
        try
        {
            var dir = new DirectoryInfo(s.OutputFolder);
            if (!dir.Exists) return;

            var files = dir.GetFiles(Paths.FilePrefix + "*.mp4")
                .Where(f => !f.Name.EndsWith(Paths.RecExt, StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f.LastWriteTime)
                .ToList();

            if (s.DeleteAfterDays > 0)
            {
                var cutoff = DateTime.Now.AddDays(-s.DeleteAfterDays);
                foreach (var f in files.Where(f => f.LastWriteTime < cutoff).ToList())
                {
                    if (TryDelete(f)) files.Remove(f);
                }
            }

            if (s.MaxFolderGB > 0)
            {
                long cap = s.MaxFolderGB * GB;
                long total = files.Sum(f => f.Length);
                while (total > cap && files.Count > 0)
                {
                    var oldest = files[0];
                    files.RemoveAt(0);
                    long len = oldest.Length;
                    if (TryDelete(oldest)) total -= len;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn("Temizlik hatası: " + ex.Message);
        }
    }

    static bool TryDelete(FileInfo f)
    {
        try
        {
            f.Delete();
            Log.Info("Eski kayıt silindi: " + f.Name);
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn($"Silinemedi {f.Name}: {ex.Message}");
            return false;
        }
    }

    public static long GetFreeBytes(string folder)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(folder));
            if (string.IsNullOrEmpty(root)) return long.MaxValue;
            return new DriveInfo(root).AvailableFreeSpace;
        }
        catch
        {
            return long.MaxValue; // ağ yolu vb. — denetlenemiyorsa engelleme
        }
    }

    public static bool HasEnoughSpace(AppSettings s)
    {
        if (s.MinFreeGB <= 0) return true;
        return GetFreeBytes(s.OutputFolder) >= s.MinFreeGB * GB;
    }

    public static (int Count, long Bytes) GetStats(string folder)
    {
        try
        {
            var dir = new DirectoryInfo(folder);
            if (!dir.Exists) return (0, 0);
            var files = dir.GetFiles(Paths.FilePrefix + "*.mp4");
            return (files.Length, files.Sum(f => f.Length));
        }
        catch
        {
            return (0, 0);
        }
    }
}
