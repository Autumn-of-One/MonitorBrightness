using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

internal static class Hardware {
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    struct Physical {
        public IntPtr handle;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=128)] public string name;
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Display {
        public int size;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string device;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string name;
        public int flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string id;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string key;
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Info {
        public int size,x,y,right,bottom,a,b,c,d,flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string name;
    }
    delegate bool Callback(IntPtr h,IntPtr dc,IntPtr rect,IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc,IntPtr clip,Callback cb,IntPtr data);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr h,ref Info info);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool EnumDisplayDevices(string device,int index,ref Display d,int flags);
    class ScreenTarget { public IntPtr handle; public string id; public bool primary; }
    static string last;
    internal const string VirtualOnly="当前仅有虚拟屏，等待实体屏恢复";
    internal const string Waiting="等待实体显示器连接";
    internal const string Failed="实体屏读写失败，请检查 DDC/CI";
    internal static bool IsVirtual(string name){
        foreach(string token in new[]{"Virtual","GameViewer","OrayIdd","AskLink","Remote Display","Indirect Display","虚拟显示","远程显示"})
            if(name.IndexOf(token,StringComparison.OrdinalIgnoreCase)>=0)return true;
        return false;
    }
    static System.Collections.Generic.List<ScreenTarget> Discover(out bool virtualFound){
        var screens=new System.Collections.Generic.List<ScreenTarget>();
        bool skipped=false;
        EnumDisplayMonitors(IntPtr.Zero,IntPtr.Zero,(h,dc,r,data)=>{
            var info=new Info{size=Marshal.SizeOf(typeof(Info))};
            if(!GetMonitorInfo(h,ref info))return true;
            var adapter=new Display{size=Marshal.SizeOf(typeof(Display))};
            for(int i=0;EnumDisplayDevices(null,i,ref adapter,0);i++){
                if(adapter.device!=info.name)continue;
                if(IsVirtual(adapter.name) || (adapter.flags & 0x4000000)!=0){skipped=true;break;}
                var child=new Display{size=adapter.size};
                if(!EnumDisplayDevices(info.name,0,ref child,1) || String.IsNullOrEmpty(child.id))break;
                if(IsVirtual(child.name)){skipped=true;break;}
                screens.Add(new ScreenTarget{handle=h,id=child.id,primary=info.flags==1});
                break;
            }
            return true;
        },IntPtr.Zero);
        virtualFound=skipped;
        return screens;
    }
    [DllImport("dxva2.dll",SetLastError=true)] static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr h,out uint n);
    [DllImport("dxva2.dll",SetLastError=true)] static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr h,uint n,[Out] Physical[] p);
    [DllImport("dxva2.dll",SetLastError=true)] static extern bool GetMonitorBrightness(IntPtr h,out uint min,out uint cur,out uint max);
    [DllImport("dxva2.dll",SetLastError=true)] static extern bool SetMonitorBrightness(IntPtr h,uint value);
    [DllImport("dxva2.dll")] static extern bool DestroyPhysicalMonitors(uint n,Physical[] p);

    public static int Access(int? target, bool verify=true) {
        bool virtualFound;
        var screens=Discover(out virtualFound);
        if(screens.Count==0)throw new InvalidOperationException(virtualFound?VirtualOnly:Waiting);
        screens.Sort((a,b)=>Rank(a).CompareTo(Rank(b)));
        foreach(var screen in screens){
            // Never transfer a queued write to a different display.
            if(target.HasValue && screen.id!=last)continue;
            try{
                int result=AccessOne(screen.handle,target,verify);
                last=screen.id;
                return result;
            }catch(Win32Exception){if(target.HasValue)throw;}
             catch(InvalidOperationException){if(target.HasValue)throw;}
        }
        throw new InvalidOperationException(Failed);
    }
    static int Rank(ScreenTarget s){return s.id==last?0:s.primary?1:2;}
    static int AccessOne(IntPtr monitor,int? target,bool verify){
        uint n;
        if(!GetNumberOfPhysicalMonitorsFromHMONITOR(monitor,out n)) throw new Win32Exception();
        if(n!=1) throw new InvalidOperationException("无法确定主显示器");
        var devices=new Physical[n];
        if(!GetPhysicalMonitorsFromHMONITOR(monitor,n,devices)) throw new Win32Exception();
        try {
            IntPtr h=devices[0].handle;
            uint min,cur,max;
            if(!GetMonitorBrightness(h,out min,out cur,out max)) throw new Win32Exception();
            if(max<=min || cur<min || cur>max) throw new InvalidOperationException("亮度范围异常");
            if(target.HasValue) {
                if(target<0 || target>100) throw new ArgumentOutOfRangeException();
                uint value=min+(uint)Math.Round((max-min)* (target.Value/100.0));
                if(cur!=value && !SetMonitorBrightness(h,value)) throw new Win32Exception();
                if(!verify) return target.Value;
                for(int i=0;cur!=value && i<4;i++){
                    System.Threading.Thread.Sleep(65);
                    if(!GetMonitorBrightness(h,out min,out cur,out max)) throw new Win32Exception();
                }
                if(cur!=value) throw new InvalidOperationException("亮度回读不一致");
            }
            return (int)Math.Round(100.0*(cur-min)/(max-min));
        } finally { DestroyPhysicalMonitors(n,devices); }
    }
}
