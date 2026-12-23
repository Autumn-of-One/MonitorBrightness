using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal sealed class Tray : IDisposable {
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    struct Data {
        public int size;
        public IntPtr window;
        public int id,flags,message;
        public IntPtr icon;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string tip;
        public int state,mask;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=256)] public string info;
        public int timeout;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)] public string title;
        public int infoFlags;
        public Guid guid;
        public IntPtr balloon;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Identifier { public int size; public IntPtr window; public int id; public Guid guid; }
    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int left,top,right,bottom; }
    delegate IntPtr Hook(int code,IntPtr message,IntPtr data);
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern bool Shell_NotifyIcon(int command,ref Data data);
    [DllImport("shell32.dll")] static extern int Shell_NotifyIconGetRect(ref Identifier id,out Rect rect);
    [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int type,Hook hook,IntPtr module,uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string name);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook,int code,IntPtr message,IntPtr data);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32.dll")] internal static extern int RegisterWindowMessage(string message);
    [DllImport("user32.dll")] internal static extern bool RegisterHotKey(IntPtr h,int id,uint modifiers,Keys key);
    [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(IntPtr h,int id);
    [DllImport("user32.dll")] internal static extern bool PostMessage(IntPtr h,int message,IntPtr w,IntPtr l);
    internal const int Callback=0x8001, Wheel=0x8002;
    Data data;
    Identifier id;
    readonly Hook callback;
    readonly IntPtr hook;
    internal bool WheelEnabled {get{return hook!=IntPtr.Zero;}}
    public Tray(IntPtr h){
        id=new Identifier{size=Marshal.SizeOf(typeof(Identifier)),window=h,id=1};
        using(var b=new Bitmap(32,32)){
            using(var g=Graphics.FromImage(b)){
                g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.FillEllipse(Brushes.Gold,8,8,16,16);
                g.TranslateTransform(16,16);
                using(var pen=new Pen(Color.Gold,3)){
                    for(int i=0;i<8;i++){g.DrawLine(pen,0,11,0,15);g.RotateTransform(45);}
                }
            }
            data=new Data{size=Marshal.SizeOf(typeof(Data)),window=h,id=1,flags=7,
                message=Callback,icon=b.GetHicon(),tip="显示器亮度"};
        }
        Add();
        callback=OnMouse;
        if(Available) hook=SetWindowsHookEx(14,callback,GetModuleHandle(null),0);
    }
    internal bool Available {get;private set;}
    internal void Add(){Available=Shell_NotifyIcon(0,ref data);}
    internal void Tip(string tip){data.tip=tip;Shell_NotifyIcon(1,ref data);}
    Rect hover;
    internal void EnterIcon(){
        if(Shell_NotifyIconGetRect(ref id,out hover)!=0) hover=new Rect();
    }
    IntPtr OnMouse(int code,IntPtr message,IntPtr ptr){
        if(code>=0 && hover.right!=hover.left){
            Rect r=hover;
            int x=Marshal.ReadInt32(ptr),y=Marshal.ReadInt32(ptr,4);
            if(x<r.left || x>=r.right || y<r.top || y>=r.bottom) hover=new Rect();
            else if(message.ToInt32()==0x20A){
                PostMessage(data.window,Wheel,new IntPtr(Marshal.ReadInt32(ptr,8)>>16),IntPtr.Zero);
                return new IntPtr(1);
            }
        }
        return CallNextHookEx(hook,code,message,ptr);
    }
    public void Dispose(){
        if(WheelEnabled) UnhookWindowsHookEx(hook);
        Shell_NotifyIcon(2,ref data);
        DestroyIcon(data.icon);
    }
}


