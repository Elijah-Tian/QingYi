using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Windows.Input;

namespace QingYi;

// WS_EX_NOACTIVATE 保持选区所属软件的焦点，点击后才启动翻译。
internal partial class Badge : Window
{
    private Pick? current;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(140) };
    private long end;
    public event Action<Pick>? Confirmed;
    public Badge()
    {
        InitializeComponent();
        timer.Tick += (_, _) =>
        {
            if (current == null || Desktop.GetForegroundWindow() != current.Window || Desktop.GetAsyncKeyState(27) < 0 ||
               Environment.TickCount64 > end && !IsMouseOver) Dismiss();
        };
    }
    public nint Prepare()
    {
        var h = new WindowInteropHelper(this).EnsureHandle();
        Desktop.SetWindowLongW(h, -20, Desktop.GetWindowLongW(h, -20) | 0x08000080);
        return h;
    }
    public void Offer(Pick pick)
    {
        current = pick; end = Environment.TickCount64 + 4800;
        Desktop.Place(this, pick.Point, false, 9);
        Show();
        Desktop.Place(this, pick.Point, false, 9);
        timer.Start();
    }
    public void Dismiss() { current = null; timer.Stop(); Hide(); }
    private void Clicked(object sender, MouseButtonEventArgs e)
    {
        var item = current;
        Dismiss();
        if (item != null && Desktop.GetForegroundWindow() == item.Window) Confirmed?.Invoke(item);
    }
}
