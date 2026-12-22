using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace AmeLauncher
{
    public sealed partial class MainForm
    {
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd,int how);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint id);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern int GetClassNameW(IntPtr hwnd, StringBuilder value, int size);
        private delegate bool EnumProc(IntPtr window, IntPtr context);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc callback, IntPtr context);

        internal static IntPtr PlayWindow(int pid)
        {
            IntPtr found=IntPtr.Zero;
            EnumWindows((h,_)=>{
                GetWindowThreadProcessId(h,out uint owner);
                if (owner!=pid || !IsWindowVisible(h)) return true;
                var name=new StringBuilder(64);
                GetClassNameW(h,name,name.Capacity);
                if (name.ToString()!="UnityWndClass") return true;
                found=h;
                return false;
            },IntPtr.Zero);
            return found;
        }

        internal static void ActivateWindow(IntPtr hwnd)
        {
            if(hwnd==IntPtr.Zero) return;
            if(IsIconic(hwnd)) ShowWindow(hwnd,9);
            SetForegroundWindow(hwnd);
        }

        private static bool IsGameForeground(int pid)
        {
            GetWindowThreadProcessId(GetForegroundWindow(),out uint owner);
            return owner==pid;
        }

        private static string WindowFile => Path.Combine(LauncherPaths.DistRoot,"window.txt");
        private Rectangle _normal;
        private bool _maximized;
        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.Style |= 0x40000 | 0x10000 | 0x20000 | 0x80000; // native sizing, minimize, maximize and system menu
                return cp;
            }
        }
        private void SetupFrame()
        {
            Text = "AmeLauncher";
            FormBorderStyle = FormBorderStyle.None;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(144,244,228);
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            var work = Screen.FromPoint(Cursor.Position).WorkingArea;
            Location = work.Location;
            float scale = Math.Max(1,GetDpiForWindow(Handle) / 96f);
            Size size = new Size(Math.Min((int)(1040*scale),work.Width),Math.Min((int)(720*scale),work.Height));
            Rectangle desired = new Rectangle(work.Left+(work.Width-size.Width)/2,work.Top+(work.Height-size.Height)/2,size.Width,size.Height);
            bool maximize = false;
            try
            {
                if (File.Exists(WindowFile))
                {
                    var v=File.ReadAllText(WindowFile).Split(',').Select(int.Parse).ToArray();
                    if (v.Length==5 && v[2]>0 && v[3]>0)
                    {
                        var old=new Rectangle(v[0],v[1],v[2],v[3]);
                        if (Screen.AllScreens.Any(s=>s.WorkingArea.Contains(old.Location)))
                        {
                            work=Screen.FromRectangle(old).WorkingArea;
                            int w=Math.Min(old.Width,work.Width), h=Math.Min(old.Height,work.Height);
                            desired=new Rectangle(Math.Max(work.Left,Math.Min(work.Right-w,old.X)),Math.Max(work.Top,Math.Min(work.Bottom-h,old.Y)),w,h);
                        }
                        maximize=v[4]==1;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is FormatException || ex is OverflowException || ex is UnauthorizedAccessException) { }
            Bounds=desired;
            UpdateFrame();
            _normal=Bounds;
            Resize += (_,__)=>UpdateFrame();
            ResizeEnd += (_,__)=>{if(WindowState==FormWindowState.Normal) _normal=Bounds;};
            DpiChanged += (_,__)=>BeginInvoke(new Action(UpdateFrame));
            if(maximize) WindowState=FormWindowState.Maximized;
        }

        private void UpdateFrame()
        {
            if (WindowState==FormWindowState.Minimized) return;
            bool restoring=_maximized && WindowState==FormWindowState.Normal;
            var before=_normal.Size;
            _maximized=WindowState==FormWindowState.Maximized;
            float scale=Math.Max(1,GetDpiForWindow(Handle)/96f);
            var work=Screen.FromHandle(Handle).WorkingArea;
            MinimumSize=new Size(Math.Min(work.Width,(int)(550*scale)),Math.Min(work.Height,(int)(420*scale)));
            Padding=new Padding(_maximized ? 0 : (int)Math.Ceiling(5*scale));
            if (!_maximized) _normal=Bounds;
            // WinForms applies the invisible WS_THICKFRAME inset again when restoring a custom
            // non-client area. Keep the pre-maximize size without interfering with snap positioning.
            if (restoring && !before.IsEmpty) BeginInvoke(new Action(()=>
            {
                if (WindowState!=FormWindowState.Normal) return;
                if (Math.Abs(Width-before.Width)<=40*scale && Math.Abs(Height-before.Height)<=40*scale)
                    Size=before;
            }));
        }

        private void StoreFrame()
        {
            if (WindowState==FormWindowState.Normal) _normal=Bounds;
            try { File.WriteAllText(WindowFile,string.Join(",",_normal.X,_normal.Y,_normal.Width,_normal.Height,_maximized ? 1 : 0)); }
            catch(IOException) { } catch(UnauthorizedAccessException) { }
        }

        protected override void WndProc(ref Message msg)
        {
            if (msg.Msg==0x7E || msg.Msg==0x219) MachineChanged(); // WM_DISPLAYCHANGE, WM_DEVICECHANGE
            if (msg.Msg==0x83) { msg.Result=IntPtr.Zero; return; } // custom title bar
            if (msg.Msg==0x84 && WindowState==FormWindowState.Normal)
            {
                long raw=msg.LParam.ToInt64();
                Point p=PointToClient(new Point((short)raw,(short)(raw>>16)));
                int edge=Padding.Left, corner=edge*3;
                int x=p.X, y=p.Y, w=ClientSize.Width, h=ClientSize.Height;
                if (x<edge || y<edge || x>=w-edge || y>=h-edge)
                {
                    int hit = y<corner ? (x<corner ? 13 : x>=w-corner ? 14 : 12)
                        : y>=h-corner ? (x<corner ? 16 : x>=w-corner ? 17 : 15)
                        : x<edge ? 10 : 11;
                    msg.Result=(IntPtr)hit;
                    return;
                }
            }
            if (msg.Msg==0x24 && IsHandleCreated) // WM_GETMINMAXINFO, keep the taskbar accessible
            {
                base.WndProc(ref msg);
                var screen=Screen.FromHandle(Handle);
                var work=screen.WorkingArea;
                Marshal.WriteInt32(msg.LParam,8,work.Width);
                Marshal.WriteInt32(msg.LParam,12,work.Height);
                Marshal.WriteInt32(msg.LParam,16,work.Left-screen.Bounds.Left);
                Marshal.WriteInt32(msg.LParam,20,work.Top-screen.Bounds.Top);
                return;
            }
            base.WndProc(ref msg);
        }
    }
}
