using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
#if !AME_DESKTOP
using AmeRuntime;
#endif

namespace Ame.Packages
{
    // A theme is data only. No script URLs, type names, transforms or global
    // selectors. The game adapter decides which objects are safe to decorate.
    internal enum ThemeRole
    {
        Category = 1, Selection = 2, Title = 3, Difficulty = 4,
        Backdrop = 5, Transition = 6
    }

    internal sealed class HueBand
    {
        [JsonKey("from")] public float From { get; set; }
        [JsonKey("until")] public float Until { get; set; }
        [JsonKey("to")] public float To { get; set; }
        [JsonKey("spread")] public float Spread { get; set; }
        [JsonKey("saturation")] public float Saturation { get; set; } = 1;
    }

    internal sealed class Decoration
    {
        [JsonKey("color")] public string Color { get; set; }
        [JsonKey("alpha")] public float Alpha { get; set; } = 1;
        [JsonKey("x")] public float X { get; set; }
        [JsonKey("y")] public float Y { get; set; }
        [JsonKey("scale")] public float Scale { get; set; } = 1;
        [JsonKey("width")] public float Width { get; set; } = 240;
        [JsonKey("height")] public float Height { get; set; } = 48;
        [JsonKey("image")] public string Image { get; set; }
        [JsonKey("label")] public string Label { get; set; }
        [JsonKey("font")] public string Font { get; set; }
        [JsonKey("fontSize")] public int FontSize { get; set; } = 24;
        [JsonKey("fadeMs")] public int FadeMs { get; set; }
        [JsonKey("rise")] public float Rise { get; set; }
        [JsonKey("cycleMs")] public int CycleMs { get; set; }
        internal int Rgb {get; private set;}=0xffffff;
        internal ThemeRole Role {get; private set;}

        internal void Check(string root,string name,ref long pixels)
        {
            if(!Enum.TryParse(name,true,out ThemeRole role) ||
                !string.Equals(name,role.ToString(),StringComparison.OrdinalIgnoreCase) || !Enum.IsDefined(typeof(ThemeRole),role))
                throw new InvalidDataException("未知的主题组件");
            Role=role;
            if (Color!=null)
            {
                if(Color.Length!=7 || Color[0]!='#' ||
                    !int.TryParse(Color.Substring(1),NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out int c))
                    throw new InvalidDataException("颜色需要使用 #RRGGBB");
                Rgb=c;
            }
            if (!(Alpha>=0 && Alpha<=1 && Math.Abs(X)<=2160 && Math.Abs(Y)<=3840 && Scale>=0.2f && Scale<=3 &&
                Width>=1 && Width<=2160 && Height>=1 && Height<=3840 && FontSize>=8 && FontSize<=128 &&
                FadeMs>=0 && FadeMs<=3000 && Math.Abs(Rise)<=120 &&
                (CycleMs==0 || (CycleMs>=600 && CycleMs<=60000))))
                throw new InvalidDataException("主题组件的尺寸、透明度或动效超出范围");
            if(Label==null && Image==null && Color==null)throw new InvalidDataException("主题组件为空");
            if ((Label!=null && (Label.Length==0 || Label.Length>96 || Image!=null)) ||
                (Font!=null && (Label==null || Font.Length==0 || Font.Length>80 || Font.IndexOfAny(new[]{'\\','/',':','\0'})>=0)))
                throw new InvalidDataException("请检查文字和系统字体名称");
            if (Image!=null) pixels+=ThemeSpec.ImagePixels(PackagePaths.Under(root,Image));
            if (pixels>8L*1024*1024)throw new InvalidDataException("单个主题总像素超过预算");
        }
    }

    internal sealed class ThemeSpec
    {
        [JsonKey("schema")] public int Schema { get; set; }
        [JsonKey("id")] public string Id { get; set; }
        [JsonKey("name")] public string Name { get; set; }
        [JsonKey("palette")] public List<HueBand> Palette { get; set; }
        [JsonKey("textures")] public string Textures { get; set; }
        [JsonKey("roles")] public Dictionary<string,Decoration> Roles { get; set; }
        internal readonly HashSet<string> Surfaces=new HashSet<string>(StringComparer.Ordinal);
        internal string Root;
        internal long Pixels;

