using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace AutoErrand.Automation;

/// <summary>只唤醒等待消息的窗口。所有游戏状态读取和操作仍在 Framework.Update 中执行。</summary>
internal sealed class MinimizedWindow : IDisposable
{
    private readonly object gate = new();
    private readonly Timer timer;
    private nint window;
    private long lastTick;
    private int attempts;
    private bool disposed;

    public MinimizedWindow()
    {
        timer = new Timer(Wake, null, Timeout.Infinite, Timeout.Infinite);
    }

    public bool Observe(nint handle, long now)
    {
        lock (gate)
        {
            if (disposed) return false;
            if (window != handle)
            {
                window = handle;
                if (window == 0) timer.Change(Timeout.Infinite, Timeout.Infinite);
                else timer.Change(500, 500);
            }

            lastTick = now;
            attempts = 0;
            return window != 0 && IsIconic(window);
        }
    }

    private void Wake(object? state)
    {
        lock (gate)
        {
            // 主线程完全停顿时限制排队的空消息数量，直到收到下一帧。
            if (disposed || window == 0 || attempts >= 8 ||
                Environment.TickCount64 - lastTick < 500 || !IsIconic(window)) return;
            if (GetWindowThreadProcessId(window, out var pid) == 0 || pid != Environment.ProcessId) return;
            attempts++;
            PostMessageW(window, 0 /* WM_NULL */, 0, 0);
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            window = 0;
            timer.Dispose();
        }
    }

    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint window);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool PostMessageW(nint window, uint message, nuint wParam, nint lParam);
}
