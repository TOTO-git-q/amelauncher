using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Ame.Packages;

namespace AmeLauncher
{
    internal static class ThemeCommands
    {
        internal static object Run(string[] args)
        {
            string root=LauncherPaths.DistRoot;
            if (args.Length==2 && args[1]=="list")
            {
                var items=new List<object>();
                var themes=PackagePaths.Under(root,"themes");
                if (Directory.Exists(themes))
                    foreach (string dir in Directory.EnumerateDirectories(themes).OrderBy(x=>x,PackagePaths.Names))
                    {
                        string id=Path.GetFileName(dir);
                        if (!ThemeSpec.StandaloneId(id)) continue;
                        try { items.Add(Describe(ThemeSpec.Installed(root,id))); }
                        catch (Exception e) { items.Add(new {id,error=e.GetType().Name}); }
                    }
                return new {preference=ThemeSpec.Preference(root),themes=items};
            }
            if (args.Length==3 && args[1]=="check")
            {
                string folder=Path.GetFullPath(args[2]);
                return Describe(ThemeSpec.Read(PackagePaths.Under(folder,"theme.json"),folder));
            }
            if (args.Length==3 && args[1]=="preview")
                return Describe(ThemeSpec.Installed(root,args[2]));
            if (args.Length==3 && args[1]=="select")
            {
                string id=args[2];
                if (id!="auto" && id!="off") ThemeSpec.Installed(root,id);
                string folder=LocalStore.DirectoryFor("personal");
                LocalStore.Text(PackagePaths.Under(folder,"theme.txt"),id,true);
                return new {preference=id,restart=true};
            }
            throw new ArgumentException("--theme list | check <folder> | preview <id> | select <id|auto|off>");
        }

        // Layout is relative to semantic anchors. The preview contains no
        // screen dump, image bytes or paths from the current game.
        private static object Describe(ThemeSpec s) => new
        {
            id=s.Id,name=s.Name,pixels=s.Pixels,textures=s.Surfaces.Count,
            roles=s.Roles.Values.Select(d=>new {
                role=d.Role.ToString(),key=(int)d.Role,color=d.Color,opacity=d.Alpha,
                width=d.Width,height=d.Height,x=d.X,y=d.Y,scale=d.Scale,
                text=d.Label,font=d.Font,size=d.FontSize,
                picture=d.Image!=null,fadeMs=d.FadeMs,rise=d.Rise,cycleMs=d.CycleMs
            }).ToArray()
        };
    }
}
