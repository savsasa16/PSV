using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace PsvPrint.Setup;
public static class InstallerFiles
{
    public static void Install(Stream payload, string destination)
    {
        var root = Path.GetFullPath(destination).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        using var archive = new ZipArchive(payload, ZipArchiveMode.Read, leaveOpen: true);
        var files = new List<(ZipArchiveEntry Entry, string Path)>();
        foreach (var entry in archive.Entries)
        {
            var path = Path.GetFullPath(Path.Combine(root, entry.FullName));
            if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Installer payload contains a path outside the installation folder.");
            if (entry.Name.Length > 0)
                files.Add((entry, path));
        }

        try
        {
            Directory.CreateDirectory(root);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw Denied(root, ex);
        }

        var probe = Path.Combine(root, ".psv-write-check-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var stream = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw Denied(root, ex);
        }
        finally
        {
            if (File.Exists(probe))
                File.Delete(probe);
        }

        // Check existing files without truncating them before replacing any payload.
        foreach (var file in files)
        {
            if (!File.Exists(file.Path))
                continue;
            try
            {
                using var stream = new FileStream(file.Path, FileMode.Open, FileAccess.Write, FileShare.Read);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw Denied(file.Path, ex);
            }
            catch (IOException ex)
            {
                throw new IOException(PsvPrint.Desktop.UiLanguage.Get("T165") + file.Path + PsvPrint.Desktop.UiLanguage.Get("T003"), ex);
            }
        }

        foreach (var file in files)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file.Path)!);
                file.Entry.ExtractToFile(file.Path, overwrite: true);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw Denied(file.Path, ex);
            }
        }
    }

    private static UnauthorizedAccessException Denied(string path, Exception inner) => new(PsvPrint.Desktop.UiLanguage.Get("T017") + path + PsvPrint.Desktop.UiLanguage.Get("T004"), inner);
}