        internal static bool StandaloneId(string id) => PackagePaths.IsId(id) &&
            !PackagePaths.Names.Equals(id,"off") && !PackagePaths.Names.Equals(id,"auto");

        internal static string Preference(string root)
        {
            string path=PackagePaths.Under(root,"personal/theme.txt");
            if (!File.Exists(path)) return "auto";
            if (new FileInfo(path).Length>128)throw new InvalidDataException("主题标识过长");
            string id=File.ReadAllText(path,new UTF8Encoding(false,true)).Trim();
            if (!PackagePaths.IsId(id))throw new InvalidDataException("无效主题标识");
            return id;
        }

        internal static ThemeSpec Installed(string root,string id)
        {
            if (!StandaloneId(id))throw new InvalidDataException("无效主题标识");
            var folder=PackagePaths.Under(root,"themes/"+id);
            var theme=Read(PackagePaths.Under(folder,"theme.json"),folder);
            if (!PackagePaths.Names.Equals(id,theme.Id)) throw new InvalidDataException("主题目录应与 ID 一致");
            return theme;
        }

        internal static ThemeSpec Read(string descriptor,string resources)
        {
            PackagePaths.Plain(descriptor);
            var spec=PackagePaths.Read<ThemeSpec>(descriptor);
            if(spec.Schema!=1 || !StandaloneId(spec.Id) || string.IsNullOrWhiteSpace(spec.Name) || spec.Name.Length>80)
                throw new InvalidDataException("主题版本、名称或标识无效");
            spec.Root=resources;
            var roles=spec.Roles ??= new Dictionary<string,Decoration>();
            var unique=new HashSet<ThemeRole>();
            foreach(var entry in roles)
            {
                if(entry.Value==null)throw new InvalidDataException("缺少主题组件");
                entry.Value.Check(resources,entry.Key,ref spec.Pixels);
                if(!unique.Add(entry.Value.Role))throw new InvalidDataException("重复的主题组件");
            }
            if (spec.Textures==null && spec.Palette!=null)throw new InvalidDataException("需要提供调色贴图清单");
            if (spec.Textures!=null)
            {
                if(spec.Palette==null || spec.Palette.Count==0 || spec.Palette.Count>16)
                    throw new InvalidDataException("调色范围无效");
                foreach(var band in spec.Palette)
                    if (band==null || !(band.From>=0 && band.From<band.Until && band.Until<=360 && band.To>=0 && band.To<=360 &&
                        Math.Abs(band.Spread)<=2 && band.Saturation>=0 && band.Saturation<=2))
                        throw new InvalidDataException("调色参数无效");
                string list=PackagePaths.Under(resources,spec.Textures);
                if(new FileInfo(list).Length>256*1024)throw new InvalidDataException("调色清单过大");
                foreach(var line in File.ReadLines(list,new UTF8Encoding(false,true)))
                {
                    string key=line.Trim();
                    if(key.Length==0 || key.StartsWith("#") || key.StartsWith(";"))continue;
                    if(key.Length>160 || spec.Surfaces.Count>=4096)throw new InvalidDataException("调色清单过大");
                    spec.Surfaces.Add(key);
                }
            }
            if(spec.Surfaces.Count==0 && roles.Count==0)throw new InvalidDataException("主题没有有效组件");
            return spec;
        }

        // Check dimensions before allocating any Unity texture.
        internal static long ImagePixels(string path)
        {
            using var f=File.OpenRead(path);
            if (f.Length<45 || f.Length>8*1024*1024)throw new InvalidDataException("PNG 文件大小无效");
            using var input=new BinaryReader(f);
            if (input.ReadUInt64()!=0x0A1A0A0D474E5089UL || input.ReadUInt32()!=0x0D000000 ||
                input.ReadUInt32()!=0x52444849)throw new InvalidDataException("图层需要 PNG 图片");
            int w=System.Net.IPAddress.NetworkToHostOrder(input.ReadInt32());
            int h=System.Net.IPAddress.NetworkToHostOrder(input.ReadInt32());
            if(w<1 || h<1 || w>4096 || h>4096)throw new InvalidDataException("图片尺寸无效");
            return (long)w*h;
        }
    }
}
