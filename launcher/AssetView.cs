using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Ame.Packages;

namespace AmeLauncher
{
    // Only materialize the ancestors of changed files. Large untouched
    // directories keep the slot's usual junctions. File copies are independent
    // (no hard links) and a game never sees a half-built view.
    internal sealed class AssetView
    {
        private readonly HashSet<string> branches = new HashSet<string>(PackagePaths.Names);
        private readonly List<string> links = new List<string>();
        private readonly List<AssetChange> files = new List<AssetChange>();
        private readonly Dictionary<string,int> counts = new Dictionary<string,int>(PackagePaths.Names);
        private readonly string package;
        private readonly string key;

        private AssetView(string pkg, Dictionary<string,AssetChange> changes)
        {
            package = pkg;
            foreach (var item in changes.Keys)
                for (string dir = Path.GetDirectoryName(item); !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
                    branches.Add(dir);

            var signature = new StringBuilder("AME-View-1\n").AppendLine(Path.GetFullPath(pkg));
            int matched = 0;
            foreach (string branch in branches.OrderBy(s => s, PackagePaths.Names))
            {
                int count = 0;
                signature.AppendLine(branch);
                var source = PackagePaths.Under(pkg, branch);
                foreach (string entry in Directory.GetFileSystemEntries(source).OrderBy(s => s, PackagePaths.Names))
                {
                    string rel = Path.Combine(branch, Path.GetFileName(entry));
                    if (Directory.Exists(entry))
                    {
                        if (!branches.Contains(rel)) links.Add(rel);
                        signature.Append("d ").AppendLine(rel);
                        count++;
                        continue;
                    }
                    PackagePaths.Plain(entry);
                    AssetChange copy;
                    if (changes.TryGetValue(rel, out var replacement))
                    {
                        matched++;
                        signature.Append("r ").Append(rel).Append(' ').AppendLine(replacement.Hash ?? "-");
                        if (replacement.Source == null) continue;
                        copy = replacement;
                    }
                    else
                    {
                        var file = new FileInfo(entry);
                        signature.Append("f ").Append(rel).Append(' ').Append(file.Length).Append(' ')
                            .Append(file.LastWriteTimeUtc.Ticks).AppendLine();
                        copy = new AssetChange(rel, entry, null);
                    }
                    files.Add(copy);
                    count++;
                }
                counts.Add(branch, count);
            }
            if (matched != changes.Count) throw new IOException("生成视图时原盘内容已改变。");
            using var sha = SHA256.Create();
            key = SkinPack.Hex(sha.ComputeHash(Encoding.UTF8.GetBytes(signature.ToString())));
        }

        internal static string Prepare(string pkg, IEnumerable<AssetChange> desired)
        {
            var changes = desired.Where(c => !PackagePaths.Names.Equals(c.Source, Path.Combine(pkg, c.Target)))
                .ToDictionary(c => c.Target, PackagePaths.Names);
            if (changes.Count == 0) return null;
            return new AssetView(pkg, changes).Publish();
        }

        private bool Matches(string folder)
        {
            try
            {
                string marker = PackagePaths.Under(folder, "view.ready");
                if (!File.Exists(marker) || File.ReadAllText(marker) != key) return false;
                foreach (var pair in counts)
                    if (Directory.GetFileSystemEntries(PackagePaths.Under(folder, pair.Key)).Length != pair.Value) return false;
                foreach (string rel in links)
                {
                    string link = Path.Combine(folder, rel);
                    if (!Directory.Exists(link) || (File.GetAttributes(link) & FileAttributes.ReparsePoint) == 0 ||
                        !CartridgeSlot.LinksTo(link, Path.Combine(package, rel))) return false;
                }
                foreach (var file in files)
                {
                    string path = Path.Combine(folder, file.Target);
                    PackagePaths.Plain(path);
                    var info = new FileInfo(path);
                    if (!info.Exists) return false;
                    if (file.Hash != null)
                    {
                        if (SkinPack.Sha(path) != file.Hash) return false;
                    }
                    else
                    {
                        var source = new FileInfo(file.Source);
                        if (info.Length != source.Length || info.LastWriteTimeUtc != source.LastWriteTimeUtc) return false;
                    }
                }
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        private string Publish()
        {
            string root = PackagePaths.Under(LauncherPaths.DistRoot, ".ame-views");
            Directory.CreateDirectory(root);
            string prefix = key.Substring(0, 12);
            foreach (string prior in Directory.GetDirectories(root, prefix + "-*"))
                if (Matches(prior)) return Path.Combine(prior, "Sinmai_Data");

            string id = Guid.NewGuid().ToString("N").Substring(0, 12);
            string temp = Path.Combine(root, ".build-" + id);
            string final = Path.Combine(root, prefix + "-" + id);
            if (Directory.Exists(temp) || Directory.Exists(final)) throw new IOException("视图目录被占用。");
            Directory.CreateDirectory(temp);
            try
            {
                foreach (string rel in branches) Directory.CreateDirectory(Path.Combine(temp, rel));
                foreach (var file in files)
                {
                    string dest = Path.Combine(temp, file.Target);
                    File.Copy(file.Source, dest, false);
                    if (file.Hash != null && SkinPack.Sha(dest) != file.Hash)
                        throw new InvalidDataException("视图资源校验失败 " + file.Target);
                }
                // The existing slot creates a junction through a short-lived
                // Windows helper. Bound parallelism on first construction only.
                var limit = new ParallelOptions { MaxDegreeOfParallelism = Math.Min(4, Environment.ProcessorCount) };
                Parallel.ForEach(links, limit, rel =>
                    CartridgeSlot.Link(Path.Combine(temp, rel), Path.Combine(package, rel)));
                File.WriteAllText(Path.Combine(temp, "view.ready"), key);
                Directory.Move(temp, final);
                return Path.Combine(final, "Sinmai_Data");
            }
            finally
            {
                if (Directory.Exists(temp))
                {
                    // Remove only junctions created here. Plain-folder cleanup
                    // refuses to recurse through any other link.
                    foreach (string rel in links)
                    {
                        string link = Path.Combine(temp, rel);
                        if (Directory.Exists(link) && (File.GetAttributes(link) & FileAttributes.ReparsePoint) != 0)
                            Directory.Delete(link, false);
                    }
                    ModInstaller.RemoveStaging(temp);
                }
            }
        }
    }
}
