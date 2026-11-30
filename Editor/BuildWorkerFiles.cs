using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace Mwm.AndroidStoreBuilds
{
    internal static class BuildWorkerFiles
    {
        internal static void Sync(string source, string destination, CancellationToken cancellation,
            IReadOnlyCollection<string> preserve = null)
        {
            cancellation.ThrowIfCancellationRequested();
            CheckDirectory(source);
            Directory.CreateDirectory(destination);
            CheckDirectory(destination);

            var names = new HashSet<string>(StringComparer.Ordinal);
            if (preserve != null)
                names.UnionWith(preserve);

            foreach (string sourcePath in Directory.EnumerateFileSystemEntries(source))
            {
                cancellation.ThrowIfCancellationRequested();
                string name = Path.GetFileName(sourcePath);
                if (name == ".git" || !names.Add(name))
                    continue;

                string destinationPath = Path.Combine(destination, name);
                FileAttributes attributes = File.GetAttributes(sourcePath);
                if ((attributes & FileAttributes.Directory) != 0)
                {
                    if (File.Exists(destinationPath))
                        Remove(destination, destinationPath);
                    Sync(sourcePath, destinationPath, cancellation);
                }
                else
                {
                    if (Directory.Exists(destinationPath))
                        Remove(destination, destinationPath);
                    SyncFile(sourcePath, destinationPath);
                }
            }

            foreach (string path in Directory.EnumerateFileSystemEntries(destination))
            {
                cancellation.ThrowIfCancellationRequested();
                if (!names.Contains(Path.GetFileName(path)))
                    Remove(destination, path);
            }
        }

        internal static void CheckDirectory(string path)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException($"The background Unity project cannot use a linked directory: {path}");
        }

        private static void SyncFile(string source, string destination)
        {
            var input = new FileInfo(source);
            var output = new FileInfo(destination);
            if (output.Exists)
            {
                if ((output.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException($"Unexpected linked file in the background Unity project: {destination}");
                if (input.Length == output.Length && input.LastWriteTimeUtc == output.LastWriteTimeUtc)
                    return;
                output.IsReadOnly = false;
            }
            File.Copy(source, destination, overwrite: true);
            File.SetAttributes(destination, File.GetAttributes(destination) & ~FileAttributes.ReadOnly);
            File.SetLastWriteTimeUtc(destination, input.LastWriteTimeUtc);
        }

        private static void Remove(string parent, string path)
        {
            string target = Path.GetFullPath(path);
            if (Path.GetDirectoryName(target) != Path.GetFullPath(parent))
                throw new IOException($"Refusing to delete a path outside the background Unity project: {target}");

            FileAttributes attributes = File.GetAttributes(target);
            if ((attributes & FileAttributes.Directory) != 0)
            {
                CheckDirectory(target);
                foreach (string child in Directory.EnumerateFileSystemEntries(target))
                    Remove(target, child);
                Directory.Delete(target);
                return;
            }
            if ((attributes & FileAttributes.ReparsePoint) == 0)
                File.SetAttributes(target, attributes & ~FileAttributes.ReadOnly);
            File.Delete(target);
        }
    }
}
