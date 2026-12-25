using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

class BrightnessPanel : Form {
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    static readonly int ShowRequest=Tray.RegisterWindowMessage("MonitorBrightness.Show.v1");
    readonly int taskbar=Tray.RegisterWindowMessage("TaskbarCreated");
    [STAThread] static void Main(string[] args){
        bool first;
        using(var mutex=new System.Threading.Mutex(true,@"Local\MonitorBrightness.v1",out first)){
            if(!first){Tray.PostMessage(new IntPtr(65535),ShowRequest,IntPtr.Zero,IntPtr.Zero);return;}
            SetProcessDPIAware();
            Application.EnableVisualStyles();
            using(var app=new BrightnessPanel()){
                if(Array.IndexOf(args,"/silent")<0 || !app.tray.Available) app.OpenPanel();
                else app.RefreshValue();
                Application.Run();
            }
        }
    }

    readonly Tray tray;
    readonly ContextMenuStrip menu=new ContextMenuStrip();
    readonly ToolStripMenuItem startup=new ToolStripMenuItem("登录时启动");
    readonly Popup popup=new Popup();
    readonly int[] presets={10,30,60,100};
    readonly float scale;
    readonly bool up,down;
    int level=-1,hover=-1,remainder;
    float position;
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window,int attr,ref int value,int size);
    internal static void RoundWindow(IntPtr window){
        int rounded=2;
        DwmSetWindowAttribute(window,33,ref rounded,4);
    }
    bool busy,dragging,error,closing;
    int? pending;
    readonly Timer retry=new Timer{Interval=3000};
    bool rescan;
    string status="正在检测显示器";
    const string RunPath=@"Software\Microsoft\Windows\CurrentVersion\Run";
    const string AppName="MonitorBrightness";
    string Command {get{return "\""+Application.ExecutablePath+"\" /silent";}}
    bool AutoStart {get{return (string)Registry.GetValue(@"HKEY_CURRENT_USER\"+RunPath,AppName,null)==Command;}}

    BrightnessPanel(){
        retry.Tick+=delegate{RefreshValue();};
        Text="显示器亮度";
        DoubleBuffered=true;
        FormBorderStyle=FormBorderStyle.None;
        TopMost=true;
        ShowInTaskbar=false;
        BackColor=Color.FromArgb(24,27,36);
        using(var g=CreateGraphics()) scale=g.DpiX/96f;
        ClientSize=new Size((int)(388*scale),(int)(266*scale));
        tray=new Tray(Handle);
        if(!tray.Available){
            tray.Dispose();
            ShowInTaskbar=true;
            tray=new Tray(Handle);
        }
        RoundWindow(Handle);
        up=Tray.RegisterHotKey(Handle,1,3,Keys.Up);
        down=Tray.RegisterHotKey(Handle,2,3,Keys.Down);
        menu.Items.Add("显示亮度面板",null,delegate{OpenPanel();});
        menu.Items.Add(startup);
        startup.Click+=delegate{
            try{
                using(var key=Registry.CurrentUser.CreateSubKey(RunPath)){
                    if(AutoStart) key.DeleteValue(AppName,false);
                    else if(key.GetValue(AppName)==null) key.SetValue(AppName,Command);
                    else MessageBox.Show("已有同名启动项，未覆盖。");
                }
            }catch(Exception ex){MessageBox.Show(ex.Message);}
        };
        menu.Items.Add("重新读取亮度",null,delegate{RefreshValue();});
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出",null,delegate{Close();});
        menu.Closed+=delegate{if(!ContainsFocus && tray.Available) Hide();};
        Deactivate+=delegate{if(!menu.Visible && tray.Available)Hide();};
        KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Escape) Dismiss();
            if(e.Modifiers==Keys.None){
                if(e.KeyCode==Keys.Left || e.KeyCode==Keys.Down) Step(-1);
                if(e.KeyCode==Keys.Right || e.KeyCode==Keys.Up) Step(1);
            }};
    }
    void Dismiss(){
        if(tray.Available) Hide(); else WindowState=FormWindowState.Minimized;
    }
    void OpenPanel(){
        WindowState=FormWindowState.Normal;
        popup.Hide();
        var area=Screen.PrimaryScreen.WorkingArea;
        Location=new Point(area.Right-Width-14,area.Bottom-Height-14);
        Show();Activate();SetForegroundWindow(Handle);
        RefreshValue();
    }
    void Options(){
        startup.Checked=AutoStart;
        SetForegroundWindow(Handle);
        menu.Show(Cursor.Position);
    }
    protected override void WndProc(ref Message m){
        if(tray!=null){
            if(m.Msg==ShowRequest){OpenPanel();return;}
            if(m.Msg==taskbar) tray.Add();
            if(m.Msg==Tray.Callback){
                if(m.LParam.ToInt32()==0x200) tray.EnterIcon();
                if(m.LParam.ToInt32()==0x202) OpenPanel();
                if(m.LParam.ToInt32()==0x205) Options();
            }
            if(m.Msg==Tray.Wheel) ScrollLevel(m.WParam.ToInt32());
            if(m.Msg==0x312) Step(m.WParam.ToInt32()==1?1:-1);
            if(m.Msg==0x7e || (m.Msg==0x218 && m.WParam.ToInt32()==18)){
                pending=null;
                Capture=false;
                remainder=0;
                level=-1;
                status="正在检测显示器";
                Invalidate();
                if(busy)rescan=true;
                else RefreshValue();
            }
        }
        base.WndProc(ref m);
    }
    void ScrollLevel(int delta){
        remainder+=delta;
        int steps=remainder/120;
        remainder%=120;
        if(steps!=0) Step(steps);
    }
    protected override void OnMouseWheel(MouseEventArgs e){ScrollLevel(e.Delta);}
    void Step(int amount){
        if(level<0 || error){OpenPanel();return;}
        Change(level+amount);
    }
    void Change(float value){
        if(closing || level<0)return;
        position=Math.Max(0,Math.Min(100,value));
        int next=(int)Math.Round(position);
        if(next==level && !error){Invalidate();return;}
        level=next;
        pending=level;
        error=false;
        Invalidate();
        if(!Visible || WindowState==FormWindowState.Minimized) popup.Flash(level+"%",scale);
        if(!busy) Run(pending);
    }
    void RefreshValue(){if(!busy && !closing) Run(null);}
    async void Run(int? goal){
        busy=true;
        pending=null;
        int result=-1;
        string failure=Hardware.Failed;
        try{
            // While dragging, send only the newest request. Verify once input settles.
            result=await System.Threading.Tasks.Task.Run(()=>Hardware.Access(goal,false));
            if(goal.HasValue && !pending.HasValue && !rescan){
                await System.Threading.Tasks.Task.Delay(80);
                if(!pending.HasValue && !rescan)
                    result=await System.Threading.Tasks.Task.Run(()=>Hardware.Access(goal));
            }
        }
        catch(Exception ex){
            if(ex.Message==Hardware.VirtualOnly || ex.Message==Hardware.Waiting)failure=ex.Message;
            pending=null;
        }
        busy=false;
        if(rescan && !closing){rescan=false;Run(null);return;}
        if(pending.HasValue){Run(pending);return;}
        if(closing){Close();return;}
        level=result;error=result<0;
        retry.Enabled=error;
        status=error?failure:"";
        if(error)Capture=false;
        if(!dragging) position=Math.Max(0,result);
        tray.Tip(error?status:"显示器亮度 "+level+"%  ·  滚轮调节");
        if(error && goal.HasValue && !Visible)popup.Flash("调节失败",scale);
        Invalidate();
    }
    protected override void OnFormClosing(FormClosingEventArgs e){
        if(busy && e.CloseReason==CloseReason.UserClosing){closing=true;e.Cancel=true;return;}
        Tray.UnregisterHotKey(Handle,1);Tray.UnregisterHotKey(Handle,2);
        retry.Dispose();tray.Dispose();popup.Dispose();menu.Dispose();
        base.OnFormClosing(e);
        Application.ExitThread();
    }

    int Hit(Point pt){
        float x=pt.X/scale,y=pt.Y/scale;
        if(y<=50 && x>=340)return 5;
        if(y<=50 && x>=300)return 6;
        if(level<0)return -1;
        if(y>=148 && y<=196 && x>=10 && x<=378)return 4;
        if(y>=207 && y<=245 && x>=24 && x<364 && (x-24)%87<79)return (int)((x-24)/87);
        return -1;
    }
    void Slide(int x){Change((x/scale-30)*100/328);}
    protected override void OnMouseDown(MouseEventArgs e){
        if(e.Button!=MouseButtons.Left)return;
        int h=Hit(e.Location);
        if(h==4){Capture=dragging=true;Slide(e.X);}
        if(h>=0 && h<4)Change(presets[h]);
        if(h==5)Dismiss();
        if(h==6)Options();
    }
    protected override void OnMouseMove(MouseEventArgs e){
        if(dragging && Capture){Slide(e.X);return;}
        hover=Hit(e.Location);
        Cursor=hover<0?Cursors.Default:Cursors.Hand;
        Invalidate();
    }
    protected override void OnMouseLeave(EventArgs e){hover=-1;Invalidate();}
    protected override void OnMouseCaptureChanged(EventArgs e){if(!Capture && dragging){dragging=false;position=Math.Max(0,level);Invalidate();}}
    protected override void OnMouseUp(MouseEventArgs e){Capture=false;}

    static readonly Color Gold=Color.FromArgb(255,196,120), Muted=Color.FromArgb(175,188,209);
    static void LabelAt(Graphics g,string text,int x,int y,int width,int height,float size,Color color,bool center,bool bold){
        using(var font=new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel))
        using(var brush=new SolidBrush(color))
        using(var format=new StringFormat{Alignment=center?StringAlignment.Center:StringAlignment.Near,LineAlignment=StringAlignment.Center,FormatFlags=StringFormatFlags.NoWrap})
            g.DrawString(text,font,brush,new RectangleF(x,y,width,height),format);
    }

    static void Pill(Graphics g,Brush brush,float x,float y,float w,float h){
        using(var path=new GraphicsPath()){
            path.AddArc(x,y,h,h,90,180);
            path.AddArc(x+w-h,y,h,h,270,180);
            path.CloseFigure();g.FillPath(brush,path);
        }
    }
    static void Ridge(Graphics g,Color color,params PointF[] points){
        using(var path=new GraphicsPath())
        using(var brush=new SolidBrush(color)){
            path.AddCurve(points,0.45f);
            path.AddLine(395,145,-5,145);
            path.CloseFigure();
            g.FillPath(brush,path);
        }
    }
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;
        g.ScaleTransform(scale,scale);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        float light=position/100f;
        var sun=new PointF(248+light*50,109-light*41);
        using(var sky=new LinearGradientBrush(new Rectangle(0,0,388,146),Color.FromArgb(33,37,58),
            Color.FromArgb(75+(int)(152*light),87+(int)(46*light),146),90f))
            g.FillRectangle(sky,0,0,389,145);
        g.SetClip(new Rectangle(0,0,389,140));
        using(var halo=new GraphicsPath()){
            halo.AddEllipse(sun.X-140,sun.Y-120,280,240);
            using(var glow=new PathGradientBrush(halo)){
                glow.CenterColor=Color.FromArgb((int)(205*light),255,176,93);
                glow.SurroundColors=new[]{Color.Transparent};
                g.FillPath(glow,halo);
            }
        }
        g.ResetClip();
        using(var disk=new SolidBrush(Color.FromArgb(255,222+(int)(28*light),176)))
            g.FillEllipse(disk,sun.X-21,sun.Y-21,42,42);
        Ridge(g,Color.FromArgb(90,83,120),new PointF(-5,101),new PointF(126,85),new PointF(227,111),new PointF(342,78),new PointF(395,88));
        Ridge(g,Color.FromArgb(55,56,86),new PointF(-5,91),new PointF(162,108),new PointF(263,94),new PointF(345,110),new PointF(395,99));
        Ridge(g,Color.FromArgb(36,40,58),new PointF(-5,104),new PointF(136,97),new PointF(246,120),new PointF(395,87));
        using(var shade=new LinearGradientBrush(new Rectangle(0,0,250,145),BackColor,Color.FromArgb(0,24,27,36),0f))
            g.FillRectangle(shade,0,0,250,145);
        Ridge(g,BackColor,new PointF(-5,118),new PointF(90,129),new PointF(184,116),new PointF(292,126),new PointF(395,107));
        using(var pen=new Pen(Color.White,1.45f)){
            g.DrawRectangle(pen,26,22,18,12);
            g.DrawLine(pen,35,34,35,38);g.DrawLine(pen,30,38,40,38);
            if(hover==5 || hover==6)using(var tint=new SolidBrush(Color.FromArgb(38,Color.White)))
                g.FillEllipse(tint,hover==5?341:303,12,32,32);
            for(int i=0;i<3;i++)g.FillEllipse(Brushes.White,311+i*6,26,3,3);
            g.DrawLine(pen,352,23,362,33);g.DrawLine(pen,362,23,352,33);
        }
        LabelAt(g,"显示器亮度",51,12,156,35,15,Color.White,false,true);
        using(var font=new Font("Segoe UI",56,FontStyle.Bold,GraphicsUnit.Pixel))
        using(var unit=new Font("Segoe UI",24,FontStyle.Regular,GraphicsUnit.Pixel)){
            string number=level<0?"—":level.ToString();
            g.DrawString(number,font,Brushes.White,22,43,StringFormat.GenericTypographic);
            float width=g.MeasureString(number,font,300,StringFormat.GenericTypographic).Width;
            if(level>=0)g.DrawString("%",unit,Brushes.White,26+width,77,StringFormat.GenericTypographic);
        }
        string warning=level<0?status:!tray.Available?"托盘不可用，请从任务栏打开":!up||!down?"全局快捷键被占用":!tray.WheelEnabled?"托盘滚轮不可用":"";
        if(warning!="")LabelAt(g,warning,20,126,348,23,12,Color.LightSalmon,true,false);
        if(level<0){
            LabelAt(g,"连接后自动恢复亮度控制",20,161,348,35,15,Color.White,true,false);
            LabelAt(g,"每 3 秒自动检测",20,198,348,30,13,Muted,true,false);
            return;
        }
        float end=30+position*3.28f;
        using(var rail=new SolidBrush(Color.FromArgb(61,66,84)))Pill(g,rail,25,167,338,10);
        using(var fill=new LinearGradientBrush(new Rectangle(24,0,340,10),Color.FromArgb(244,142,106),Gold,0f))
            Pill(g,fill,25,167,end-20,10);
        using(var ring=new SolidBrush(Color.FromArgb(52,Gold)))
            if(hover==4 || dragging)g.FillEllipse(ring,end-17,155,34,34);
        g.FillEllipse(Brushes.White,end-11,161,22,22);
        using(var dot=new SolidBrush(Gold))g.FillEllipse(dot,end-5,167,10,10);
        for(int i=0;i<4;i++){
            int x=24+i*87;
            bool selected=level==presets[i];
            using(var fill=new SolidBrush(selected?Gold:hover==i?Color.FromArgb(66,71,88):Color.FromArgb(40,44,58)))
                Pill(g,fill,x,207,79,36);
            LabelAt(g,presets[i]+"%",x,207,79,36,14,selected?BackColor:Color.FromArgb(230,232,243),true,true);
        }
    }
    class Popup : Form {
        readonly Timer timer=new Timer{Interval=1350};
        protected override bool ShowWithoutActivation {get{return true;}}
        public Popup(){
            FormBorderStyle=FormBorderStyle.None;TopMost=true;ShowInTaskbar=false;
            BackColor=Color.FromArgb(24,27,36);ForeColor=Gold;
            RoundWindow(Handle);
            timer.Tick+=delegate{timer.Stop();Hide();};
        }
        public void Flash(string value,float scale){
            Size=new Size((int)(172*scale),(int)(52*scale));
            var r=Screen.PrimaryScreen.WorkingArea;
            Location=new Point(r.Left+(r.Width-Width)/2,r.Bottom-Height-60);
            Text="亮度  "+value;Show();Invalidate();timer.Stop();timer.Start();
        }
        protected override void OnPaint(PaintEventArgs e){
            e.Graphics.ScaleTransform(Width/172f,Height/52f);
            LabelAt(e.Graphics,Text,0,0,172,52,18,Gold,true,true);
        }
        protected override void Dispose(bool disposing){if(disposing)timer.Dispose();base.Dispose(disposing);}
    }
}
