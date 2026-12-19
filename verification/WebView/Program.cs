using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Automation;
using Microsoft.Web.WebView2.WinForms;
// 仅对受控的 WebView2 页面双击选词，检查已启动的轻译图标与原窗口焦点。
class Fixture
{
 [DllImport("user32")] static extern nint GetForegroundWindow();
 [DllImport("user32")] static extern void mouse_event(uint flags,int dx,int dy,uint data,nuint extra);
 [DllImport("user32",CharSet=CharSet.Unicode)]static extern nint FindWindow(string cls,string title);
 [DllImport("user32")]static extern bool IsWindowVisible(nint hwnd);
 [DllImport("user32")]static extern nint WindowFromPoint(Point p);
 [DllImport("user32")]static extern nint GetAncestor(nint hwnd,int flags);
 [STAThread]
 static int Main()
 {
  Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
  var f=new Form{Text="轻译 · 本机网页选区测试",Size=new Size(620,250),TopMost=true,StartPosition=FormStartPosition.CenterScreen};
  var web=new WebView2{Dock=DockStyle.Fill};
  f.Controls.Add(web);
  int code=1;
  var old=Cursor.Position;
  f.Shown+=async (_,_)=>{
   try{
    await web.EnsureCoreWebView2Async();
    var load=new TaskCompletionSource();
    web.NavigationCompleted+=(_,_)=>load.TrySetResult();
    web.NavigateToString("<html><body style='font:32px/1.6 Consolas;padding:25px;margin:0'><div><span id='b'>branch</span> for testing</div><div>Check the selected text.</div></body></html>");
    await load.Task.WaitAsync(TimeSpan.FromSeconds(8));
    f.Activate();
    await Task.Delay(650);
    var p=web.PointToScreen(new Point(61,50));
    if(GetAncestor(WindowFromPoint(p),2)!=f.Handle)throw new Exception("fixture not visible");
    var screen=SystemInformation.VirtualScreen;
    mouse_event(0xC001,(int)((p.X-screen.Left+.5)*65536/screen.Width),(int)((p.Y-screen.Top+.5)*65536/screen.Height),0,0);
    await Task.Delay(75);
    for(int i=0;i<2;i++){
     if(GetAncestor(WindowFromPoint(Cursor.Position),2)!=f.Handle)throw new Exception("focus changed");
     mouse_event(2,0,0,0,0);mouse_event(4,0,0,0,0);await Task.Delay(85);
    }
    var word=await web.ExecuteScriptAsync("getSelection().toString().trim()");
    await Task.Delay(1300);
    var badge=FindWindow(null,"划词翻译");
    bool visible=IsWindowVisible(badge);
    bool foreground=GetForegroundWindow()==f.Handle;
    Console.WriteLine("web selection="+word+", icon="+visible+", focus="+foreground);
    if(foreground)await Task.Run(()=>{
     try{
      var at=AutomationElement.FromPoint(new System.Windows.Point(p.X,p.Y));
      for(int i=0;at!=null && i<9;i++){
       Console.WriteLine(at.Current.ControlType.ProgrammaticName);
       if(at.TryGetCurrentPattern(TextPattern.Pattern,out var pattern)){
         var tp=(TextPattern)pattern;
         foreach(var sel in tp.GetSelection())Console.WriteLine("selection length "+sel.GetText(12).Trim().Length);
       }
       if(at.Current.ControlType==ControlType.Window)break;
       at=TreeWalker.ControlViewWalker.GetParent(at);
      }
     }catch(Exception e){Console.WriteLine(e.GetType());}
    });
    if(word=="\"branch\"" && visible && foreground)code=0;
   }catch(Exception e){Console.WriteLine(e.Message);}
   finally{Cursor.Position=old;f.Close();}
  };
  Application.Run(f);return code;
 }
}
