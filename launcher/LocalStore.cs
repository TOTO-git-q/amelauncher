using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace AmeLauncher
{
    // Only files below the application-owned cache and personal directories.
    // Each writer stages next to its target; readers see either complete file.
    internal static class LocalStore
    {
        internal static string DirectoryFor(string name)
        {
            if (name!="personal" && name!="cache" && name!="logs") throw new ArgumentException(nameof(name));
            string root=Path.Combine(LauncherPaths.DistRoot,name);
            Directory.CreateDirectory(root);
            if (!MusicLibrary.Plain(root)) throw new IOException("保留已有的链接目录 "+name);
            return root;
        }

        internal static void Write(string path,Action<FileStream> write,bool backup=false)
        {
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                using (var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    write(output);
                    output.Flush(true);
                }
                if (File.Exists(path))
                {
                    string prior=backup ? path+".previous" : null;
                    if (!MusicLibrary.Plain(path) || (prior!=null && File.Exists(prior) && !MusicLibrary.Plain(prior)))
                        throw new IOException("保留链接文件 "+Path.GetFileName(path));
                    File.Replace(temp,path,prior);
                }
                else File.Move(temp,path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        internal static void Text(string path,string value,bool backup=false)
        {
            byte[] bytes=Encoding.UTF8.GetBytes(value);
            Write(path,output=>output.Write(bytes,0,bytes.Length),backup);
        }

        internal static string ReadText(string path,int max)
        {
            if (!MusicLibrary.Plain(path)) throw new IOException("不读取链接文件");
            using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
            if (input.Length>max) throw new InvalidDataException("文件超过大小限制");
            using var reader=new StreamReader(input,new UTF8Encoding(false,true));
            return reader.ReadToEnd();
        }

        internal static string Hash(string text)
        {
            using var digest=SHA256.Create();
            return Hex(digest.ComputeHash(Encoding.UTF8.GetBytes(text)));
        }

        internal static string Digest(string file)
        {
            using var digest=SHA256.Create();
            using var input=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.SequentialScan);
            return Hex(digest.ComputeHash(input));
        }

        internal static string Hex(byte[] data) => BitConverter.ToString(data).Replace("-","");
        internal static bool Recoverable(Exception ex) => ex is IOException || ex is UnauthorizedAccessException ||
            ex is ArgumentException || ex is FormatException || ex is OverflowException || ex is InvalidDataException ||
            ex is System.Xml.XmlException || ex is System.Security.SecurityException;
    }
}
