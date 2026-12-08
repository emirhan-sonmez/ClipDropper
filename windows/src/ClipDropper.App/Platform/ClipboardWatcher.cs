using System.ComponentModel;
using System.Runtime.InteropServices;

namespace ClipDropper.App.Platform;

internal sealed class ClipboardWatcher : NativeWindow, IDisposable
{
    private static readonly IntPtr MessageOnlyParent = new(-3);
    private readonly System.Windows.Forms.Timer _debounce = new() { Interval = 150 };
    private uint _ignoredSequence;

    public ClipboardWatcher()
    {
        CreateHandle(new CreateParams { Parent = MessageOnlyParent });
        if (!NativeMethods.AddClipboardFormatListener(Handle))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "AddClipboardFormatListener failed");
        }
        _debounce.Tick += OnDebounced;
    }

    public event Action? Changed;

    public void IgnoreCurrentContent() => _ignoredSequence = NativeMethods.GetClipboardSequenceNumber();

    public void Dispose()
    {
        _debounce.Dispose();
        NativeMethods.RemoveClipboardFormatListener(Handle);
        DestroyHandle();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == NativeMethods.WmClipboardUpdate && NativeMethods.GetClipboardSequenceNumber() != _ignoredSequence)
        {
            _debounce.Stop();
            _debounce.Start();
        }
        base.WndProc(ref m);
    }

    private void OnDebounced(object? sender, EventArgs e)
    {
        _debounce.Stop();
        if (NativeMethods.GetClipboardSequenceNumber() == _ignoredSequence)
        {
            return;
        }
        Changed?.Invoke();
    }
}
