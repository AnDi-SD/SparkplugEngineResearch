using System.IO;
using Microsoft.Win32;

namespace WinxSaveEditor;

internal static class SaveFiles
{
    public static string? GameSaveFolder()
    {
        using RegistryKey machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
        using RegistryKey? game = machine.OpenSubKey(@"Software\Konami\Winx Club");
        return game?.GetValue("MediaPath") is string media && Path.IsPathFullyQualified(media)
            ? Path.Combine(media, "Saved") : null;
    }

    public static string ResolveFolder(string path)
    {
        string directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (Directory.Exists(Path.Combine(directory, "Media", "Saved")))
            return Path.Combine(directory, "Media", "Saved");
        if (Directory.Exists(Path.Combine(directory, "Saved")))
            return Path.Combine(directory, "Saved");
        return directory;
    }

    public static string[] ListSaves(string directory) => Directory.EnumerateFiles(directory)
        .Where(path => Path.GetExtension(path).Equals(".wxs", StringComparison.OrdinalIgnoreCase)
            && !Path.GetFileNameWithoutExtension(path).StartsWith("Settings", StringComparison.OrdinalIgnoreCase))
        .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
        .ToArray();

    public static string? FindFreeSlot(string directory)
    {
        for (int i = 0; i < 10; i++)
        {
            string name = $"Saved{i:D2}.wxs";
            if (!Path.Exists(Path.Combine(directory, name)))
                return name;
        }
        return null;
    }

    public static void WriteCopy(string path, byte[] bytes) => Write(path, bytes, null);

    public static void Replace(string path, byte[] bytes, byte[] original) => Write(path, bytes, original);

    private static void Write(string path, byte[] bytes, byte[]? original)
    {
        string destination = Path.GetFullPath(path);
        string temporary = Path.Combine(Path.GetDirectoryName(destination)!, $".wxs-{Guid.NewGuid():N}.tmp");
        bool ownsTemporary = false;
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                ownsTemporary = true;
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            if (!File.ReadAllBytes(temporary).AsSpan().SequenceEqual(bytes))
                throw new IOException("Повторное чтение копии дало другие байты.");

            if (original is null)
            {
                File.Move(temporary, destination, overwrite: false);
            }
            else
            {
                using var opened = new FileStream(destination, FileMode.Open, FileAccess.Read,
                    FileShare.Read | FileShare.Delete);
                var current = new byte[original.Length];
                if (opened.Length != original.Length)
                    throw new IOException("Файл изменился после открытия. Откройте его заново или сохраните правки в новый файл.");
                opened.ReadExactly(current);
                if (!current.AsSpan().SequenceEqual(original))
                    throw new IOException("Файл изменился после открытия. Откройте его заново или сохраните правки в новый файл.");
                File.Replace(temporary, destination, destinationBackupFileName: null);
            }
            ownsTemporary = false;
        }
        finally
        {
            if (ownsTemporary)
                File.Delete(temporary);
        }
    }
}
