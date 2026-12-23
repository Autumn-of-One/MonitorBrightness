using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

internal static class Hardware {
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    struct Physical {
        public IntPtr handle;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=128)] public string name;
    }
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(long point, uint flags);
    [DllImport("dxva2.dll",SetLastError=true)] static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr h,out uint n);
    [DllImport("dxva2.dll",SetLastError=true)] static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr h,uint n,[Out] Physical[] p);
    [DllImport("dxva2.dll",SetLastError=true)] static extern bool GetMonitorBrightness(IntPtr h,out uint min,out uint cur,out uint max);
    [DllImport("dxva2.dll",SetLastError=true)] static extern bool SetMonitorBrightness(IntPtr h,uint value);
    [DllImport("dxva2.dll")] static extern bool DestroyPhysicalMonitors(uint n,Physical[] p);

    public static int Access(int? target, bool verify=true) {
        IntPtr monitor=MonitorFromPoint(0,1);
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
