using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using NAudio.Wave;
using Ame.Packages;
using SinMod.ChartImport;
using System.Threading;

namespace AmeLauncher
{
    // Convert projects only inside
    // the private work directory. The artist's source is never renamed or saved.
    internal static class ProjectMedia
    {
        internal static string ChooseAudio(string[] files)
        {
            string[] candidates=files.Where(f=>f.EndsWith(".mp3",StringComparison.OrdinalIgnoreCase) ||
                f.EndsWith(".wav",StringComparison.OrdinalIgnoreCase)).ToArray();
            foreach (string name in new[]{"track","song","music","audio"})
                foreach (string format in new[]{".mp3",".wav"})
                {
                    string match=candidates.FirstOrDefault(f=>string.Equals(Path.GetFileName(f),name+format,StringComparison.OrdinalIgnoreCase));
                    if (match!=null) return match;
                }
            if (candidates.Length==0) throw new InvalidDataException("请将 MP3 或 WAV 音频放在谱面旁边");
            if (candidates.Length>1) throw new InvalidDataException("有多个音频文件，请将歌曲命名为 track.mp3 或 track.wav");
            return candidates[0];
        }

        // ImportScanner and ImportEngine require the same fixed logical
        // entry name. They only validate its presence and hash the bytes.
        // The typed encoder below owns format selection and consumes its
        // private staging copy. WAV never passes through an MP3 codec.
        internal static bool Stage(string[] files,string dir)
        {
            var source=ChooseAudio(files);
            bool wave=source.EndsWith(".wav",StringComparison.OrdinalIgnoreCase);
            if (wave)
            {
                using var reader=new WaveFileReader(source);
                if (reader.WaveFormat.Channels<1 || reader.WaveFormat.Channels>2 || reader.TotalTime.TotalSeconds<=0 ||
                    reader.TotalTime.TotalMinutes>60)
                    throw new InvalidDataException("请选择 1 或 2 声道的 WAV");
            }
            string logical=Path.Combine(dir,"track.mp3");
            if (!source.Equals(logical,StringComparison.OrdinalIgnoreCase)) File.Move(source,logical);
            return wave;
        }

        internal static ImportResult Compile(string root,string project,bool wave)
        {
            var song=ImportScanner.InspectProject(project);
            if (!string.IsNullOrEmpty(song.Error)) throw new InvalidDataException(song.Error);
            string pack=Path.Combine(root,MusicLibrary.OwnCode);
            Directory.CreateDirectory(pack);
            if (!File.Exists(Path.Combine(pack,"DataConfig.xml")))
                File.Copy(Path.Combine(root,"A000","DataConfig.xml"),Path.Combine(pack,"DataConfig.xml"));
            var sources=new[]{Path.Combine(root,"A000"),pack};
            var template=ImportAudio.FindIntroTemplate(sources);
            if (template==null) throw new InvalidDataException("未找到游戏音频模板");
            var versions=ImportScanner.PackChoices(pack,sources,"musicVersion","MusicVersion.xml");
            var genres=ImportScanner.PackChoices(pack,sources,"musicGenre","MusicGenre.xml");
            if (versions.Count==0 || genres.Count==0) throw new InvalidDataException("游戏曲库缺少版本或分类");
            var options=new ImportOptions{
                Version=versions[0],Genre=genres.FirstOrDefault(x=>x.Id==150)??genres[0],
                DifficultySlots=ImportEngine.DefaultSlots(song),
                LevelOverrides=song.Data.Levels.ToDictionary(x=>x,x=>song.Data.LevelText(x))
            };
            var media=new ImportMedia{
                EncodeJacket=EncodeJacket,
                EncodeAudio=(path,seek,length,origin,adjusted)=>{
                    string input=wave?Path.ChangeExtension(path,".wav"):path;
                    if (wave) File.Move(path,input);
                    ImportAudio.CreateEncoded(input,seek,length,template,ImportAudio.GainPolicy.NormalizedChart,origin,adjusted);
                }
            };
            return ImportEngine.Convert(pack,song,options,sources,media,_=>{},CancellationToken.None,root);
        }

        // GDI+ re-opens path arguments using the legacy Windows limit.
        // Streams let the same managed file access cover short and long
        // private work directories. Keep the two native jacket sizes.
        private static void EncodeJacket(string input,string output)
        {
            int size=Path.GetFileNameWithoutExtension(output).EndsWith("_s",StringComparison.OrdinalIgnoreCase)
                ? ImportJacket.SmallSize : ImportJacket.LargeSize;
            using var source=File.OpenRead(input);
            using var image=Image.FromStream(source);
            if ((long)image.Width*image.Height>64L*1024*1024)
                throw new InvalidDataException("封面尺寸过大，请缩小到 6400 万像素以内");
            using var bitmap=new Bitmap(size,size);
            using (var graphics=Graphics.FromImage(bitmap))
            {
                graphics.Clear(Color.Black);
                graphics.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                double ratio=(double)size/Math.Max(image.Width,image.Height);
                int width=Math.Max(1,(int)Math.Round(image.Width*ratio));
                int height=Math.Max(1,(int)Math.Round(image.Height*ratio));
                graphics.DrawImage(image,new Rectangle((size-width)/2,(size-height)/2,width,height));
            }
            using var dest=new FileStream(output,FileMode.CreateNew,FileAccess.Write);
            bitmap.Save(dest,ImageFormat.Png);
        }

        // Reimporting the same recording and charts can supply real artwork
        // later. Never replace a hand-edited image, an alternate format or an
        // asset bundle. A placeholder is recognized by exact encoded bytes.
        internal static bool SupplyCover(int cue,string picture,string project,string scratch)
        {
            var files=MusicLibrary.Art(cue).Select(x=>PackagePaths.Under(MusicLibrary.Pack,x)).ToArray();
            bool Png(string path) => path.EndsWith(".png",StringComparison.OrdinalIgnoreCase);
            if (files.Any(x=>!Png(x) && File.Exists(x))) return false;
            var pair=files.Where(Png).ToArray();
            if (project==null && pair.All(File.Exists)) return false;
            string area=Path.Combine(scratch,Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(area);
            string placeholder=null;
            var changes=new System.Collections.Generic.List<(string source,string target,string before)>();
            foreach (var target in pair)
            {
                string name=Path.GetFileName(target);
                string source=Path.Combine(area,name);
                EncodeJacket(picture,source);
                string prior=null;
                if (File.Exists(target))
                {
                    prior=LocalStore.Digest(target);
                    if (prior==LocalStore.Digest(source)) continue;
                    if (project==null) return false;
                    if (placeholder==null)
                    {
                        placeholder=Path.Combine(area,"bg.png");
                        Cover(project,placeholder);
                    }
                    string generated=Path.Combine(area,"expected_"+name);
                    EncodeJacket(placeholder,generated);
                    if (prior!=LocalStore.Digest(generated)) return false;
                }
                changes.Add((source,target,prior));
            }
            // All sizes validated first. Atomic per file, safe to retry if an
            // interruption leaves one new size and one old placeholder.
            foreach (var change in changes)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(change.target));
                if (change.before==null) File.Move(change.source,change.target);
                else
                {
                    if (LocalStore.Digest(change.target)!=change.before)
                        throw new IOException("封面已被修改，请核对后再导入");
                    File.Replace(change.source,change.target,null);
                }
            }
            return changes.Count>0;
        }

        internal static void Cover(string dir,string output=null)
        {
            // A legible label for unfinished songs. No external images or
            // copyrighted resources are used to create a placeholder.
            string file=Path.Combine(dir,"maidata.txt");
            string title=File.ReadLines(file).FirstOrDefault(line=>line.StartsWith("&title=",StringComparison.OrdinalIgnoreCase));
            title=title?.Substring(7).Trim();
            if(string.IsNullOrWhiteSpace(title))title="Untitled";
            if (title.Length>80) title=title.Substring(0,80);
            string hex=LocalStore.Hash(title);
            using var image=new Bitmap(640,640,PixelFormat.Format24bppRgb);
            using var g=Graphics.FromImage(image);
            g.Clear(Color.FromArgb(27,34,53));
            using var accent=new SolidBrush(Color.FromArgb(115+Convert.ToInt32(hex.Substring(0,2),16)%96,
                168+Convert.ToInt32(hex.Substring(2,2),16)%74,232));
            using var tag=new Font("Segoe UI",20,FontStyle.Bold,GraphicsUnit.Pixel);
            using var text=new Font("Microsoft YaHei",title.Length<26 ? 58:38,FontStyle.Bold,GraphicsUnit.Pixel);
            using var format=new StringFormat{LineAlignment=StringAlignment.Center,Trimming=StringTrimming.EllipsisCharacter};
            g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.FillRectangle(accent,46,54,28,6);
            g.DrawString("AME     /     STUDIO",tag,accent,84,42);
            g.DrawString(title,text,Brushes.White,new RectangleF(42,98,556,406),format);
            g.DrawString(hex.Substring(0,8),tag,accent,45,564);
            for(int i=0;i<16;i++)
            {
                int h=6+Convert.ToInt32(hex.Substring(8+i,1),16)*3;
                g.FillRectangle(accent,347+i*15,580-h,8,h);
            }
            using var destination=new FileStream(output??Path.Combine(dir,"bg.png"),FileMode.CreateNew,FileAccess.Write);
            image.Save(destination,ImageFormat.Png);
        }
    }
}
